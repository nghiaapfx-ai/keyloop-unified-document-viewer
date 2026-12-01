namespace Keyloop.UnifiedDocs.Application.Options;

public sealed class AggregationOptions
{
    public int PerClientTimeoutMs { get; set; } = 1500;

    public int CacheTtlSeconds { get; set; } = 30;

    public string DefaultTenantId { get; set; } = "dealer-default";
}
