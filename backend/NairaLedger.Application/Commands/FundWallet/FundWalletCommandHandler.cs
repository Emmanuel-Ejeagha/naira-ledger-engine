using NairaLedger.Application.Exceptions;
using NairaLedger.Application.Idempotency;

namespace NairaLedger.Application.Commands.FundWallet;

/// <summary>
/// Handles wallet funding by creating a balanced double‑entry transaction.
/// </summary>
public class FundWalletCommandHandler : IRequestHandler<FundWalletCommand, FundWalletResponse>
{
    private readonly IWalletRepository _walletRepository;
    private readonly ITransactionRepository _transactionRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notificationService;
    private readonly IIdempotencyStore _idempotencyStore;
    private readonly IEmailService _emailService;
    private readonly ILogger<FundWalletCommandHandler> _logger;

    public FundWalletCommandHandler(
        IWalletRepository walletRepository,
        ITransactionRepository transactionRepository,
        IUnitOfWork unitOfWork,
        INotificationService notificationService,
        IIdempotencyStore idempotencyStore,
        IEmailService emailService,
        ILogger<FundWalletCommandHandler> logger)
    {
        _walletRepository = walletRepository;
        _transactionRepository = transactionRepository;
        _unitOfWork = unitOfWork;
        _notificationService = notificationService;
        _idempotencyStore = idempotencyStore;
        _emailService = emailService;
        _logger = logger;
    }

    public async Task<FundWalletResponse> Handle(FundWalletCommand request, CancellationToken cancellationToken)
    {
        var idempotencyKey = IdempotencyKeyScope.Create(
            $"funding:{request.WalletId:N}",
            request.IdempotencyKey);

        var replay = await _idempotencyStore.GetResponseAsync<FundWalletResponse>(idempotencyKey, cancellationToken);
        if (replay is not null)
        {
            _logger.LogInformation(
                "Replayed funding for wallet {WalletId} using idempotency key {IdempotencyKey}.",
                request.WalletId, idempotencyKey);
            return replay;
        }

        var wallet = await _walletRepository.GetByIdAsync(request.WalletId, cancellationToken);
        if (wallet is null)
            throw new InvalidOperationException($"Wallet {request.WalletId} not found.");
        if (!wallet.IsActive)
            throw new InvalidOperationException("Cannot fund an inactive wallet.");

        var bankWalletId = new Guid("00000000-0000-0000-0000-000000000001");
        var reference = TransactionReference.Generate();

        var entries = new List<LedgerEntry>
        {
            new(bankWalletId, request.Amount, LedgerEntryDirection.Debit, "Funding: debit bank float"),
            new(request.WalletId, request.Amount, LedgerEntryDirection.Credit, "Funding: credit user wallet")
        };

        var transaction = new Transaction(reference, TransactionType.Funding, entries, null);
        var response = new FundWalletResponse(transaction.Id, 0, "Wallet funded successfully.");

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            await _unitOfWork.LockWalletsAsync(new[] { request.WalletId }, cancellationToken);
            await _transactionRepository.AddAsync(transaction, cancellationToken);
            await _idempotencyStore.StoreResponseAsync(idempotencyKey, response, cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch (DuplicateIdempotencyKeyException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);

            var stored = await _idempotencyStore.GetResponseAsync<FundWalletResponse>(idempotencyKey, cancellationToken);
            if (stored is not null)
            {
                _logger.LogInformation(
                    "Concurrent funding with idempotency key {IdempotencyKey} replayed the winning response.",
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
            "Funded wallet {WalletId} with {Amount} NGN (TxRef: {Ref})",
            request.WalletId, request.Amount, reference.Value);

        // Funding is already committed. Email and real-time delivery are independent,
        // best-effort notifications and must not cause a duplicate financial retry.
        try
        {
            var ownerInfo = await _walletRepository.GetOwnerInfoAsync(wallet.Id, cancellationToken);
            if (ownerInfo is not null)
            {
                await _emailService.SendWalletFundedEmailAsync(
                    ownerInfo.Email, ownerInfo.FullName, request.Amount, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send funding email for wallet {WalletId}", request.WalletId);
        }

        try
        {
            await _notificationService.SendToUserAsync(
                wallet.UserId.Value,
                $"Your wallet has been credited with NGN {request.Amount:N2}.",
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Funding {TransactionId} committed but real-time notification failed.", transaction.Id);
        }

        return response;
    }
}
