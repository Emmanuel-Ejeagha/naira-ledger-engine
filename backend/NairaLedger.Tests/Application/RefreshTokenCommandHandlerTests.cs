namespace NairaLedger.Tests.Application;

/// <summary>
/// Regression tests for refresh-token rotation: the freshly minted access token
/// must retain the caller's role claims.
/// </summary>
public class RefreshTokenCommandHandlerTests
{
    [Fact]
    public async Task Handle_ShouldReissueRoleClaims()
    {
        var userId = Guid.NewGuid();
        var user = new UserDto(userId, "admin@example.com", "Admin User", true);

        var tokenService = new Mock<ITokenService>();
        tokenService
            .Setup(t => t.ValidateAccessToken("access"))
            .Returns(new ClaimsPrincipal(new ClaimsIdentity(
                new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "test")));
        tokenService.Setup(t => t.GenerateRefreshToken()).Returns("new-refresh");

        IEnumerable<Claim>? issuedClaims = null;
        tokenService
            .Setup(t => t.GenerateAccessToken(It.IsAny<IEnumerable<Claim>>()))
            .Callback<IEnumerable<Claim>>(claims => issuedClaims = claims.ToList())
            .Returns("new-access");

        var refreshStore = new Mock<IRefreshTokenStore>();
        refreshStore.Setup(s => s.ValidateAsync("refresh", It.IsAny<CancellationToken>())).ReturnsAsync(userId);

        var userService = new Mock<IUserService>();
        userService.Setup(s => s.GetByIdAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        userService.Setup(s => s.GetRolesAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { "Admin" });

        var handler = new RefreshTokenCommandHandler(tokenService.Object, refreshStore.Object, userService.Object);

        var result = await handler.Handle(new RefreshTokenCommand("access", "refresh"), CancellationToken.None);

        result.AccessToken.Should().Be("new-access");
        result.RefreshToken.Should().Be("new-refresh");
        issuedClaims.Should().Contain(c => c.Type == ClaimTypes.Role && c.Value == "Admin");
        issuedClaims.Should().Contain(c => c.Type == ClaimTypes.NameIdentifier && c.Value == userId.ToString());
        refreshStore.Verify(s => s.RevokeAsync("refresh", It.IsAny<CancellationToken>()), Times.Once);
    }
}
