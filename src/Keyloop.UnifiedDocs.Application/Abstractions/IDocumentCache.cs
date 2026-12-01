using Keyloop.UnifiedDocs.Application.Contracts;
using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Application.Abstractions;

public interface IDocumentCache
{
    Task<AggregatedDocumentsResult?> GetAsync(
        TenantId tenantId,
        Vin vin,
        CancellationToken cancellationToken);

    Task SetAsync(
        TenantId tenantId,
        Vin vin,
        AggregatedDocumentsResult result,
        TimeSpan timeToLive,
        CancellationToken cancellationToken);
}
