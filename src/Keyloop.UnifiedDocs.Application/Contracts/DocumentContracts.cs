using Keyloop.UnifiedDocs.Domain.Entities;
using Keyloop.UnifiedDocs.Domain.Enums;

namespace Keyloop.UnifiedDocs.Application.Contracts;

public sealed record RawExternalDocument(
    string ExternalId,
    string DocType,
    string Title,
    DateTimeOffset? CreatedAt);

public sealed record SourceOutcome(
    SourceState State,
    int DocumentCount,
    string? ErrorReason);

public sealed record AggregatedDocumentsResult(
    string TenantId,
    string Vin,
    bool PartialFailure,
    bool FromCache,
    IReadOnlyDictionary<DocumentSource, SourceOutcome> Sources,
    IReadOnlyList<UnifiedDocument> Documents);

public sealed record AggregationOutcome(
    bool BothSourcesFailed,
    AggregatedDocumentsResult? Result);
