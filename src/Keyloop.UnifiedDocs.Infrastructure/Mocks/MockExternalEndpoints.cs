using Keyloop.UnifiedDocs.Application.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Keyloop.UnifiedDocs.Infrastructure.Mocks;

public static class MockExternalEndpoints
{
    public static IEndpointRouteBuilder MapMockExternalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/mock/sales/documents", GetSalesDocumentsAsync);
        endpoints.MapGet("/mock/service/documents", GetServiceDocumentsAsync);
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
