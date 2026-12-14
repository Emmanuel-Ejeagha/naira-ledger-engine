using NairaLedger.Application.Exceptions;

namespace NairaLedger.Application.Queries.GetWalletBalance;

/// <summary>
/// Handles balance queries by calling the ledger query service.
/// </summary>
public class GetWalletBalanceHandler : IRequestHandler<GetWalletBalanceQuery, WalletBalanceDto>
{
    private readonly ILedgerQueryService _ledgerQueryService;
    private readonly IWalletRepository _walletRepository;
    private readonly ICurrentUser _currentUser;

    public GetWalletBalanceHandler(
        ILedgerQueryService ledgerQueryService,
        IWalletRepository walletRepository,
        ICurrentUser currentUser)
    {
        _ledgerQueryService = ledgerQueryService;
        _walletRepository = walletRepository;
        _currentUser = currentUser;
    }

    public async Task<WalletBalanceDto> Handle(GetWalletBalanceQuery request, CancellationToken cancellationToken)
    {
        // C-02: only the wallet owner (or an admin) may read its balance.
        var wallet = await _walletRepository.GetByIdAsync(request.WalletId, cancellationToken);
        if (wallet is null)
            throw new InvalidOperationException("Wallet not found.");

        if (!_currentUser.IsAdmin &&
            (_currentUser.UserId is null || wallet.UserId.Value != _currentUser.UserId.Value))
        {
            throw new ForbiddenAccessException("You are not authorized to view this wallet's balance.");
        }

        var balance = await _ledgerQueryService.GetBalanceAsync(request.WalletId, cancellationToken);
        return new WalletBalanceDto(request.WalletId, balance, "NGN");
    }
}
