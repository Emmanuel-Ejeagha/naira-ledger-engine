using System.Security.Claims;

namespace NairaLedger.WebApi.Authorization;

/// <summary>
/// Helpers for reading the caller identity from a <see cref="ClaimsPrincipal"/>.
/// </summary>
public static class ClaimsPrincipalExtensions
{
    public static Guid? GetUserId(this ClaimsPrincipal principal)
    {
        var value = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return Guid.TryParse(value, out var userId) ? userId : null;
    }

    public static bool IsAdmin(this ClaimsPrincipal principal)
        => principal.Identity?.IsAuthenticated == true && principal.IsInRole("Admin");
}
