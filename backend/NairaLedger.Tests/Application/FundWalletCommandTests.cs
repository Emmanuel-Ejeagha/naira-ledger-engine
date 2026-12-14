namespace NairaLedger.Tests.Application;

/// <summary>
/// Tests for FundWalletCommandHandler covering success, inactive wallet, and missing wallet scenarios.
/// </summary>
public class FundWalletCommandTests
{
    private readonly Mock<IWalletRepository> _walletRepoMock = new();
    private readonly Mock<ITransactionRepository> _transactionRepoMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<INotificationService> _notificationMock = new();
    private readonly Mock<IIdempotencyStore> _idempotencyStoreMock = new();
    private readonly Mock<IEmailService> _emailServiceMock = new();
    private readonly Mock<ILogger<FundWalletCommandHandler>> _loggerMock = new();
    private readonly FundWalletCommandHandler _handler;

    public FundWalletCommandTests()
    {
        _idempotencyStoreMock
            .Setup(s => s.GetResponseAsync<FundWalletResponse>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FundWalletResponse?)null);

        _handler = new FundWalletCommandHandler(
            _walletRepoMock.Object,
            _transactionRepoMock.Object,
            _unitOfWorkMock.Object,
            _notificationMock.Object,
            _idempotencyStoreMock.Object,
            _emailServiceMock.Object,
            _loggerMock.Object);
    }

    [Fact]
    public async Task Handle_ValidActiveWallet_ShouldSucceedAndPersistTransaction()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        var wallet = CreateWallet(walletId, isActive: true);

        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(wallet);
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _notificationMock
            .Setup(n => n.SendToUserAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var command = new FundWalletCommand(walletId, 5000, new IdempotencyKey(Guid.NewGuid().ToString()));

        // Act
        var response = await _handler.Handle(command, CancellationToken.None);

        // Assert
        response.TransactionId.Should().NotBeEmpty();
        response.Message.Should().Contain("funded");
        _transactionRepoMock.Verify(
            r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()),
            Times.Once);
        _idempotencyStoreMock.Verify(
            s => s.StoreResponseAsync(It.IsAny<string>(), It.IsAny<FundWalletResponse>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WithStoredResponse_ShouldReplayWithoutStartingTransaction()
    {
        var walletId = Guid.NewGuid();
        var stored = new FundWalletResponse(Guid.NewGuid(), 0, "Wallet funded successfully.");

        _idempotencyStoreMock
            .Setup(s => s.GetResponseAsync<FundWalletResponse>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(stored);

        var command = new FundWalletCommand(walletId, 5000, "same-key");

        var response = await _handler.Handle(command, CancellationToken.None);

        response.Should().Be(stored);
        _unitOfWorkMock.Verify(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
        _transactionRepoMock.Verify(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenConcurrentDuplicateWins_ShouldReturnStoredResponse()
    {
        var walletId = Guid.NewGuid();
        var stored = new FundWalletResponse(Guid.NewGuid(), 0, "Wallet funded successfully.");

        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(walletId, isActive: true));
        _unitOfWorkMock
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new DuplicateIdempotencyKeyException());
        _idempotencyStoreMock
            .SetupSequence(s => s.GetResponseAsync<FundWalletResponse>(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((FundWalletResponse?)null)
            .ReturnsAsync(stored);

        var command = new FundWalletCommand(walletId, 100, "racing-key");

        var response = await _handler.Handle(command, CancellationToken.None);

        response.Should().Be(stored);
        _unitOfWorkMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_InactiveWallet_ShouldThrowInvalidOperationException()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        var inactiveWallet = CreateWallet(walletId, isActive: false);

        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(inactiveWallet);

        var command = new FundWalletCommand(walletId, 100, new IdempotencyKey(Guid.NewGuid().ToString()));

        // Act
        Func<Task> act = () => _handler.Handle(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*inactive*");
    }

    [Fact]
    public async Task Handle_WalletNotFound_ShouldThrowInvalidOperationException()
    {
        // Arrange
        var missingWalletId = Guid.NewGuid();
        _walletRepoMock.Setup(r => r.GetByIdAsync(missingWalletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Wallet?)null);

        var command = new FundWalletCommand(missingWalletId, 50, new IdempotencyKey(Guid.NewGuid().ToString()));

        // Act
        Func<Task> act = () => _handler.Handle(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*not found*");
    }

    /// <summary>
    /// Creates a Wallet aggregate with a specific ID and active status.
    /// Uses reflection to set the private setters because the domain model
    /// intentionally forbids external mutation of these properties.
    /// </summary>
    private static Wallet CreateWallet(Guid id, bool isActive)
    {
        var wallet = new Wallet(new UserId(Guid.NewGuid()));

        typeof(Wallet).GetProperty(nameof(Wallet.Id))!
            .SetValue(wallet, id);

        typeof(Wallet).GetProperty(nameof(Wallet.IsActive))!
            .SetValue(wallet, isActive);

        return wallet;
    }
}
