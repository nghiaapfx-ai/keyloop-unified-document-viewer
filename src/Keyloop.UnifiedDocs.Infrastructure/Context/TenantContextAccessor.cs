using Keyloop.UnifiedDocs.Application.Abstractions;
using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Infrastructure.Context;

public sealed class TenantContextAccessor : ITenantContextAccessor
{
    public const string DefaultTenantId = "dealer-default";

    private readonly AsyncLocal<Context?> _current = new();

    public string CurrentTenantId
    {
        get => _current.Value?.TenantId ?? DefaultTenantId;
        set
        {
            var context = _current.Value ?? new Context(DefaultTenantId, null);
            _current.Value = context with
            {
                TenantId = string.IsNullOrWhiteSpace(value) ? DefaultTenantId : value.Trim()
            };
        }
    }

    public string CorrelationId
    {
        get
        {
            var context = _current.Value ?? new Context(DefaultTenantId, null);
            if (!string.IsNullOrWhiteSpace(context.CorrelationId))
            {
                return context.CorrelationId;
            }

            var correlationId = Guid.NewGuid().ToString("N");
            _current.Value = context with { CorrelationId = correlationId };
            return correlationId;
        }
        set
        {
            var context = _current.Value ?? new Context(DefaultTenantId, null);
            _current.Value = context with
            {
                CorrelationId = string.IsNullOrWhiteSpace(value) ? null : value.Trim()
            };
        }
    }

    public TenantId TenantId => new(CurrentTenantId);

    public void SetContext(TenantId tenantId, string correlationId)
    {
        _current.Value = new Context(tenantId.Value, correlationId);
    }

    public void Clear() => _current.Value = null;

    private sealed record Context(string TenantId, string? CorrelationId);
}
