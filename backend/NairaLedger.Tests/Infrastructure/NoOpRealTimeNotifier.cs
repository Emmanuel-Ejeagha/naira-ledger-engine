namespace NairaLedger.Tests.Infrastructure;

internal sealed class NoOpRealTimeNotifier : IRealTimeNotifier
{
    public Task SendToUserAsync(Guid userId, string message, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
