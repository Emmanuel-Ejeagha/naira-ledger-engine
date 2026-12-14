using System.Security.Claims;

namespace NairaLedger.WebApi.Services;

/// <summary>
/// ASP.NET Core implementation of <see cref="ICurrentUser"/> backed by the request principal.
/// </summary>
public class CurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public CurrentUser(IHttpContextAccessor httpContextAccessor)
        => _httpContextAccessor = httpContextAccessor;

    public Guid? UserId => _httpContextAccessor.HttpContext?.User.GetUserId();

    public bool IsAuthenticated => _httpContextAccessor.HttpContext?.User.Identity?.IsAuthenticated == true;

    public bool IsAdmin => _httpContextAccessor.HttpContext?.User.IsAdmin() == true;

    public bool IsInRole(string role) => _httpContextAccessor.HttpContext?.User.IsInRole(role) == true;
}
