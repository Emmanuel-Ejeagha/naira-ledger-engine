namespace NairaLedger.Infrastructure.Services;

public class RedisRefreshTokenStore : IRefreshTokenStore
{
    private readonly IConnectionMultiplexer _redis;
    private const string Prefix = "refresh_token:";
    private const string UserPrefix = "refresh_user:";

    public RedisRefreshTokenStore(IConnectionMultiplexer redis) => _redis = redis;

    public async Task StoreAsync(string token, Guid userId, DateTime expiresAt, CancellationToken cancellationToken)
    {
        var expiry = expiresAt - DateTime.UtcNow;
        if (expiry <= TimeSpan.Zero)
            throw new ArgumentException("Token expiry must be in the future", nameof(expiresAt));

        var db = _redis.GetDatabase();
        var tokenHash = HashToken(token);
        var tokenKey = $"{Prefix}{tokenHash}";
        var userKey = $"{UserPrefix}{userId}";

        // Only a hash of the refresh token is persisted, so a Redis dump cannot be
        // replayed as a valid credential.
        await db.StringSetAsync(tokenKey, $"{userId}|{expiresAt:O}", expiry);
        await db.SetAddAsync(userKey, tokenHash);
        await db.KeyExpireAsync(userKey, expiry);
    }

    public async Task<Guid?> ValidateAsync(string token, CancellationToken cancellationToken)
    {
        var db = _redis.GetDatabase();
        var value = await db.StringGetAsync($"{Prefix}{HashToken(token)}");

        if (value.IsNullOrEmpty) return null;

        var parts = value.ToString().Split('|');
        if (parts.Length != 2 || !Guid.TryParse(parts[0], out var userId))
            return null;

        return userId;
    }

    public async Task RevokeAsync(string token, CancellationToken cancellationToken)
    {
        var db = _redis.GetDatabase();
        var tokenHash = HashToken(token);
        var tokenKey = $"{Prefix}{tokenHash}";

        var value = await db.StringGetAsync(tokenKey);
        await db.KeyDeleteAsync(tokenKey);

        if (!value.IsNullOrEmpty)
        {
            var parts = value.ToString().Split('|');
            if (parts.Length == 2 && Guid.TryParse(parts[0], out var userId))
                await db.SetRemoveAsync($"{UserPrefix}{userId}", tokenHash);
        }
    }

    public async Task RevokeAllForUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        var db = _redis.GetDatabase();
        var userKey = $"{UserPrefix}{userId}";
        var tokenHashes = await db.SetMembersAsync(userKey);

        if (tokenHashes.Length > 0)
        {
            var keys = tokenHashes
                .Select(hash => (RedisKey)$"{Prefix}{hash}")
                .ToArray();
            await db.KeyDeleteAsync(keys);
        }

        await db.KeyDeleteAsync(userKey);
    }

    private static string HashToken(string token)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
}
