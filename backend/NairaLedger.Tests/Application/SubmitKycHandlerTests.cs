namespace NairaLedger.Tests.Application;

/// <summary>
/// Tests that KYC submission is restricted to the wallet owner (or an admin).
/// </summary>
public class SubmitKycHandlerTests
{
    private readonly Mock<IWalletRepository> _walletRepoMock = new();
    private readonly Mock<IUnitOfWork> _unitOfWorkMock = new();
    private readonly Mock<ICurrentUser> _currentUserMock = new();
    private readonly SubmitKycHandler _handler;

    public SubmitKycHandlerTests()
    {
        _handler = new SubmitKycHandler(
            _walletRepoMock.Object,
            _unitOfWorkMock.Object,
            _currentUserMock.Object);
    }

    [Fact]
    public async Task Handle_WhenCallerOwnsWallet_ShouldSubmitKyc()
    {
        var userId = Guid.NewGuid();
        var wallet = CreateWallet(Guid.NewGuid(), userId);
        _currentUserMock.SetupGet(u => u.UserId).Returns(userId);
        _walletRepoMock.Setup(r => r.GetByIdAsync(wallet.Id, It.IsAny<CancellationToken>())).ReturnsAsync(wallet);
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        await _handler.Handle(
            new SubmitKycCommand(wallet.Id, "Ada Lovelace", "12345678901", "NationalId"),
            CancellationToken.None);

        wallet.KycLevel.Should().Be(KycLevel.Tier1);
        wallet.KycFullName.Should().Be("Ada Lovelace");
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Handle_WhenCallerDoesNotOwnWallet_ShouldBeForbidden()
    {
        var wallet = CreateWallet(Guid.NewGuid(), Guid.NewGuid());
        _currentUserMock.SetupGet(u => u.UserId).Returns(Guid.NewGuid());
        _walletRepoMock.Setup(r => r.GetByIdAsync(wallet.Id, It.IsAny<CancellationToken>())).ReturnsAsync(wallet);

        Func<Task> act = () => _handler.Handle(
            new SubmitKycCommand(wallet.Id, "Attacker", "000", "NationalId"),
            CancellationToken.None);

        await act.Should().ThrowAsync<ForbiddenAccessException>();
        wallet.KycLevel.Should().Be(KycLevel.Unverified);
        _unitOfWorkMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Handle_WhenCallerIsAdmin_ShouldAllowSubmission()
    {
        var wallet = CreateWallet(Guid.NewGuid(), Guid.NewGuid());
        _currentUserMock.SetupGet(u => u.IsAdmin).Returns(true);
        _walletRepoMock.Setup(r => r.GetByIdAsync(wallet.Id, It.IsAny<CancellationToken>())).ReturnsAsync(wallet);
        _unitOfWorkMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        await _handler.Handle(
            new SubmitKycCommand(wallet.Id, "Admin Submitted", "999", "Passport"),
            CancellationToken.None);

        wallet.KycLevel.Should().Be(KycLevel.Tier1);
    }

    private static Wallet CreateWallet(Guid id, Guid ownerUserId)
    {
        var wallet = new Wallet(new UserId(ownerUserId));
        typeof(Wallet).GetProperty(nameof(Wallet.Id))!.SetValue(wallet, id);
        return wallet;
    }
}
