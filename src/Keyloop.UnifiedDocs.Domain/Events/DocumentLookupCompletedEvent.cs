using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Domain.Events;

public sealed record DocumentLookupCompletedEvent
{
    public DocumentLookupCompletedEvent(
        TenantId tenantId,
        Vin vin,
        string correlationId,
        bool partialFailure,
        int documentCount,
        DateTimeOffset occurredAtUtc)
    {
        TenantId = tenantId;
        Vin = vin;
        CorrelationId = correlationId;
        PartialFailure = partialFailure;
        DocumentCount = documentCount;
        OccurredAtUtc = occurredAtUtc.ToUniversalTime();
    }

    public TenantId TenantId { get; }

    public Vin Vin { get; }

    public string CorrelationId { get; }

    public bool PartialFailure { get; }

    public int DocumentCount { get; }

    public DateTimeOffset OccurredAtUtc { get; }
}
