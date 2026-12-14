namespace NairaLedger.Tests.Application;

public class CreateWalletCommandTests
{
    private readonly Mock<IWalletRepository> _walletRepoMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<ICurrentUser> _currentUserMock = new();
    private readonly Mock<ILogger<CreateWalletCommandHandler>> _loggerMock = new();
    private readonly CreateWalletCommandHandler _handler;

    public CreateWalletCommandTests()
    {
        _handler = new CreateWalletCommandHandler(
            _walletRepoMock.Object,
            _unitOfWorkMock.Object,
            _currentUserMock.Object,
            _loggerMock.Object);
    }

    [Fact]
    public async Task Handle_WhenNotExistingWallet_ShouldCreateNewWallet()
    {
        // Arrange
        var userId = new UserId(Guid.NewGuid());
        _currentUserMock.SetupGet(u => u.UserId).Returns(userId.Value);
        var command = new CreateWalletCommand(userId, "Main");

        _walletRepoMock.Setup(r => r.GetByUserIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Wallet?)null);

        _unitOfWorkMock.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>()));
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()));
        _unitOfWorkMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()));

        // Act
        var response = await _handler.Handle(command, CancellationToken.None);

        // Assert
        response.WalletId.Should().NotBeEmpty();
        response.Message.Should().Contain("created");
        _walletRepoMock.Verify(r => r.AddAsync(It.IsAny<Wallet>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenWalletAlreadyExists_ShouldReturnExisting()
    {
        // Arrange
        var userId = new UserId(Guid.NewGuid());
        _currentUserMock.SetupGet(u => u.UserId).Returns(userId.Value);
        var existingWallet = new Wallet(userId, new WalletTag("Old"));
        _walletRepoMock.Setup(r => r.GetByUserIdAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingWallet);

        // Act
        var command = new CreateWalletCommand(userId, null);
        var response = await _handler.Handle(command, CancellationToken.None);

        // Assert
        response.WalletId.Should().Be(existingWallet.Id);
        response.Message.Should().Contain("already exists");
        _walletRepoMock.Verify(r => r.AddAsync(It.IsAny<Wallet>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenCreatingWalletForAnotherUser_ShouldBeForbidden()
    {
        // Arrange
        _currentUserMock.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        var command = new CreateWalletCommand(new UserId(Guid.NewGuid()), "Main");

        // Act
        Func<Task> act = () => _handler.Handle(command, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenAccessException>();
        _walletRepoMock.Verify(r => r.AddAsync(It.IsAny<Wallet>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
