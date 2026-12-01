using Keyloop.UnifiedDocs.Domain.Enums;
using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Domain.Entities;

public sealed record UnifiedDocument
{
    public UnifiedDocument(
        string externalId,
        Vin vin,
        DocumentSource source,
        string docType,
        string title,
        DateTimeOffset createdAtUtc)
    {
        ExternalId = externalId;
        Vin = vin;
        Source = source;
        DocType = docType;
        Title = title;
        CreatedAtUtc = createdAtUtc.ToUniversalTime();
    }

    public string Id => $"{Source.ToString().ToUpperInvariant()}:{ExternalId}";

    public string ExternalId { get; }

    public Vin Vin { get; }

    public DocumentSource Source { get; }

    public string DocType { get; }

    public string Title { get; }

    public DateTimeOffset CreatedAtUtc { get; }
}
