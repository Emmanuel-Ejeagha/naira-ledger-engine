using System.Security.Claims;
using MediatR;
using Microsoft.AspNetCore.Http;
using NairaLedger.Application.Interfaces;

namespace NairaLedger.Application.Commands.Auth;

public class ChangePasswordCommandHandler : IRequestHandler<ChangePasswordCommand>
{
    private readonly IUserService _userService;
    private readonly IRefreshTokenStore _refreshTokenStore;
    private readonly IHttpContextAccessor _httpContextAccessor;

    public ChangePasswordCommandHandler(
        IUserService userService,
        IRefreshTokenStore refreshTokenStore,
        IHttpContextAccessor httpContextAccessor)
    {
        _userService = userService;
        _refreshTokenStore = refreshTokenStore;
        _httpContextAccessor = httpContextAccessor;
    }

    public async Task Handle(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        var userIdClaim = _httpContextAccessor.HttpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrEmpty(userIdClaim) || !Guid.TryParse(userIdClaim, out var userId))
            throw new UnauthorizedAccessException();

        await _userService.ChangePasswordAsync(userId, request.CurrentPassword, request.NewPassword, cancellationToken);

        // Invalidate every existing refresh token so other sessions cannot outlive the change.
        await _refreshTokenStore.RevokeAllForUserAsync(userId, cancellationToken);
    }
}
