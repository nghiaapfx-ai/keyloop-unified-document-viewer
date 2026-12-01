using Keyloop.UnifiedDocs.Application.Abstractions;
using Keyloop.UnifiedDocs.Application.Contracts;
using Keyloop.UnifiedDocs.Domain.ValueObjects;
using Microsoft.Extensions.Caching.Memory;

namespace Keyloop.UnifiedDocs.Infrastructure.Caching;

public sealed class TenantScopedMemoryCache : IDocumentCache
{
    private readonly IMemoryCache _memoryCache;

    public TenantScopedMemoryCache(IMemoryCache memoryCache)
    {
        _memoryCache = memoryCache;
    }

    public Task<AggregatedDocumentsResult?> GetAsync(
        TenantId tenantId,
        Vin vin,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_memoryCache.Get<AggregatedDocumentsResult>(CreateKey(tenantId, vin)));
    }

    public Task SetAsync(
        TenantId tenantId,
        Vin vin,
        AggregatedDocumentsResult result,
        TimeSpan timeToLive,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _memoryCache.Set(
            CreateKey(tenantId, vin),
            result,
            new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = timeToLive });
        return Task.CompletedTask;
    }

    private static string CreateKey(TenantId tenantId, Vin vin) =>
        $"docs:{tenantId.Value}:{vin.Value}";
}
