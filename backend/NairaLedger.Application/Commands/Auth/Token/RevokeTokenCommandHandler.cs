namespace NairaLedger.Application.Commands.Auth.Token;

/// <summary>
/// Revokes a single refresh token belonging to the authenticated caller.
/// </summary>
public class RevokeTokenCommandHandler : IRequestHandler<RevokeTokenCommand, Unit>
{
    private readonly IRefreshTokenStore _refreshTokenStore;
    private readonly ICurrentUser _currentUser;

    public RevokeTokenCommandHandler(IRefreshTokenStore refreshTokenStore, ICurrentUser currentUser)
    {
        _refreshTokenStore = refreshTokenStore;
        _currentUser = currentUser;
    }

    public async Task<Unit> Handle(RevokeTokenCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedAccessException();

        // Only the owner may revoke a token. An unknown token is treated as already revoked.
        var storedUserId = await _refreshTokenStore.ValidateAsync(request.RefreshToken, cancellationToken);
        if (storedUserId is not null && storedUserId != userId)
            throw new UnauthorizedAccessException("Invalid refresh token.");

        await _refreshTokenStore.RevokeAsync(request.RefreshToken, cancellationToken);
        return Unit.Value;
    }
}
