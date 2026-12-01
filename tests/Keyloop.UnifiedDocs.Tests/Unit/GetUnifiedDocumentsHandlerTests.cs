using Keyloop.UnifiedDocs.Application.Abstractions;
using Keyloop.UnifiedDocs.Application.Contracts;
using Keyloop.UnifiedDocs.Application.Options;
using Keyloop.UnifiedDocs.Application.UseCases.GetUnifiedDocuments;
using Keyloop.UnifiedDocs.Domain.Entities;
using Keyloop.UnifiedDocs.Domain.Enums;
using Keyloop.UnifiedDocs.Domain.Events;
using Keyloop.UnifiedDocs.Domain.ValueObjects;
using Keyloop.UnifiedDocs.Infrastructure.Caching;
using Microsoft.Extensions.Caching.Memory;
using NSubstitute;

namespace Keyloop.UnifiedDocs.Tests.Unit;

public sealed class GetUnifiedDocumentsHandlerTests
{
    private static readonly Vin TestVin = new("ABC123");

    [Fact]
    public async Task HandleAsync_returns_documents_when_both_sources_succeed()
    {
        var handler = CreateHandler(
            CreateClient(DocumentSource.Sales, CreateDocument("SALES-1")),
            CreateClient(DocumentSource.Service, CreateDocument("SERVICE-1")));

        var outcome = await handler.HandleAsync(TestVin);

        Assert.False(outcome.BothSourcesFailed);
        Assert.NotNull(outcome.Result);
        Assert.False(outcome.Result.PartialFailure);
        Assert.Equal(2, outcome.Result.Documents.Count);
        Assert.Equal(SourceState.Ok, outcome.Result.Sources[DocumentSource.Sales].State);
        Assert.Equal(SourceState.Ok, outcome.Result.Sources[DocumentSource.Service].State);
        Assert.Equal(1, outcome.Result.Sources[DocumentSource.Sales].DocumentCount);
        Assert.Equal(1, outcome.Result.Sources[DocumentSource.Service].DocumentCount);
        Assert.Contains("SALES:SALES-1", outcome.Result.Documents.Select(document => document.Id));
        Assert.Contains("SERVICE:SERVICE-1", outcome.Result.Documents.Select(document => document.Id));
    }

    [Fact]
    public async Task HandleAsync_returns_partial_result_when_one_source_errors()
    {
        var sales = CreateClient(DocumentSource.Sales);
        sales.GetDocumentsAsync(
                Arg.Any<TenantId>(),
                Arg.Any<Vin>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<IReadOnlyList<RawExternalDocument>>(
                new HttpRequestException("Sales unavailable.")));

        var handler = CreateHandler(sales, CreateClient(DocumentSource.Service, CreateDocument("SERVICE-1")));

        var outcome = await handler.HandleAsync(TestVin);

        Assert.False(outcome.BothSourcesFailed);
        Assert.NotNull(outcome.Result);
        Assert.True(outcome.Result.PartialFailure);
        Assert.Equal(SourceState.Error, outcome.Result.Sources[DocumentSource.Sales].State);
        Assert.Equal(SourceState.Ok, outcome.Result.Sources[DocumentSource.Service].State);
        Assert.Equal(0, outcome.Result.Sources[DocumentSource.Sales].DocumentCount);
        Assert.NotNull(outcome.Result.Sources[DocumentSource.Sales].ErrorReason);
        Assert.Single(outcome.Result.Documents);
        Assert.Equal("SERVICE:SERVICE-1", outcome.Result.Documents[0].Id);
    }

    [Fact]
    public async Task HandleAsync_marks_timed_out_branch_and_returns_fast_branch_documents()
    {
        var sales = CreateClient(DocumentSource.Sales);
        sales.GetDocumentsAsync(
                Arg.Any<TenantId>(),
                Arg.Any<Vin>(),
                Arg.Any<CancellationToken>())
            .Returns(call => WaitForCancellationAsync(call.Arg<CancellationToken>()));

        var handler = CreateHandler(
            sales,
            CreateClient(DocumentSource.Service, CreateDocument("SERVICE-1")),
            perClientTimeoutMs: 50);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        var outcome = await handler.HandleAsync(TestVin);

        Assert.False(outcome.BothSourcesFailed);
        Assert.NotNull(outcome.Result);
        Assert.True(outcome.Result.PartialFailure);
        Assert.Equal(SourceState.Timeout, outcome.Result.Sources[DocumentSource.Sales].State);
        Assert.Equal(SourceState.Ok, outcome.Result.Sources[DocumentSource.Service].State);
        Assert.Single(outcome.Result.Documents);
        Assert.Equal("SERVICE:SERVICE-1", outcome.Result.Documents[0].Id);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task HandleAsync_propagates_caller_cancellation_instead_of_reporting_timeout()
    {
        var sales = CreateClient(DocumentSource.Sales);
        sales.GetDocumentsAsync(
                Arg.Any<TenantId>(),
                Arg.Any<Vin>(),
                Arg.Any<CancellationToken>())
            .Returns(call => WaitForCancellationAsync(call.Arg<CancellationToken>()));
        var handler = CreateHandler(
            sales,
            CreateClient(DocumentSource.Service, CreateDocument("SERVICE-1")),
            perClientTimeoutMs: 1000);
        using var cancellationSource = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => handler.HandleAsync(TestVin, ct: cancellationSource.Token));
    }

