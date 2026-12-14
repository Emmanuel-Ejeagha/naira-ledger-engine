namespace NairaLedger.Tests.Application;

/// <summary>
/// Tests transfer command handler including balance and ownership checks.
/// </summary>
public class TransferCommandTests
{
    private readonly Mock<IWalletRepository> _walletRepoMock = new();
    private readonly Mock<ITransactionRepository> _transactionRepoMock = new();
    private readonly Mock<ILedgerQueryService> _ledgerQueryMock = new();
    private readonly Mock<INotificationService> _notificationMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<ICurrentUser> _currentUserMock = new();
    private readonly Mock<IIdempotencyStore> _idempotencyStoreMock = new();
    private readonly Mock<ILogger<TransferCommandHandler>> _loggerMock = new();
    private readonly TransferCommandHandler _handler;

    public TransferCommandTests()
    {
        _idempotencyStoreMock
            .Setup(s => s.GetResponseAsync<TransferResponse>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TransferResponse?)null);

        _handler = new TransferCommandHandler(
            _walletRepoMock.Object,
            _transactionRepoMock.Object,
            _ledgerQueryMock.Object,
            _notificationMock.Object,
            _unitOfWorkMock.Object,
            _currentUserMock.Object,
            _idempotencyStoreMock.Object,
            _loggerMock.Object);
    }

    [Fact]
    public async Task Handle_WithSufficientFunds_ShouldSucceed()
    {
        var callerId = Guid.NewGuid();
        var fromId = Guid.NewGuid();
        var toId = Guid.NewGuid();

        var fromWallet = CreateWallet(fromId, callerId);
        var toWallet = CreateWallet(toId, Guid.NewGuid());

        _currentUserMock.SetupGet(u => u.UserId).Returns(callerId);
        _walletRepoMock.Setup(r => r.GetByIdAsync(fromId, It.IsAny<CancellationToken>())).ReturnsAsync(fromWallet);
        _walletRepoMock.Setup(r => r.GetByIdAsync(toId, It.IsAny<CancellationToken>())).ReturnsAsync(toWallet);
        _ledgerQueryMock.Setup(q => q.GetBalanceAsync(fromId, It.IsAny<CancellationToken>())).ReturnsAsync(2000);
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _notificationMock
            .Setup(n => n.SendToUserAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var command = new TransferCommand(fromId, toId, 500, new IdempotencyKey(Guid.NewGuid().ToString()));

        var response = await _handler.Handle(command, CancellationToken.None);

        response.TransactionId.Should().NotBeEmpty();
        response.Message.Should().Contain("completed");
        _transactionRepoMock.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Once);
        _idempotencyStoreMock.Verify(
            s => s.StoreResponseAsync(It.IsAny<string>(), It.IsAny<TransferResponse>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_InsufficientBalance_ShouldThrow()
    {
        var callerId = Guid.NewGuid();
        var fromId = Guid.NewGuid();
        var toId = Guid.NewGuid();

        var fromWallet = CreateWallet(fromId, callerId);
        var toWallet = CreateWallet(toId, Guid.NewGuid());

        _currentUserMock.SetupGet(u => u.UserId).Returns(callerId);
        _walletRepoMock.Setup(r => r.GetByIdAsync(fromId, It.IsAny<CancellationToken>())).ReturnsAsync(fromWallet);
        _walletRepoMock.Setup(r => r.GetByIdAsync(toId, It.IsAny<CancellationToken>())).ReturnsAsync(toWallet);
        _ledgerQueryMock.Setup(q => q.GetBalanceAsync(fromId, It.IsAny<CancellationToken>())).ReturnsAsync(200);

        var command = new TransferCommand(fromId, toId, 500, new IdempotencyKey(Guid.NewGuid().ToString()));

        Func<Task> act = () => _handler.Handle(command, CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Insufficient funds*");

        _transactionRepoMock.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
        _unitOfWorkMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_ShouldLockWalletsBeforeReadingBalance()
    {
        var callerId = Guid.NewGuid();
        var fromId = Guid.NewGuid();
        var toId = Guid.NewGuid();
        var order = new List<string>();

        _currentUserMock.SetupGet(u => u.UserId).Returns(callerId);
        _walletRepoMock.Setup(r => r.GetByIdAsync(fromId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(fromId, callerId));
        _walletRepoMock.Setup(r => r.GetByIdAsync(toId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(toId, Guid.NewGuid()));

        _unitOfWorkMock
            .Setup(u => u.LockWalletsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("lock"))
            .Returns(Task.CompletedTask);
        _ledgerQueryMock
            .Setup(q => q.GetBalanceAsync(fromId, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("balance"))
            .ReturnsAsync(2000);
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var command = new TransferCommand(fromId, toId, 500, new IdempotencyKey(Guid.NewGuid().ToString()));

        await _handler.Handle(command, CancellationToken.None);

        order.Should().ContainInOrder("lock", "balance");
    }

    [Fact]
    public async Task Handle_WithStoredResponse_ShouldReplayWithoutStartingTransaction()
    {
        var fromId = Guid.NewGuid();
        var toId = Guid.NewGuid();
        var stored = new TransferResponse(Guid.NewGuid(), "Transfer completed successfully.");

        _idempotencyStoreMock
            .Setup(s => s.GetResponseAsync<TransferResponse>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(stored);

        var command = new TransferCommand(fromId, toId, 500, "same-key");

        var response = await _handler.Handle(command, CancellationToken.None);

        response.Should().Be(stored);
        _unitOfWorkMock.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _transactionRepoMock.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenConcurrentDuplicateWins_ShouldReturnStoredResponse()
    {
        var callerId = Guid.NewGuid();
        var fromId = Guid.NewGuid();
        var toId = Guid.NewGuid();
        var stored = new TransferResponse(Guid.NewGuid(), "Transfer completed successfully.");

        _currentUserMock.SetupGet(u => u.UserId).Returns(callerId);
        _walletRepoMock.Setup(r => r.GetByIdAsync(fromId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(fromId, callerId));
        _walletRepoMock.Setup(r => r.GetByIdAsync(toId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(toId, Guid.NewGuid()));
        _ledgerQueryMock.Setup(q => q.GetBalanceAsync(fromId, It.IsAny<CancellationToken>())).ReturnsAsync(2000);
        _unitOfWorkMock
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DuplicateIdempotencyKeyException());
        _idempotencyStoreMock
            .SetupSequence(s => s.GetResponseAsync<TransferResponse>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((TransferResponse?)null)
            .ReturnsAsync(stored);

        var command = new TransferCommand(fromId, toId, 500, "racing-key");

        var response = await _handler.Handle(command, CancellationToken.None);

        response.Should().Be(stored);
        _unitOfWorkMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenCallerDoesNotOwnSenderWallet_ShouldBeForbidden()
    {
        var fromId = Guid.NewGuid();
        var toId = Guid.NewGuid();
        var fromWallet = CreateWallet(fromId, Guid.NewGuid());
        var toWallet = CreateWallet(toId, Guid.NewGuid());

        // Authenticated caller is someone else.
        _currentUserMock.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        _walletRepoMock.Setup(r => r.GetByIdAsync(fromId, It.IsAny<CancellationToken>())).ReturnsAsync(fromWallet);
        _walletRepoMock.Setup(r => r.GetByIdAsync(toId, It.IsAny<CancellationToken>())).ReturnsAsync(toWallet);

        var command = new TransferCommand(fromId, toId, 500, new IdempotencyKey(Guid.NewGuid().ToString()));

        Func<Task> act = () => _handler.Handle(command, CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenAccessException>();
        _transactionRepoMock.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenCallerIsAdmin_ShouldAllowTransferFromAnyWallet()
    {
        var fromId = Guid.NewGuid();
        var toId = Guid.NewGuid();
        var fromWallet = CreateWallet(fromId, Guid.NewGuid());
        var toWallet = CreateWallet(toId, Guid.NewGuid());

        _currentUserMock.SetupGet(u => u.IsAdmin).Returns(true);
        _walletRepoMock.Setup(r => r.GetByIdAsync(fromId, It.IsAny<CancellationToken>())).ReturnsAsync(fromWallet);
        _walletRepoMock.Setup(r => r.GetByIdAsync(toId, It.IsAny<CancellationToken>())).ReturnsAsync(toWallet);
        _ledgerQueryMock.Setup(q => q.GetBalanceAsync(fromId, It.IsAny<CancellationToken>())).ReturnsAsync(2000);
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _notificationMock
            .Setup(n => n.SendToUserAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var command = new TransferCommand(fromId, toId, 500, new IdempotencyKey(Guid.NewGuid().ToString()));

        var response = await _handler.Handle(command, CancellationToken.None);

        response.Message.Should().Contain("completed");
    }

    private static Wallet CreateWallet(Guid id, Guid ownerUserId)
    {
        var wallet = new Wallet(new UserId(ownerUserId));
        typeof(Wallet).GetProperty(nameof(Wallet.Id))!.SetValue(wallet, id);
        typeof(Wallet).GetProperty(nameof(Wallet.IsActive))!.SetValue(wallet, true);
        return wallet;
    }
}
