namespace NairaLedger.Tests.Application;

/// <summary>
/// Tests for the GetTransactionHistory query handler, including ownership checks.
/// </summary>
public class GetTransactionHistoryHandlerTests
{
    private readonly Mock<ITransactionQueryService> _queryServiceMock = new();
    private readonly Mock<IWalletRepository> _walletRepoMock = new();
    private readonly Mock<ICurrentUser> _currentUserMock = new();
    private readonly GetTransactionHistoryHandler _handler;
    private readonly Guid _callerId = Guid.NewGuid();

    public GetTransactionHistoryHandlerTests()
    {
        _currentUserMock.SetupGet(u => u.UserId).Returns(_callerId);
        _handler = new GetTransactionHistoryHandler(
            _queryServiceMock.Object,
            _walletRepoMock.Object,
            _currentUserMock.Object);
    }

    [Fact]
    public async Task Handle_ShouldReturnPagedResponseFromService()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        var expectedResponse = new PagedResponse<TransactionDto>(
            new List<TransactionDto>
            {
                new(Guid.NewGuid(), "NW-20250101-ABC", "Transfer", "Completed", 500, DateTime.UtcNow)
            },
            "next-cursor",
            true);

        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(walletId, _callerId));
        _queryServiceMock
            .Setup(s => s.GetTransactionsAsync(walletId, "start-cursor", 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedResponse);

        var query = new GetTransactionHistoryQuery(walletId, "start-cursor", 20);

        // Act
        var result = await _handler.Handle(query, CancellationToken.None);

        // Assert
        result.Should().BeEquivalentTo(expectedResponse);
        _queryServiceMock.Verify(
            s => s.GetTransactionsAsync(walletId, "start-cursor", 20, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WhenCursorIsNull_ShouldPassNullToService()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        var expected = new PagedResponse<TransactionDto>(Array.Empty<TransactionDto>(), null, false);

        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(walletId, _callerId));
        _queryServiceMock
            .Setup(s => s.GetTransactionsAsync(walletId, null, 10, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var query = new GetTransactionHistoryQuery(walletId, null, 10);

        // Act
        var result = await _handler.Handle(query, CancellationToken.None);

        // Assert
        result.Items.Should().BeEmpty();
        result.HasMore.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_WithEmptyList_ShouldReturnEmptyResponse()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        var expected = new PagedResponse<TransactionDto>(Array.Empty<TransactionDto>(), null, false);

        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(walletId, _callerId));
        _queryServiceMock
            .Setup(s => s.GetTransactionsAsync(walletId, null, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var query = new GetTransactionHistoryQuery(walletId, null, 50);

        // Act
        var result = await _handler.Handle(query, CancellationToken.None);

        // Assert
        result.Items.Should().BeEmpty();
        result.HasMore.Should().BeFalse();
        result.NextCursor.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ShouldPassCorrectPageSizeEvenIfDefault()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        var expected = new PagedResponse<TransactionDto>(Array.Empty<TransactionDto>(), null, false);

        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(walletId, _callerId));
        _queryServiceMock
            .Setup(s => s.GetTransactionsAsync(walletId, null, 20, It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var query = new GetTransactionHistoryQuery(walletId, null); // page size defaults to 20

        // Act
        await _handler.Handle(query, CancellationToken.None);

        // Assert
        _queryServiceMock.Verify(
            s => s.GetTransactionsAsync(walletId, null, 20, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task Handle_WhenServiceThrows_ShouldPropagateException()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(walletId, _callerId));
        _queryServiceMock
            .Setup(s => s.GetTransactionsAsync(walletId, null, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("DB failure"));

        var query = new GetTransactionHistoryQuery(walletId, null);

        // Act
        Func<Task> act = () => _handler.Handle(query, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*DB failure*");
    }

    [Fact]
    public async Task Handle_WhenWalletBelongsToAnotherUser_ShouldBeForbidden()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(CreateWallet(walletId, Guid.NewGuid()));

        var query = new GetTransactionHistoryQuery(walletId, null);

        // Act
        Func<Task> act = () => _handler.Handle(query, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<ForbiddenAccessException>();
        _queryServiceMock.Verify(
            s => s.GetTransactionsAsync(It.IsAny<Guid>(), It.IsAny<string?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task Handle_WhenWalletMissing_ShouldThrowNotFound()
    {
        // Arrange
        var walletId = Guid.NewGuid();
        _walletRepoMock.Setup(r => r.GetByIdAsync(walletId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((Wallet?)null);

        var query = new GetTransactionHistoryQuery(walletId, null);

        // Act
        Func<Task> act = () => _handler.Handle(query, CancellationToken.None);

        // Assert
        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not found*");
    }

    private static Wallet CreateWallet(Guid id, Guid ownerUserId)
    {
        var wallet = new Wallet(new UserId(ownerUserId));
        typeof(Wallet).GetProperty(nameof(Wallet.Id))!.SetValue(wallet, id);
        return wallet;
    }
}
