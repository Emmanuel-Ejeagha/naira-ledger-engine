using System.Security.Cryptography;
using System.Text;

namespace NairaLedger.Application.Idempotency;

/// <summary>
/// Builds a tenant-scoped, fixed-length idempotency key so a client key can never
/// be replayed against another user's or wallet's operation.
/// </summary>
public static class IdempotencyKeyScope
{
    public static string Create(string scope, string clientKey)
    {
        if (string.IsNullOrWhiteSpace(scope))
            throw new ArgumentException("A scope is required.", nameof(scope));
        if (string.IsNullOrWhiteSpace(clientKey))
            throw new ArgumentException("A client idempotency key is required.", nameof(clientKey));

        var raw = $"{scope}:{clientKey}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
    }
}
