using NairaLedger.Application.Exceptions;

namespace NairaLedger.Application.Commands.FundWallet;

/// <summary>
/// Initiates a Paystack payment session via the payment gateway.
/// </summary>
public class InitiateFundingCommandHandler : IRequestHandler<InitiateFundingCommand, InitiateFundingResponse>
{
    private readonly IPaymentGateway _paymentGateway;
    private readonly IWalletRepository _walletRepository;
    private readonly IUserService _userService;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<InitiateFundingCommandHandler> _logger;

    public InitiateFundingCommandHandler(
        IPaymentGateway paymentGateway,
        IWalletRepository walletRepository,
        IUserService userService,
        ICurrentUser currentUser,
        ILogger<InitiateFundingCommandHandler> logger)
    {
        _paymentGateway = paymentGateway;
        _walletRepository = walletRepository;
        _userService = userService;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<InitiateFundingResponse> Handle(InitiateFundingCommand request, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId ?? throw new UnauthorizedAccessException("Authentication is required.");

        // C-02: a caller may only initiate funding for their own wallet.
        var wallet = await _walletRepository.GetByIdAsync(request.WalletId, cancellationToken);
        if (wallet is null)
            throw new InvalidOperationException("Wallet not found.");

        if (!_currentUser.IsAdmin && wallet.UserId.Value != userId)
            throw new ForbiddenAccessException("You are not authorized to fund this wallet.");

        var user = await _userService.GetByIdAsync(userId, cancellationToken)
            ?? throw new UnauthorizedAccessException("User not found.");

        var result = await _paymentGateway.InitiatePaymentAsync(
            request.Amount, user.Email, request.CallbackUrl, request.WalletId, cancellationToken);

        _logger.LogInformation(
            "Initiated Paystack funding for wallet {WalletId} with reference {Reference}",
            request.WalletId, result.Reference);

        return new InitiateFundingResponse(result.AuthorizationUrl, result.Reference);
    }
}
