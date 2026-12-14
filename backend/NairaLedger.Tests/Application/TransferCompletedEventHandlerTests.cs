namespace NairaLedger.Tests.Application;

/// <summary>
/// Tests the TransferCompletedEventHandler email notification flow.
/// </summary>
public class TransferCompletedEventHandlerTests
{
    [Fact]
    public async Task Handle_ShouldSendDebitAndCreditAlerts()
    {
        // Arrange
        var mockNotification = new Mock<INotificationService>();
        var mockEmail = new Mock<IEmailService>();
        var mockWallet = new Mock<IWalletRepository>();
        var mockLogger = new Mock<ILogger<TransferCompletedEventHandler>>();
        var handler = new TransferCompletedEventHandler(
            mockNotification.Object, mockEmail.Object, mockWallet.Object, mockLogger.Object);

        var fromWallet = Guid.NewGuid();
        var toWallet = Guid.NewGuid();
        var transactionId = Guid.NewGuid();

        mockWallet.Setup(r => r.GetOwnerInfoAsync(fromWallet, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WalletOwnerInfo("sender@example.com", "Sender"));
        mockWallet.Setup(r => r.GetOwnerInfoAsync(toWallet, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new WalletOwnerInfo("receiver@example.com", "Receiver"));

        var domainEvent = new TransferCompletedEvent(transactionId, fromWallet, toWallet, 500);
        var notification = new DomainEventNotification<TransferCompletedEvent>(domainEvent);

        // Act
        await handler.Handle(notification, CancellationToken.None);

        // Assert
        mockEmail.Verify(e => e.SendDebitAlertAsync(
            "sender@example.com", "Sender", 500, transactionId.ToString(), It.IsAny<CancellationToken>()), Times.Once);
        mockEmail.Verify(e => e.SendCreditAlertAsync(
            "receiver@example.com", "Receiver", 500, transactionId.ToString(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
