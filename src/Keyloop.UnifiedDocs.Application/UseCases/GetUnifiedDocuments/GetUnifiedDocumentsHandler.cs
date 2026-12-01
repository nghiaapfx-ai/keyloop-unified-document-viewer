using System.Diagnostics;
using Keyloop.UnifiedDocs.Application.Abstractions;
using Keyloop.UnifiedDocs.Application.Contracts;
using Keyloop.UnifiedDocs.Application.Options;
using Keyloop.UnifiedDocs.Domain.Entities;
using Keyloop.UnifiedDocs.Domain.Enums;
using Keyloop.UnifiedDocs.Domain.Events;
using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Application.UseCases.GetUnifiedDocuments;

public sealed class GetUnifiedDocumentsHandler
{
    private readonly IReadOnlyList<IExternalDocumentClient> _clients;
    private readonly IDocumentCache _documentCache;
    private readonly IAuditEventPublisher _auditEventPublisher;
    private readonly ITenantContextAccessor _tenantContextAccessor;
    private readonly AggregationOptions _options;

    public GetUnifiedDocumentsHandler(
        IEnumerable<IExternalDocumentClient> clients,
        IDocumentCache documentCache,
        IAuditEventPublisher auditEventPublisher,
        ITenantContextAccessor tenantContextAccessor,
        AggregationOptions options)
    {
        _clients = clients.ToArray();
        _documentCache = documentCache;
        _auditEventPublisher = auditEventPublisher;
        _tenantContextAccessor = tenantContextAccessor;
        _options = options;
    }

    public async Task<AggregationOutcome> HandleAsync(
        Vin vin,
        bool bypassCache = false,
        CancellationToken ct = default)
    {
        var tenantId = _tenantContextAccessor.TenantId;

        if (!bypassCache)
        {
            var cachedResult = await _documentCache.GetAsync(tenantId, vin, ct);
            if (cachedResult is not null)
            {
                return new AggregationOutcome(false, cachedResult with { FromCache = true });
            }
        }

        var clientResults = await Task.WhenAll(
            _clients.Select(client => FetchDocumentsAsync(client, tenantId, vin, ct)));

        if (clientResults.All(result => result.Outcome.State != SourceState.Ok))
        {
            return new AggregationOutcome(true, null);
        }

        var sources = clientResults.ToDictionary(result => result.Source, result => result.Outcome);
        var documents = clientResults
            .Where(result => result.Outcome.State == SourceState.Ok)
            .SelectMany(result => DocumentNormalizer.Normalize(result.Documents, result.Source, vin))
            .OrderByDescending(document => document.CreatedAtUtc)
            .ToArray();
        var partialFailure = clientResults.Any(result => result.Outcome.State != SourceState.Ok);
        var aggregatedResult = new AggregatedDocumentsResult(
            tenantId.Value,
            vin.Value,
            partialFailure,
            false,
            sources,
            documents);

        await _documentCache.SetAsync(
            tenantId,
            vin,
            aggregatedResult,
            TimeSpan.FromSeconds(_options.CacheTtlSeconds),
            ct);

        var auditEvent = new DocumentLookupCompletedEvent(
            tenantId,
            vin,
            _tenantContextAccessor.CorrelationId,
            partialFailure,
            documents.Length,
            DateTimeOffset.UtcNow);

        try
        {
            await _auditEventPublisher.PublishAsync(auditEvent, ct);
        }
        catch (Exception exception)
        {
            Trace.TraceError("Failed to publish document lookup audit event: {0}", exception);
        }

        return new AggregationOutcome(false, aggregatedResult);
    }

    private async Task<ClientExecutionResult> FetchDocumentsAsync(
        IExternalDocumentClient client,
        TenantId tenantId,
        Vin vin,
        CancellationToken ct)
    {
        var branchCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            branchCts.CancelAfter(_options.PerClientTimeoutMs);

            var documents = await client.GetDocumentsAsync(tenantId, vin, branchCts.Token);
            return new ClientExecutionResult(
                client.Source,
                new SourceOutcome(SourceState.Ok, documents.Count, null),
                documents);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException("The document lookup was canceled.", exception, ct);
            }

            var timedOut = branchCts.IsCancellationRequested;
            return new ClientExecutionResult(
                client.Source,
                new SourceOutcome(
                    timedOut ? SourceState.Timeout : SourceState.Error,
                    0,
                    timedOut ? "The source request timed out." : exception.Message),
                Array.Empty<RawExternalDocument>());
        }
        finally
        {
            branchCts.Dispose();
        }
    }

    private sealed record ClientExecutionResult(
        DocumentSource Source,
        SourceOutcome Outcome,
        IReadOnlyList<RawExternalDocument> Documents);
}
