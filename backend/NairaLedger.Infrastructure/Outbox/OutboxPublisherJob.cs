namespace NairaLedger.Infrastructure.Outbox;

/// <summary>
/// Hangfire job that publishes pending outbox messages. Each message is saved
/// independently so one bad event cannot roll back or block the rest of the batch.
/// </summary>
public class OutboxPublisherJob
{
    private const int MaxAttempts = 5;

    private readonly NairaLedgerDbContext _context;
    private readonly IMediator _mediator;
    private readonly ILogger<OutboxPublisherJob> _logger;

    public OutboxPublisherJob(
        NairaLedgerDbContext context,
        IMediator mediator,
        ILogger<OutboxPublisherJob> logger)
    {
        _context = context;
        _mediator = mediator;
        _logger = logger;
    }

    public async Task ExecuteAsync()
    {
        var messages = await _context.OutboxMessages
            .Where(m => m.ProcessedAt == null && m.Attempts < MaxAttempts)
            .OrderBy(m => m.CreatedAt)
            .Take(20)
            .ToListAsync();

        foreach (var message in messages)
        {
            try
            {
                var domainEvent = DeserializeEvent(message.EventType, message.EventData)
                    ?? throw new InvalidOperationException(
                        $"Outbox message {message.Id} references unknown event type '{message.EventType}'.");

                var notificationType = typeof(DomainEventNotification<>)
                    .MakeGenericType(domainEvent.GetType());
                var notification = Activator.CreateInstance(notificationType, domainEvent)
                    ?? throw new InvalidOperationException(
                        $"Could not create a notification for event type '{domainEvent.GetType().FullName}'.");

                await _mediator.Publish(notification);

                message.ProcessedAt = DateTime.UtcNow;
                message.Error = null;
            }
            catch (Exception ex)
            {
                message.Attempts++;
                message.Error = ex.Message;

                if (message.Attempts >= MaxAttempts)
                {
                    // Dead-letter: stop retrying a permanently failing event.
                    message.ProcessedAt = DateTime.UtcNow;
                }

                _logger.LogError(
                    ex,
                    "Failed to publish outbox message {MessageId} (attempt {Attempt}/{MaxAttempts}).",
                    message.Id, message.Attempts, MaxAttempts);
            }

            await _context.SaveChangesAsync();
        }
    }

    private static IDomainEvent? DeserializeEvent(string eventType, string json)
    {
        // New rows store the full name; older rows may contain an assembly-qualified
        // name. Support both so a deploy does not strand pending messages.
        var type = typeof(IDomainEvent).Assembly.GetType(eventType)
            ?? Type.GetType(eventType);

        return type is null
            ? null
            : JsonSerializer.Deserialize(json, type) as IDomainEvent;
    }
}
