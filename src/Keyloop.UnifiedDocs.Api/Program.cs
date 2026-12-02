using System.Text.Json.Serialization;
using Keyloop.UnifiedDocs.Api.Endpoints;
using Keyloop.UnifiedDocs.Api.Middleware;
using Keyloop.UnifiedDocs.Api.OpenApi;
using Keyloop.UnifiedDocs.Api.Observability;
using Keyloop.UnifiedDocs.Application.Abstractions;
using Keyloop.UnifiedDocs.Application.Options;
using Keyloop.UnifiedDocs.Application.UseCases.GetUnifiedDocuments;
using Keyloop.UnifiedDocs.Infrastructure.Audit;
using Keyloop.UnifiedDocs.Infrastructure.Caching;
using Keyloop.UnifiedDocs.Infrastructure.Clients;
using Keyloop.UnifiedDocs.Infrastructure.Context;
using Keyloop.UnifiedDocs.Infrastructure.Mocks;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;

var builder = WebApplication.CreateBuilder(args);

var externalSystemsBaseAddress = new Uri(
    builder.Configuration["ExternalSystems:BaseAddress"] ?? "http://localhost:5245");
var httpsPort = builder.Configuration.GetValue<int?>("HttpsRedirection:HttpsPort")
    ?? builder.Configuration.GetValue<int?>("HTTPS_PORT")
    ?? builder.Configuration.GetValue<int?>("ANCM_HTTPS_PORT")
    ?? TryGetHttpsPort(builder.Configuration["Kestrel:Endpoints:Https:Url"])
    ?? TryGetHttpsPort(builder.Configuration["ASPNETCORE_URLS"])
    ?? TryGetHttpsPort(builder.WebHost.GetSetting("urls"));
var useHttpsRedirection = httpsPort is > 0 and <= 65535;

builder.Services.AddOpenApi();
if (useHttpsRedirection)
{
    builder.Services.AddHttpsRedirection(options => options.HttpsPort = httpsPort);
}
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "Keyloop Unified Document Viewer API",
        Version = "v1",
        Description = "Combines vehicle documents from Sales and Service systems."
    });
    options.OperationFilter<TenantContextHeadersOperationFilter>();
});
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddMemoryCache();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services
    .AddOptions<AggregationOptions>()
    .Bind(builder.Configuration.GetSection("Aggregation"))
    .Validate(options => options.PerClientTimeoutMs > 0, "PerClientTimeoutMs must be greater than zero.")
    .Validate(options => options.CacheTtlSeconds > 0, "CacheTtlSeconds must be greater than zero.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.DefaultTenantId), "DefaultTenantId is required.")
    .ValidateOnStart();
builder.Services.AddSingleton(serviceProvider =>
    serviceProvider.GetRequiredService<IOptions<AggregationOptions>>().Value);

builder.Services.AddSingleton<TenantContextAccessor>();
builder.Services.AddSingleton<ITenantContextAccessor>(serviceProvider =>
    serviceProvider.GetRequiredService<TenantContextAccessor>());
builder.Services.AddSingleton<IDocumentCache, TenantScopedMemoryCache>();
builder.Services.AddSingleton<IAuditEventPublisher, LoggingAuditEventPublisher>();
builder.Services.AddTransient<GetUnifiedDocumentsHandler>();

builder.Services
    .AddHttpClient<SalesSystemClient>(client => client.BaseAddress = externalSystemsBaseAddress)
    .AddHttpMessageHandler(() => new DownstreamTelemetryHandler("sales"));
builder.Services
    .AddHttpClient<ServiceSystemClient>(client => client.BaseAddress = externalSystemsBaseAddress)
    .AddHttpMessageHandler(() => new DownstreamTelemetryHandler("service"));
builder.Services.AddTransient<IExternalDocumentClient>(serviceProvider =>
    serviceProvider.GetRequiredService<SalesSystemClient>());
builder.Services.AddTransient<IExternalDocumentClient>(serviceProvider =>
    serviceProvider.GetRequiredService<ServiceSystemClient>());

var app = builder.Build();

app.UseMiddleware<RequestContextMiddleware>();
if (useHttpsRedirection)
{
    app.UseHttpsRedirection();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapMockExternalEndpoints();
}

if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("EnableSwagger"))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapHealthChecks(
    "/health/live",
    new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");
app.MapDocumentsEndpoints();

app.Run();

static int? TryGetHttpsPort(string? urls)
{
    if (string.IsNullOrWhiteSpace(urls))
    {
        return null;
    }

    foreach (var url in urls.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps)
        {
            return uri.Port;
        }
    }

    return null;
}

public partial class Program { }
