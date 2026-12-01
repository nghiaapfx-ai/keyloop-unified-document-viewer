using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Keyloop.UnifiedDocs.Api.Observability;

public static class TelemetryExtensions
{
    public const string InstrumentationName = "Keyloop.UnifiedDocs";

    public static ActivitySource ActivitySource { get; } = new(InstrumentationName);

    public static Meter Meter { get; } = new(InstrumentationName);

    public static Histogram<double> AggregationDurationMs { get; } =
        Meter.CreateHistogram<double>("unified_docs_aggregation_duration_ms", "ms");

    public static Counter<long> DownstreamRequestsTotal { get; } =
        Meter.CreateCounter<long>("unified_docs_downstream_requests_total");

    public static Counter<long> PartialFailuresTotal { get; } =
        Meter.CreateCounter<long>("unified_docs_partial_failures_total");

    public static void RecordDownstreamRequest(string system, string outcome)
    {
        var tags = new TagList
        {
            { "system", system },
            { "outcome", outcome }
        };
        DownstreamRequestsTotal.Add(1, tags);
    }

    public static void RecordPartialFailure(string failedSystem)
    {
        var tags = new TagList { { "failed_system", failedSystem } };
        PartialFailuresTotal.Add(1, tags);
    }
}

internal sealed class DownstreamTelemetryHandler(string system) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using var activity = TelemetryExtensions.ActivitySource.StartActivity(
            $"HTTP {system}",
            ActivityKind.Client);
        activity?.SetTag("system", system);

        var outcome = "error";
        try
        {
            var response = await base.SendAsync(request, cancellationToken);
            outcome = response.IsSuccessStatusCode ? "success" : "error";
            activity?.SetTag("http.response.status_code", (int)response.StatusCode);
            return response;
        }
        catch (OperationCanceledException)
        {
            outcome = "cancelled";
            throw;
        }
        finally
        {
            activity?.SetTag("outcome", outcome);
            TelemetryExtensions.RecordDownstreamRequest(system, outcome);
        }
    }
}
