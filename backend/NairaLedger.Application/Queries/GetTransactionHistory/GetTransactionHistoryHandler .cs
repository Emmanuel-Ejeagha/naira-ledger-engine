using NairaLedger.Application.Exceptions;

namespace NairaLedger.Application.Queries.GetTransactionHistory;

/// <summary>
/// Handles transaction history queries via ITransactionQueryService.
/// </summary>
public class GetTransactionHistoryHandler : IRequestHandler<GetTransactionHistoryQuery, PagedResponse<TransactionDto>>
{
    private readonly ITransactionQueryService _transactionQueryService;
    private readonly IWalletRepository _walletRepository;
    private readonly ICurrentUser _currentUser;

    public GetTransactionHistoryHandler(
        ITransactionQueryService transactionQueryService,
        IWalletRepository walletRepository,
        ICurrentUser currentUser)
    {
        _transactionQueryService = transactionQueryService;
        _walletRepository = walletRepository;
        _currentUser = currentUser;
    }

    public async Task<PagedResponse<TransactionDto>> Handle(GetTransactionHistoryQuery request, CancellationToken cancellationToken)
    {
        // C-02: only the wallet owner (or an admin) may read its history.
        var wallet = await _walletRepository.GetByIdAsync(request.WalletId, cancellationToken);
        if (wallet is null)
            throw new InvalidOperationException("Wallet not found.");

        if (!_currentUser.IsAdmin &&
            (_currentUser.UserId is null || wallet.UserId.Value != _currentUser.UserId.Value))
        {
            throw new ForbiddenAccessException("You are not authorized to view this wallet's transactions.");
        }

        return await _transactionQueryService.GetTransactionsAsync(
            request.WalletId, request.Cursor, request.PageSize, cancellationToken);
    }
}
