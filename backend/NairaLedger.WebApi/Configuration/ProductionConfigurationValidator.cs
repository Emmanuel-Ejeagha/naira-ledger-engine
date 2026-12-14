using System.Text;

namespace NairaLedger.WebApi.Configuration;

/// <summary>
/// Validates that a non-development deployment has the secrets and origins it needs.
/// The messages list configuration keys only – never the supplied values.
/// </summary>
public static class ProductionConfigurationValidator
{
    private static readonly string[] KnownWeakJwtSecrets =
    {
        "your-256-bit-secret-change-me-in-production",
        "dev-secret-that-should-be-very-long",
        "changeme",
        "secret",
        "supersecret"
    };

    public static void Validate(IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
            return;

        var errors = new List<string>();

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            errors.Add("ConnectionStrings:DefaultConnection is required.");
        else if (connectionString.Contains("nairawallet_dev", StringComparison.OrdinalIgnoreCase))
            errors.Add("ConnectionStrings:DefaultConnection must not use the development default password.");

        var jwtSecret = configuration["Jwt:Secret"];
        if (string.IsNullOrWhiteSpace(jwtSecret))
            errors.Add("Jwt:Secret is required.");
        else if (Encoding.UTF8.GetByteCount(jwtSecret) < 32)
            errors.Add("Jwt:Secret must be at least 32 bytes long.");
        else if (KnownWeakJwtSecrets.Contains(jwtSecret, StringComparer.OrdinalIgnoreCase))
            errors.Add("Jwt:Secret must not use a known default value.");

        if (string.IsNullOrWhiteSpace(configuration["Jwt:Issuer"]))
            errors.Add("Jwt:Issuer is required.");
        if (string.IsNullOrWhiteSpace(configuration["Jwt:Audience"]))
            errors.Add("Jwt:Audience is required.");

        if (string.IsNullOrWhiteSpace(configuration["Redis:ConnectionString"]))
            errors.Add("Redis:ConnectionString is required.");

        var allowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        if (allowedOrigins.Length == 0)
        {
            errors.Add("Cors:AllowedOrigins must contain at least one origin.");
        }
        else if (allowedOrigins.Any(origin => !IsHttpsOrigin(origin)))
        {
            errors.Add("Cors:AllowedOrigins entries must be absolute https origins in production.");
        }

        var frontendBaseUrl = configuration["FrontendBaseUrl"];
        if (!IsHttpsOrigin(frontendBaseUrl))
            errors.Add("FrontendBaseUrl must be an absolute https URL in production.");

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "Invalid production configuration:" + Environment.NewLine +
                " - " + string.Join(Environment.NewLine + " - ", errors));
        }
    }

    private static bool IsHttpsOrigin(string? value)
        => Uri.TryCreate(value, UriKind.Absolute, out var uri)
           && uri.Scheme == Uri.UriSchemeHttps;
}
