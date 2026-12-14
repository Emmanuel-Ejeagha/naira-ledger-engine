namespace NairaLedger.Infrastructure.Services;

/// <summary>
/// Database-backed idempotency store. The database is the single source of truth;
/// there is no Redis write path that could expose a response before the business
/// transaction commits.
/// </summary>
public class IdempotencyStore : IIdempotencyStore
{
    private readonly NairaLedgerDbContext _context;

    public IdempotencyStore(NairaLedgerDbContext context) => _context = context;

    public async Task<TResponse?> GetResponseAsync<TResponse>(
        string key,
        CancellationToken cancellationToken = default)
        where TResponse : class
    {
        var record = await _context.IdempotencyRecords
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Key == key, cancellationToken);

        return record is null
            ? null
            : JsonSerializer.Deserialize<TResponse>(record.ResponseData);
    }

    public Task StoreResponseAsync<TResponse>(
        string key,
        TResponse response,
        CancellationToken cancellationToken = default)
        where TResponse : class
    {
        // Staged only. The caller commits this record in the same database
        // transaction as the transfer/funding it represents.
        _context.IdempotencyRecords.Add(new IdempotencyRecord
        {
            Key = key,
            ResponseData = JsonSerializer.Serialize(response),
            CreatedAt = DateTime.UtcNow
        });

        return Task.CompletedTask;
    }
}
