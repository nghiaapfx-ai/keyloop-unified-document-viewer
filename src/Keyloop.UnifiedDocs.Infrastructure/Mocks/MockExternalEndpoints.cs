using Keyloop.UnifiedDocs.Application.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Keyloop.UnifiedDocs.Infrastructure.Mocks;

public static class MockExternalEndpoints
{
    public static IEndpointRouteBuilder MapMockExternalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/mock/sales/documents", GetSalesDocumentsAsync)
            .WithName("GetMockSalesDocuments")
            .WithSummary("Get mock Sales documents")
            .WithDescription("Returns sample Sales documents for a VIN, or simulates delay and source failure.")
            .Produces<RawExternalDocument[]>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
        endpoints.MapGet("/mock/service/documents", GetServiceDocumentsAsync)
            .WithName("GetMockServiceDocuments")
            .WithSummary("Get mock Service documents")
            .WithDescription("Returns sample Service documents for a VIN, or simulates delay and source failure.")
            .Produces<RawExternalDocument[]>(StatusCodes.Status200OK)
            .Produces(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
        return endpoints;
    }

    private static async Task<IResult> GetSalesDocumentsAsync(
        HttpContext context,
        string vin,
        int delayMs = 0,
        bool fail = false)
    {
        if (delayMs < 0)
        {
            return Results.BadRequest(new { Error = "delayMs must be zero or greater." });
        }

        if (delayMs > 0)
        {
            await Task.Delay(delayMs, context.RequestAborted);
        }

        if (fail)
        {
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
        }

        return Results.Ok(new[]
        {
            new RawExternalDocument(
                "DOC-SALES-101",
                "SalesContract",
                $"Sales contract for {vin}",
                DateTimeOffset.UtcNow.AddDays(-2)),
            new RawExternalDocument(
                "DOC-SALES-102",
                "PurchaseInvoice",
                $"Purchase invoice for {vin}",
                DateTimeOffset.UtcNow.AddDays(-1))
        });
    }

    private static async Task<IResult> GetServiceDocumentsAsync(
        HttpContext context,
        string vin,
        int delayMs = 0,
        bool fail = false)
    {
        if (delayMs < 0)
        {
            return Results.BadRequest(new { Error = "delayMs must be zero or greater." });
        }

        if (delayMs > 0)
        {
            await Task.Delay(delayMs, context.RequestAborted);
        }

        if (fail)
        {
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
        }

        return Results.Ok(new[]
        {
            new RawExternalDocument(
                "DOC-SERVICE-201",
                "RepairOrder",
                $"Repair order for {vin}",
                DateTimeOffset.UtcNow.AddDays(-4)),
            new RawExternalDocument(
                "DOC-SERVICE-202",
                "WarrantyInspection",
                $"Warranty inspection for {vin}",
                DateTimeOffset.UtcNow.AddDays(-3))
        });
    }
}
