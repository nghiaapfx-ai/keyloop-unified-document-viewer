using System.Text.Json;
using Keyloop.UnifiedDocs.Api.Middleware;
using Keyloop.UnifiedDocs.Application.Abstractions;
using Keyloop.UnifiedDocs.Application.Options;
using Keyloop.UnifiedDocs.Domain.ValueObjects;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Keyloop.UnifiedDocs.Tests.Unit;

public sealed class RequestContextMiddlewareTests
{
    [Fact]
    public async Task Unhandled_exception_problem_preserves_context_headers_and_clears_accessor()
    {
        var accessor = Substitute.For<ITenantContextAccessor>();
        var environment = CreateEnvironment(Environments.Development);
        var middleware = new RequestContextMiddleware(
            _ => Task.FromException(new InvalidOperationException("Internal failure.")),
            new AggregationOptions(),
            accessor,
            environment,
            NullLogger<RequestContextMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Path = "/api/v1/vehicles/ABC123/documents";
        context.Request.Headers["X-Tenant-Id"] = "dealer-a";
        context.Request.Headers["X-Correlation-Id"] = "correlation-123";
        context.Response.Body = new MemoryStream();

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Equal("dealer-a", context.Response.Headers["X-Tenant-Id"]);
        Assert.Equal("correlation-123", context.Response.Headers["X-Correlation-Id"]);
        context.Response.Body.Position = 0;
        using var problem = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal(500, problem.RootElement.GetProperty("status").GetInt32());
        accessor.Received(1).SetContext(new TenantId("dealer-a"), "correlation-123");
        accessor.Received(1).Clear();
    }

    [Fact]
    public async Task Production_health_request_does_not_apply_default_tenant()
    {
        var accessor = Substitute.For<ITenantContextAccessor>();
        var nextWasCalled = false;
        var middleware = new RequestContextMiddleware(
            _ =>
            {
                nextWasCalled = true;
                return Task.CompletedTask;
            },
            new AggregationOptions(),
            accessor,
            CreateEnvironment(Environments.Production),
            NullLogger<RequestContextMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Path = "/health/live";

        await middleware.InvokeAsync(context);

        Assert.True(nextWasCalled);
        Assert.False(context.Response.Headers.ContainsKey("X-Tenant-Id"));
        Assert.False(string.IsNullOrWhiteSpace(context.Response.Headers["X-Correlation-Id"]));
        accessor.DidNotReceive().SetContext(Arg.Any<TenantId>(), Arg.Any<string>());
    }

    private static IHostEnvironment CreateEnvironment(string environmentName)
    {
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);
        return environment;
    }
}
