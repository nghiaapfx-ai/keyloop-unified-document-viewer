using Keyloop.UnifiedDocs.Application.Contracts;
using Keyloop.UnifiedDocs.Domain.Entities;
using Keyloop.UnifiedDocs.Domain.Enums;
using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Application.UseCases.GetUnifiedDocuments;

public static class DocumentNormalizer
{
    public static IReadOnlyList<UnifiedDocument> Normalize(
        IEnumerable<RawExternalDocument> documents,
        DocumentSource source,
        Vin vin)
    {
        return documents
            .Select(document => new UnifiedDocument(
                document.ExternalId,
                vin,
                source,
                document.DocType,
                document.Title,
                (document.CreatedAt ?? DateTimeOffset.UnixEpoch).ToUniversalTime()))
            .OrderByDescending(document => document.CreatedAtUtc)
            .ToArray();
    }
}
