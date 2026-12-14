namespace NairaLedger.Tests.Application;

/// <summary>
/// Tests reversal state transitions, balance protection, locking, and idempotent replay.
/// </summary>
public class ReverseTransactionCommandTests
{
    private readonly Mock<ITransactionRepository> _transactionRepoMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<ILedgerQueryService> _ledgerQueryMock = new();
    private readonly Mock<IIdempotencyStore> _idempotencyStoreMock = new();
    private readonly Mock<ICurrentUser> _currentUserMock = new();
    private readonly Mock<ILogger<ReverseTransactionCommandHandler>> _loggerMock = new();
    private readonly ReverseTransactionCommandHandler _handler;
    private readonly Guid _adminId = Guid.NewGuid();

    public ReverseTransactionCommandTests()
    {
        _currentUserMock.SetupGet(u => u.UserId).Returns(_adminId);
        _currentUserMock.SetupGet(u => u.IsAdmin).Returns(true);
        _idempotencyStoreMock
            .Setup(s => s.GetResponseAsync<ReverseTransactionResponse>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ReverseTransactionResponse?)null);
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        _handler = new ReverseTransactionCommandHandler(
            _transactionRepoMock.Object,
            _unitOfWorkMock.Object,
            _ledgerQueryMock.Object,
            _idempotencyStoreMock.Object,
            _currentUserMock.Object,
            _loggerMock.Object);
    }

    [Fact]
    public async Task Handle_ValidTransaction_ShouldPersistLinkedReversalAndUpdateOriginal()
    {
        var original = CreateValidTransfer();
        SetupOriginal(original, balance: 1000);

        var response = await _handler.Handle(new ReverseTransactionCommand(original.Id, null), CancellationToken.None);

        response.ReversalTransactionId.Should().NotBeEmpty();
        original.Status.Should().Be(TransactionStatus.Reversed);

        Transaction? reversal = null;
        _transactionRepoMock.Verify(
            r => r.AddAsync(It.Is<Transaction>(tx =>
                tx.Type == TransactionType.Reversal
                && tx.OriginalTransactionId == original.Id
                && tx.InitiatedByUserId == _adminId
                && tx.Entries.Sum(e => e.Direction == LedgerEntryDirection.Debit ? e.Amount : -e.Amount) == 0
                && tx.Entries.All(e => e.Amount > 0)
                && CaptureReversal(tx, ref reversal)),
            It.IsAny<CancellationToken>()), Times.Once);

        reversal.Should().NotBeNull();
        original.Entries.Should().OnlyHaveUniqueItems();
        response.ReversalTransactionId.Should().Be(reversal!.Id);
        _idempotencyStoreMock.Verify(
            s => s.StoreResponseAsync(It.IsAny<string>(), response, It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_SecondRequestForSameOriginal_ShouldReplayWithoutStartingTransaction()
    {
        var originalId = Guid.NewGuid();
        var stored = new ReverseTransactionResponse(Guid.NewGuid(), "Transaction reversed successfully.");
        _idempotencyStoreMock
            .Setup(s => s.GetResponseAsync<ReverseTransactionResponse>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(stored);

        var response = await _handler.Handle(new ReverseTransactionCommand(originalId, null), CancellationToken.None);

        response.Should().Be(stored);
        _unitOfWorkMock.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _transactionRepoMock.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_OriginalAlreadyReversed_ShouldReturnExistingReversal()
    {
        var original = CreateValidTransfer();
        var reversal = Transaction.CreateReversal(original, _adminId);
        var existingId = reversal.Id;

        _transactionRepoMock.Setup(r => r.GetByIdWithEntriesAsync(original.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(original);
        _transactionRepoMock.Setup(r => r.GetReversalByOriginalIdAsync(original.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(reversal);

        var response = await _handler.Handle(new ReverseTransactionCommand(original.Id, null), CancellationToken.None);

        response.ReversalTransactionId.Should().Be(existingId);
        _transactionRepoMock.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWorkMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ReversalTransaction_ShouldThrow()
    {
        var original = CreateValidTransfer();
        var reversal = Transaction.CreateReversal(original, null);
        _transactionRepoMock.Setup(r => r.GetByIdWithEntriesAsync(reversal.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(reversal);

        Func<Task> act = () => _handler.Handle(new ReverseTransactionCommand(reversal.Id, null), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*cannot be reversed again*");
        _transactionRepoMock.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_InsufficientAffectedWalletBalance_ShouldRejectAndRollback()
    {
        var original = CreateValidTransfer();
        SetupOriginal(original, balance: 50);

        Func<Task> act = () => _handler.Handle(new ReverseTransactionCommand(original.Id, null), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Insufficient funds for reversal*");
        original.Status.Should().Be(TransactionStatus.Completed);
        _transactionRepoMock.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWorkMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ConcurrentDuplicate_ShouldReturnWinningResponse()
    {
        var original = CreateValidTransfer();
        SetupOriginal(original, balance: 1000);
        var stored = new ReverseTransactionResponse(Guid.NewGuid(), "Transaction reversed successfully.");

        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DuplicateReversalException());
        _idempotencyStoreMock
            .SetupSequence(s => s.GetResponseAsync<ReverseTransactionResponse>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ReverseTransactionResponse?)null)
            .ReturnsAsync(stored);

        var response = await _handler.Handle(new ReverseTransactionCommand(original.Id, null), CancellationToken.None);

        response.Should().Be(stored);
        _unitOfWorkMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenSaveFails_ShouldRollback()
    {
        var original = CreateValidTransfer();
        SetupOriginal(original, balance: 1000);
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Persistence failure."));

        Func<Task> act = () => _handler.Handle(new ReverseTransactionCommand(original.Id, null), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Persistence failure.");
        _unitOfWorkMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWorkMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_ShouldLockOriginalAndWalletsBeforeReadingBalance()
    {
        var original = CreateValidTransfer();
        var order = new List<string>();
        SetupOriginal(original, balance: 1000);

        _unitOfWorkMock.Setup(u => u.LockTransactionAsync(original.Id, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("original"))
            .Returns(Task.CompletedTask);
        _unitOfWorkMock.Setup(u => u.LockWalletsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("wallets"))
            .Returns(Task.CompletedTask);
        _ledgerQueryMock.Setup(q => q.GetBalanceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("balance"))
            .ReturnsAsync(1000);

        await _handler.Handle(new ReverseTransactionCommand(original.Id, null), CancellationToken.None);

        order.Should().ContainInOrder("original", "wallets", "balance");
    }

    [Fact]
    public async Task Handle_TransactionOutsideReversalWindow_ShouldThrow()
    {
        var original = CreateStaleTransfer(TimeSpan.FromMinutes(31));
        SetupOriginal(original, balance: 1000);

        Func<Task> act = () => _handler.Handle(new ReverseTransactionCommand(original.Id, null), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*30 minutes*");
    }

    private void SetupOriginal(Transaction original, decimal balance)
    {
        _transactionRepoMock.Setup(r => r.GetByIdWithEntriesAsync(original.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(original);

        var affectedWallet = original.Entries.Single(e => e.Direction == LedgerEntryDirection.Credit).WalletId;
        _ledgerQueryMock.Setup(q => q.GetBalanceAsync(affectedWallet, It.IsAny<CancellationToken>()))
            .ReturnsAsync(balance);
    }

    private static Transaction CreateValidTransfer()
    {
        var entries = new List<LedgerEntry>
        {
            new(Guid.NewGuid(), 1000, LedgerEntryDirection.Debit, "Send"),
            new(Guid.NewGuid(), 1000, LedgerEntryDirection.Credit, "Receive")
        };
        return new Transaction(TransactionReference.Generate(), TransactionType.Transfer, entries, null);
    }

    private static Transaction CreateStaleTransfer(TimeSpan age)
    {
        var tx = CreateValidTransfer();
        typeof(Transaction).GetProperty(nameof(Transaction.CreatedAt))!
            .SetValue(tx, DateTime.UtcNow - age);
        return tx;
    }

    private static bool CaptureReversal(Transaction tx, ref Transaction? captured)
    {
        captured = tx;
        return true;
    }
}
