using System;
using System.Collections.Generic;
using System.Text;

namespace NairaLedger.Application.Commands.Auth.ResetPasswd;

public class ResetPasswordCommandHandler : IRequestHandler<ResetPasswordCommand, Unit>
{
    private readonly IUserService _userService;
    private readonly IRefreshTokenStore _refreshTokenStore;
    private readonly ILogger<ResetPasswordCommandHandler> _logger;

    public ResetPasswordCommandHandler(
        IUserService userService,
        IRefreshTokenStore refreshTokenStore,
        ILogger<ResetPasswordCommandHandler> logger)
    {
        _userService = userService;
        _refreshTokenStore = refreshTokenStore;
        _logger = logger;
    }

    public async Task<Unit> Handle(ResetPasswordCommand request, CancellationToken cancellationToken)
    {
        var decodedToken = Uri.UnescapeDataString(request.Token);
        await _userService.ResetPasswordAsync(request.UserId, decodedToken, request.NewPassword, cancellationToken);

        // A reset invalidates all previously issued sessions.
        await _refreshTokenStore.RevokeAllForUserAsync(request.UserId, cancellationToken);

        _logger.LogInformation("Password reset successful for user {UserId}", request.UserId);
        return Unit.Value;
    }
}
