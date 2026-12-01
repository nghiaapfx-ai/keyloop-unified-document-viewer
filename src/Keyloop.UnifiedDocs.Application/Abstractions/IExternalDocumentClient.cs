using Keyloop.UnifiedDocs.Application.Contracts;
using Keyloop.UnifiedDocs.Domain.Enums;
using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Application.Abstractions;

public interface IExternalDocumentClient
{
    DocumentSource Source { get; }

    Task<IReadOnlyList<RawExternalDocument>> GetDocumentsAsync(
        TenantId tenantId,
        Vin vin,
        CancellationToken cancellationToken);
}
