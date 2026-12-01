using System.Net;
using System.Text.Json;
using Keyloop.UnifiedDocs.Infrastructure.Clients;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Keyloop.UnifiedDocs.Tests.Integration;

public sealed class DocumentsEndpointTests
{
    private const string Vin = "1HGCM82633A004352";

    [Fact]
    public async Task Endpoint_returns_correlation_and_tenant_headers()
    {
        using var factory = new DocumentsApiFactory();
        using var client = factory.CreateClient();
        using var request = CreateRequest();

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("integration-correlation", response.Headers.GetValues("X-Correlation-Id").Single());
        Assert.Equal("dealer-integration", response.Headers.GetValues("X-Tenant-Id").Single());
    }

    [Fact]
    public async Task Endpoint_returns_problem_details_for_invalid_vin()
    {
        using var factory = new DocumentsApiFactory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/vehicles/bad/documents");
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(400, body.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Endpoint_returns_partial_success_when_a_mock_source_fails()
    {
        using var factory = new DocumentsApiFactory(failSales: true);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(CreateRequest());
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(body.RootElement.GetProperty("partialFailure").GetBoolean());
        Assert.Equal("Error", body.RootElement.GetProperty("sources").GetProperty("Sales").GetProperty("state").GetString());
        Assert.Equal("Ok", body.RootElement.GetProperty("sources").GetProperty("Service").GetProperty("state").GetString());
        var documents = body.RootElement.GetProperty("documents").EnumerateArray().ToArray();
        Assert.Equal(2, documents.Length);
        Assert.All(documents, document =>
            Assert.StartsWith("SERVICE:", document.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task Endpoint_returns_problem_details_when_both_mock_sources_fail()
    {
        using var factory = new DocumentsApiFactory(failSales: true, failService: true);
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(CreateRequest());
        using var body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(503, body.RootElement.GetProperty("status").GetInt32());
    }

    private static HttpRequestMessage CreateRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/vehicles/{Vin}/documents");
        request.Headers.Add("X-Tenant-Id", "dealer-integration");
        request.Headers.Add("X-Correlation-Id", "integration-correlation");
        return request;
    }

    private sealed class DocumentsApiFactory(bool failSales = false, bool failService = false)
        : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureTestServices(services =>
            {
                services
                    .AddHttpClient<SalesSystemClient>(client => client.BaseAddress = Server.BaseAddress)
                    .ConfigurePrimaryHttpMessageHandler(() => Server.CreateHandler())
                    .AddHttpMessageHandler(() => new MockQueryHandler(failSales));
                services
                    .AddHttpClient<ServiceSystemClient>(client => client.BaseAddress = Server.BaseAddress)
                    .ConfigurePrimaryHttpMessageHandler(() => Server.CreateHandler())
                    .AddHttpMessageHandler(() => new MockQueryHandler(failService));
            });
        }
    }

    private sealed class MockQueryHandler(bool fail) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (fail && request.RequestUri is not null)
            {
                var builder = new UriBuilder(request.RequestUri);
                var query = builder.Query.TrimStart('?');
                builder.Query = string.IsNullOrEmpty(query) ? "fail=true" : $"{query}&fail=true";
                request.RequestUri = builder.Uri;
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
