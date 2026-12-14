namespace NairaLedger.Infrastructure.Services;

public class JwtTokenService : ITokenService
{
    private readonly JwtSettings _settings;
    private readonly SymmetricSecurityKey _signingKey;
    private readonly ILogger<JwtTokenService> _logger;

    public JwtTokenService(IOptions<JwtSettings> settings, ILogger<JwtTokenService> logger)
    {
        _settings = settings.Value;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(_settings.Secret) || Encoding.UTF8.GetByteCount(_settings.Secret) < 32)
        {
            throw new InvalidOperationException(
                "Jwt:Secret is missing or too short. Configure a signing secret of at least 32 bytes " +
                "(for example via the Jwt__Secret environment variable or AWS Secrets Manager).");
        }

        _signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_settings.Secret))
        {
            KeyId = "NairaLedgerSigningKey"
        };
    }

    public string GenerateAccessToken(IEnumerable<Claim> claims)
    {
        var tokenClaims = claims.ToList();
        if (!tokenClaims.Any(c => c.Type == JwtRegisteredClaimNames.Jti))
            tokenClaims.Add(new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")));
        if (!tokenClaims.Any(c => c.Type == "token_type"))
            tokenClaims.Add(new Claim("token_type", "access"));

        var credentials = new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256);
        var tokenDescriptor = new JwtSecurityToken(
            issuer: _settings.Issuer,
            audience: _settings.Audience,
            claims: tokenClaims,
            expires: DateTime.UtcNow.AddMinutes(_settings.AccessTokenExpirationMinutes),
            signingCredentials: credentials);

        _logger.LogDebug("Generated access token for subject {Subject}",
            tokenClaims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier)?.Value);

        return new JwtSecurityTokenHandler().WriteToken(tokenDescriptor);
    }

    public string GenerateRefreshToken()
    {
        var randomBytes = RandomNumberGenerator.GetBytes(64);
        return Convert.ToBase64String(randomBytes);
    }

    public ClaimsPrincipal? ValidateAccessToken(string token)
    {
        var tokenHandler = new JwtSecurityTokenHandler();
        try
        {
            var principal = tokenHandler.ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidateAudience = true,
                ValidateIssuerSigningKey = true,
                RequireExpirationTime = true,
                RequireSignedTokens = true,
                ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                ValidIssuer = _settings.Issuer,
                ValidAudience = _settings.Audience,
                IssuerSigningKey = _signingKey,
                ClockSkew = TimeSpan.FromSeconds(30),
                // Refresh is allowed to present an expired access token; the refresh
                // token itself is the credential being validated.
                ValidateLifetime = false
            }, out _);
            return principal;
        }
        catch
        {
            return null;
        }
    }
}

public class JwtSettings
{
    public string Secret { get; set; } = string.Empty;
    public string Issuer { get; set; } = "NairaLedger";
    public string Audience { get; set; } = "NairaLedgerUsers";
    public int AccessTokenExpirationMinutes { get; set; } = 15;
}
