using NairaLedger.Application.Exceptions;
using NairaLedger.Application.Idempotency;

namespace NairaLedger.Application.Commands.ReverseTransaction;

/// <summary>
/// Reverses a completed transaction exactly once by creating a new balanced
/// transaction, updating the original state, and storing an idempotent response
/// in one database transaction.
/// </summary>
public class ReverseTransactionCommandHandler : IRequestHandler<ReverseTransactionCommand, ReverseTransactionResponse>
{
    private static readonly Guid BankFloatWalletId = new("00000000-0000-0000-0000-000000000001");

    private readonly ITransactionRepository _transactionRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILedgerQueryService _ledgerQueryService;
    private readonly IIdempotencyStore _idempotencyStore;
    private readonly ICurrentUser _currentUser;
    private readonly ILogger<ReverseTransactionCommandHandler> _logger;

    public ReverseTransactionCommandHandler(
        ITransactionRepository transactionRepository,
        IUnitOfWork unitOfWork,
        ILedgerQueryService ledgerQueryService,
        IIdempotencyStore idempotencyStore,
        ICurrentUser currentUser,
        ILogger<ReverseTransactionCommandHandler> logger)
    {
        _transactionRepository = transactionRepository;
        _unitOfWork = unitOfWork;
        _ledgerQueryService = ledgerQueryService;
        _idempotencyStore = idempotencyStore;
        _currentUser = currentUser;
        _logger = logger;
    }

    public async Task<ReverseTransactionResponse> Handle(ReverseTransactionCommand request, CancellationToken cancellationToken)
    {
        var idempotencyKey = IdempotencyKeyScope.Create(
            $"reversal:{request.TransactionId:N}",
            "single-reversal");

        var replay = await _idempotencyStore.GetResponseAsync<ReverseTransactionResponse>(
            idempotencyKey, cancellationToken);
        if (replay is not null)
            return replay;

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            // Lock the original first so a duplicate request observes the winning
            // request's status transition before creating any ledger entries.
            await _unitOfWork.LockTransactionAsync(request.TransactionId, cancellationToken);

            var original = await _transactionRepository.GetByIdWithEntriesAsync(
                request.TransactionId, cancellationToken);
            if (original is null)
                throw new InvalidOperationException("Original transaction not found.");

            if (original.Type == TransactionType.Reversal)
                throw new InvalidOperationException("Reversal transactions cannot be reversed again.");

            if (original.Status == TransactionStatus.Reversed)
            {
                var existing = await GetExistingResponseAsync(original.Id, idempotencyKey, cancellationToken);
                if (existing is null)
                {
                    throw new InvalidOperationException(
                        "The original transaction is marked as reversed, but its reversal could not be found.");
                }

                await _unitOfWork.RollbackTransactionAsync(cancellationToken);
                return existing;
            }

            if (original.Status != TransactionStatus.Completed)
                throw new InvalidOperationException("Only completed transactions can be reversed.");

            // Lock every wallet in deterministic order before evaluating balances.
            // This serializes reversals with transfers and other reversals touching
            // the same wallets and prevents opposing-wallet deadlocks.
            var walletIds = original.Entries.Select(e => e.WalletId).Distinct().ToArray();
            await _unitOfWork.LockWalletsAsync(walletIds, cancellationToken);

            // A credit in the original becomes a debit in the reversal and vice
            // versa. Evaluate the net effect per wallet so multi-entry transactions
            // cannot bypass the no-negative-balance rule.
            var walletEffects = original.Entries
                .GroupBy(e => e.WalletId)
                .Select(group => new
                {
                    WalletId = group.Key,
                    NetEffect = group.Sum(e =>
                        e.Direction == LedgerEntryDirection.Credit ? -e.Amount : e.Amount)
                });

            foreach (var effect in walletEffects)
            {
                // The system bank float is deliberately allowed to overdraft during
                // funding. Ordinary user wallets may never become negative.
                if (effect.WalletId == BankFloatWalletId || effect.NetEffect >= 0)
                    continue;

                var balance = await _ledgerQueryService.GetBalanceAsync(effect.WalletId, cancellationToken);
                if (balance + effect.NetEffect < 0)
                {
                    throw new InvalidOperationException(
                        $"Insufficient funds for reversal in wallet {effect.WalletId}.");
                }
            }

            var initiatedBy = request.InitiatedByUserId ?? _currentUser.UserId;
            var reversal = Transaction.CreateReversal(original, initiatedBy);
            var response = new ReverseTransactionResponse(reversal.Id, "Transaction reversed successfully.");

            await _transactionRepository.AddAsync(reversal, cancellationToken);
            await _idempotencyStore.StoreResponseAsync(idempotencyKey, response, cancellationToken);

            // Reversal entries, original status, outbox events, and idempotency record
            // either all commit or all roll back.
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            _logger.LogInformation(
                "Transaction {OriginalId} reversed by {InitiatedBy}. Reversal TxId: {ReversalId}",
                original.Id, initiatedBy, reversal.Id);

            return response;
        }
        catch (Exception ex) when (ex is DuplicateIdempotencyKeyException or DuplicateReversalException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);

            var existing = await GetExistingResponseAsync(request.TransactionId, idempotencyKey, cancellationToken);
            if (existing is not null)
            {
                _logger.LogInformation(
                    "Concurrent reversal for transaction {OriginalId} replayed the winning response.",
                    request.TransactionId);
                return existing;
            }

            throw;
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    private async Task<ReverseTransactionResponse?> GetExistingResponseAsync(
        Guid originalTransactionId,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var stored = await _idempotencyStore.GetResponseAsync<ReverseTransactionResponse>(
            idempotencyKey, cancellationToken);
        if (stored is not null)
            return stored;

        var reversal = await _transactionRepository.GetReversalByOriginalIdAsync(
            originalTransactionId, cancellationToken);
        return reversal is null
            ? null
            : new ReverseTransactionResponse(reversal.Id, "Transaction reversed successfully.");
    }
}
