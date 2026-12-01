using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Application.Abstractions;

public interface ITenantContextAccessor
{
    TenantId TenantId { get; }

    string CorrelationId { get; }

    void SetContext(TenantId tenantId, string correlationId);

    void Clear();
}