    [Fact]
    public async Task HandleAsync_reports_both_sources_failed_when_all_clients_error()
    {
        var sales = CreateFailingClient(DocumentSource.Sales);
        var service = CreateFailingClient(DocumentSource.Service);

        var outcome = await CreateHandler(sales, service).HandleAsync(TestVin);

        Assert.True(outcome.BothSourcesFailed);
        Assert.Null(outcome.Result);
    }

    [Fact]
    public async Task Tenant_scoped_cache_is_isolated_between_tenants()
    {
        using var memoryCache = new MemoryCache(new MemoryCacheOptions());
        var cache = new TenantScopedMemoryCache(memoryCache);
        var vin = new Vin("ABC123");
        var tenantA = new TenantId("dealer-a");
        var tenantB = new TenantId("dealer-b");
        var cachedResult = new AggregatedDocumentsResult(
            tenantA.Value,
            vin.Value,
            false,
            false,
            new Dictionary<DocumentSource, SourceOutcome>(),
            Array.Empty<UnifiedDocument>());

        await cache.SetAsync(tenantA, vin, cachedResult, TimeSpan.FromMinutes(1), CancellationToken.None);

        Assert.Same(cachedResult, await cache.GetAsync(tenantA, vin, CancellationToken.None));
        Assert.Null(await cache.GetAsync(tenantB, vin, CancellationToken.None));
    }

    private static GetUnifiedDocumentsHandler CreateHandler(
        IExternalDocumentClient sales,
        IExternalDocumentClient service,
        int perClientTimeoutMs = 1000)
    {
        var tenantContext = Substitute.For<ITenantContextAccessor>();
        tenantContext.TenantId.Returns(new TenantId("dealer-a"));
        tenantContext.CorrelationId.Returns("unit-test-correlation");

        var cache = Substitute.For<IDocumentCache>();
        cache.GetAsync(Arg.Any<TenantId>(), Arg.Any<Vin>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<AggregatedDocumentsResult?>(null));
        cache.SetAsync(
                Arg.Any<TenantId>(),
                Arg.Any<Vin>(),
                Arg.Any<AggregatedDocumentsResult>(),
                Arg.Any<TimeSpan>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var auditPublisher = Substitute.For<IAuditEventPublisher>();
        auditPublisher.PublishAsync(
                Arg.Any<DocumentLookupCompletedEvent>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        return new GetUnifiedDocumentsHandler(
            new[] { sales, service },
            cache,
            auditPublisher,
            tenantContext,
            new AggregationOptions { PerClientTimeoutMs = perClientTimeoutMs });
    }

    private static IExternalDocumentClient CreateClient(
        DocumentSource source,
        params RawExternalDocument[] documents)
    {
        var client = Substitute.For<IExternalDocumentClient>();
        client.Source.Returns(source);
        client.GetDocumentsAsync(
                Arg.Any<TenantId>(),
                Arg.Any<Vin>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<RawExternalDocument>>(documents));
        return client;
    }

    private static IExternalDocumentClient CreateFailingClient(DocumentSource source)
    {
        var client = CreateClient(source);
        client.GetDocumentsAsync(
                Arg.Any<TenantId>(),
                Arg.Any<Vin>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<IReadOnlyList<RawExternalDocument>>(
                new HttpRequestException($"{source} unavailable.")));
        return client;
    }

    private static RawExternalDocument CreateDocument(string externalId) =>
        new(externalId, "TestDocument", externalId, DateTimeOffset.UtcNow);

    private static async Task<IReadOnlyList<RawExternalDocument>> WaitForCancellationAsync(
        CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        return Array.Empty<RawExternalDocument>();
    }
}
