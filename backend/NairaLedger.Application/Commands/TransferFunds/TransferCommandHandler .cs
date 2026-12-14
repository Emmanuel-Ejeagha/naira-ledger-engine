using NairaLedger.Application.Exceptions;
using NairaLedger.Application.Idempotency;

namespace NairaLedger.Application.Commands.TransferFunds;

public class TransferCommandHandler : IRequestHandler<TransferCommand, TransferResponse>
{
    private readonly IWalletRepository _walletRepository;
    private readonly ITransactionRepository _transactionRepository;
    private readonly ILedgerQueryService _ledgerQueryService;
    private readonly INotificationService _notificationService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;
    private readonly IIdempotencyStore _idempotencyStore;
    private readonly ILogger<TransferCommandHandler> _logger;

    public TransferCommandHandler(
        IWalletRepository walletRepository,
        ITransactionRepository transactionRepository,
        ILedgerQueryService ledgerQueryService,
        INotificationService notificationService,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IIdempotencyStore idempotencyStore,
        ILogger<TransferCommandHandler> logger)
    {
        _walletRepository = walletRepository;
        _transactionRepository = transactionRepository;
        _ledgerQueryService = ledgerQueryService;
        _notificationService = notificationService;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _idempotencyStore = idempotencyStore;
        _logger = logger;
    }

    public async Task<TransferResponse> Handle(TransferCommand request, CancellationToken cancellationToken)
    {
        // Scope by actor and wallet so one client key can never be replayed
        // against another user's or wallet's transfer.
        var actorScope = _currentUser.IsAdmin
            ? "admin"
            : _currentUser.UserId?.ToString("N") ?? "anonymous";

        var idempotencyKey = IdempotencyKeyScope.Create(
            $"transfer:{actorScope}:{request.FromWalletId:N}",
            request.IdempotencyKey);

        // Fast replay path: never start a transaction for an operation that has
        // already committed. The unique key check below closes the concurrent race.
        var replay = await _idempotencyStore.GetResponseAsync<TransferResponse>(idempotencyKey, cancellationToken);
        if (replay is not null)
        {
            _logger.LogInformation(
                "Replayed transfer for wallet {FromWalletId} using idempotency key {IdempotencyKey}.",
                request.FromWalletId, idempotencyKey);
            return replay;
        }

        var fromWallet = await _walletRepository.GetByIdAsync(request.FromWalletId, cancellationToken);
        if (fromWallet is null || !fromWallet.IsActive)
            throw new InvalidOperationException("Sender wallet not found or inactive.");

        // C-01: never allow a caller to spend from a wallet they do not own.
        if (!_currentUser.IsAdmin &&
            (_currentUser.UserId is null || fromWallet.UserId.Value != _currentUser.UserId.Value))
        {
            _logger.LogWarning(
                "Blocked transfer from wallet {FromWalletId} by user {UserId}: caller does not own the wallet.",
                request.FromWalletId, _currentUser.UserId);
            throw new ForbiddenAccessException("You are not authorized to transfer from this wallet.");
        }

        var toWallet = await _walletRepository.GetByIdAsync(request.ToWalletId, cancellationToken);
        if (toWallet is null || !toWallet.IsActive)
            throw new InvalidOperationException("Recipient wallet not found or inactive.");

        if (fromWallet.Id == toWallet.Id)
            throw new InvalidOperationException("You cannot transfer to the same wallet.");

        var reference = TransactionReference.Generate();
        var entries = new List<LedgerEntry>
        {
            new(request.FromWalletId, request.Amount, LedgerEntryDirection.Debit, "Transfer: debit sender"),
            new(request.ToWalletId, request.Amount, LedgerEntryDirection.Credit, "Transfer: credit receiver")
        };

        var transaction = new Transaction(reference, TransactionType.Transfer, entries, null);
        var response = new TransferResponse(transaction.Id, "Transfer completed successfully.");

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            // Serialize all transfers touching either wallet, then read the balance
            // under the lock. This is the double-spend guard.
            await _unitOfWork.LockWalletsAsync(
                new[] { request.FromWalletId, request.ToWalletId },
                cancellationToken);

            var balance = await _ledgerQueryService.GetBalanceAsync(request.FromWalletId, cancellationToken);
            if (balance < request.Amount)
                throw new InvalidOperationException("Insufficient funds.");

            await _transactionRepository.AddAsync(transaction, cancellationToken);

            // Stored in the same transaction as the ledger entries. Either both
            // the transfer and the replay response commit, or neither does.
            await _idempotencyStore.StoreResponseAsync(idempotencyKey, response, cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch (DuplicateIdempotencyKeyException)
        {
            // A concurrent request with the same key won. Roll back our attempt and
            // return the response that was committed by the winner.
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);

            var stored = await _idempotencyStore.GetResponseAsync<TransferResponse>(idempotencyKey, cancellationToken);
            if (stored is not null)
            {
                _logger.LogInformation(
                    "Concurrent transfer with idempotency key {IdempotencyKey} replayed the winning response.",
                    idempotencyKey);
                return stored;
            }

            throw;
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }

        _logger.LogInformation(
            "Transfer completed: {Amount} NGN from {From} to {To} (Ref: {Ref})",
            request.Amount, request.FromWalletId, request.ToWalletId, reference.Value);

        // Notifications are best-effort; the transfer is already committed and must
        // not be reported as failed (or retried) because of a transport outage.
        try
        {
            var senderMessage = $"You sent NGN {request.Amount:N2} to wallet {request.ToWalletId.ToString()[..8]}…";
            await _notificationService.SendToUserAsync(fromWallet.UserId.Value, senderMessage, cancellationToken);

            var receiverMessage = $"You received NGN {request.Amount:N2} from wallet {request.FromWalletId.ToString()[..8]}…";
            await _notificationService.SendToUserAsync(toWallet.UserId.Value, receiverMessage, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Transfer {TransactionId} committed but real-time notifications failed.", transaction.Id);
        }

        return response;
    }
}
