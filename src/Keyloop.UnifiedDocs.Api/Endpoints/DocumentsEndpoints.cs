using System.Diagnostics;
using Keyloop.UnifiedDocs.Api.Observability;
using Keyloop.UnifiedDocs.Application.Contracts;
using Keyloop.UnifiedDocs.Application.UseCases.GetUnifiedDocuments;
using Keyloop.UnifiedDocs.Domain.Enums;
using Keyloop.UnifiedDocs.Domain.ValueObjects;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Keyloop.UnifiedDocs.Api.Endpoints;

public static class DocumentsEndpoints
{
    public static IEndpointRouteBuilder MapDocumentsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
                "/api/v1/vehicles/{vin}/documents",
                GetUnifiedDocumentsAsync)
            .WithName("GetUnifiedDocuments")
            .WithSummary("Get unified vehicle documents")
            .WithDescription("Combines available Sales and Service documents for a vehicle.")
            .Produces<AggregatedDocumentsResult>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return endpoints;
    }

    private static async Task<Results<Ok<AggregatedDocumentsResult>, ProblemHttpResult>> GetUnifiedDocumentsAsync(
        string vin,
        GetUnifiedDocumentsHandler handler,
        CancellationToken cancellationToken,
        bool bypassCache = false)
    {
        Vin validatedVin;
        try
        {
            validatedVin = new Vin(vin);
        }
        catch (ArgumentException)
        {
            return TypedResults.Problem(
                title: "Invalid VIN.",
                detail: "VIN must be an alphanumeric string of 5 to 17 characters.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        using var activity = TelemetryExtensions.ActivitySource.StartActivity(
            "Get unified documents",
            ActivityKind.Internal);
        activity?.SetTag("vehicle.vin", validatedVin.Value);

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var outcome = await handler.HandleAsync(validatedVin, bypassCache, cancellationToken);
            if (outcome.BothSourcesFailed || outcome.Result is null)
            {
                activity?.SetStatus(ActivityStatusCode.Error, "All document sources failed.");
                return TypedResults.Problem(
                    title: "Document sources are unavailable.",
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            if (outcome.Result.PartialFailure)
            {
                foreach (var source in outcome.Result.Sources
                             .Where(source => source.Value.State != SourceState.Ok))
                {
                    TelemetryExtensions.RecordPartialFailure(source.Key.ToString().ToLowerInvariant());
                }

                activity?.SetTag("partial_failure", true);
            }

            return TypedResults.Ok(outcome.Result);
        }
        finally
        {
            TelemetryExtensions.AggregationDurationMs.Record(stopwatch.Elapsed.TotalMilliseconds);
        }
    }
}
