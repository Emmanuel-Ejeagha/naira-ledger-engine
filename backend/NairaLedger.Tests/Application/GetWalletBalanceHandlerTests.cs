namespace NairaLedger.Tests.Application;

/// <summary>
/// Tests for the wallet balance query handler, including ownership checks.
/// </summary>
public class GetWalletBalanceHandlerTests
{
    private readonly Mock<ILedgerQueryService> _ledgerMock = new();
    private readonly Mock<IWalletRepository> _walletRepoMock = new();
    private readonly Mock<ICurrentUser> _currentUserMock = new();
    private readonly Guid _callerId = Guid.NewGuid();

    public GetWalletBalanceHandlerTests()
    {
        _currentUserMock.SetupGet(u => u.UserId).Returns(_callerId);
    }

    [Fact]
    public async Task Handle_ShouldReturnBalanceFromLedgerService()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        var expectedBalance = 1500.75m;

        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(walletId, _callerId));
        _ledgerMock.Setup(l => l.GetBalanceAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedBalance);

        var handler = new GetWalletBalanceHandler(
            _ledgerMock.Object, _walletRepoMock.Object, _currentUserMock.Object);
        var query = new GetWalletBalanceQuery(walletId);

        // Act
        var result = await handler.Handle(query, CancellationToken.None);

        // Assert
        result.WalletId.Should().Be(walletId);
        result.Balance.Should().Be(expectedBalance);
        result.Currency.Should().Be("NGN");
    }

    [Fact]
    public async Task Handle_WhenWalletBelongsToAnotherUser_ShouldBeForbidden()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(walletId, Guid.NewGuid()));

        var handler = new GetWalletBalanceHandler(
            _ledgerMock.Object, _walletRepoMock.Object, _currentUserMock.Object);
        var query = new GetWalletBalanceQuery(walletId);

        // Act
        Func<Task> act = () => handler.Handle(query, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenAccessException>();
        _ledgerMock.Verify(
            l => l.GetBalanceAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    private static Wallet CreateWallet(Guid id, Guid ownerUserId)
    {
        var wallet = new Wallet(new UserId(ownerUserId));
        typeof(Wallet).GetProperty(nameof(Wallet.Id))!.SetValue(wallet, id);
        return wallet;
    }
}
