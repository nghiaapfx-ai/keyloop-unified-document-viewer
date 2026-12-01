using Keyloop.UnifiedDocs.Application.Abstractions;
using Keyloop.UnifiedDocs.Application.Options;
using Keyloop.UnifiedDocs.Domain.ValueObjects;
using Microsoft.AspNetCore.Mvc;

namespace Keyloop.UnifiedDocs.Api.Middleware;

public sealed class RequestContextMiddleware
{
    private const string CorrelationHeader = "X-Correlation-Id";
    private const string TenantHeader = "X-Tenant-Id";

    private readonly RequestDelegate _next;
    private readonly AggregationOptions _options;
    private readonly ITenantContextAccessor _tenantContextAccessor;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<RequestContextMiddleware> _logger;

    public RequestContextMiddleware(
        RequestDelegate next,
        AggregationOptions options,
        ITenantContextAccessor tenantContextAccessor,
        IHostEnvironment environment,
        ILogger<RequestContextMiddleware> logger)
    {
        _next = next;
        _options = options;
        _tenantContextAccessor = tenantContextAccessor;
        _environment = environment;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[CorrelationHeader].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            correlationId = Guid.NewGuid().ToString("N");
        }

        var tenantIdValue = context.Request.Headers[TenantHeader].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(tenantIdValue))
        {
            if (!_environment.IsDevelopment())
            {
                if (context.Request.Path.StartsWithSegments("/health") ||
                    context.Request.Path.StartsWithSegments("/swagger"))
                {
                    await InvokeNextAsync(context, correlationId, null);
                }
                else
                {
                    await WriteProblemDetailsAsync(
                        context,
                        StatusCodes.Status400BadRequest,
                        "Tenant context is required.",
                        correlationId,
                        null);
                }

                return;
            }

            tenantIdValue = _options.DefaultTenantId;
        }

        TenantId tenantId;
        try
        {
            tenantId = new TenantId(tenantIdValue);
        }
        catch (ArgumentException)
        {
            await WriteProblemDetailsAsync(
                context,
                StatusCodes.Status400BadRequest,
                "Tenant context is invalid.",
                correlationId,
                null);
            return;
        }

        await InvokeNextAsync(context, correlationId, tenantId);
    }

    private async Task InvokeNextAsync(HttpContext context, string correlationId, TenantId? tenantId)
    {
        if (tenantId is null)
        {
            _tenantContextAccessor.Clear();
            context.Response.Headers.Remove(TenantHeader);
        }
        else
        {
            _tenantContextAccessor.SetContext(tenantId, correlationId);
            context.Response.Headers[TenantHeader] = tenantId.Value;
        }

        context.Response.Headers[CorrelationHeader] = correlationId;

        using var scope = _logger.BeginScope(new Dictionary<string, object?>
        {
            ["CorrelationId"] = correlationId,
            ["TenantId"] = tenantId?.Value
        });

        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Unhandled request exception.");
            if (context.Response.HasStarted)
            {
                throw;
            }

            await WriteProblemDetailsAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "An unexpected error occurred.",
                correlationId,
                tenantId?.Value);
        }
        finally
        {
            _tenantContextAccessor.Clear();
        }
    }

    private static async Task WriteProblemDetailsAsync(
        HttpContext context,
        int statusCode,
        string title,
        string correlationId,
        string? tenantId)
    {
        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        context.Response.Headers[CorrelationHeader] = correlationId;
        if (tenantId is not null)
        {
            context.Response.Headers[TenantHeader] = tenantId;
        }

        context.Response.ContentType = "application/problem+json";
        await context.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Status = statusCode,
                Title = title,
                Instance = context.Request.Path
            },
            cancellationToken: context.RequestAborted);
    }
}
