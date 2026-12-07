namespace Validation.Persistence;

// Persistence-only tables used by the reliability spike's idempotent consumer.
internal sealed class ProcessedOutboxEvent
{
    private ProcessedOutboxEvent() { }
    public ProcessedOutboxEvent(Guid eventId, DateTimeOffset processedAt) { EventId = eventId; ProcessedAt = processedAt; }
    public Guid EventId { get; private set; }
    public DateTimeOffset ProcessedAt { get; private set; }
}

internal sealed class ConsumerEffect
{
    private ConsumerEffect() { }
    public ConsumerEffect(Guid eventId, DateTimeOffset createdAt) { EventId = eventId; CreatedAt = createdAt; }
    public Guid EventId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
}
