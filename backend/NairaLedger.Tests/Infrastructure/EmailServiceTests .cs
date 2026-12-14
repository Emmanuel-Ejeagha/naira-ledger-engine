using System.Net.Mail;

namespace NairaLedger.Tests.Infrastructure;

public class EmailServiceTests : IntegrationTestBase
{
    [Fact]
    public async Task SendCreditAlert_WhenSmtpUnavailable_ShouldThrowForOutboxRetry()
    {
        var emailService = ServiceProvider.GetRequiredService<IEmailService>();

        // Email failures must propagate so the outbox publisher can retry and
        // eventually dead-letter instead of reporting a false successful delivery.
        Func<Task> act = () => emailService.SendCreditAlertAsync(
            "test@example.com", "Test", 100, "ref", CancellationToken.None);

        await act.Should().ThrowAsync<SmtpException>();
    }
}
