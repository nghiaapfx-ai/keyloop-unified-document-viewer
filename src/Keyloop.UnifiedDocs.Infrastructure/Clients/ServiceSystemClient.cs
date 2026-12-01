using System.Net.Http.Json;
using Keyloop.UnifiedDocs.Application.Abstractions;
using Keyloop.UnifiedDocs.Application.Contracts;
using Keyloop.UnifiedDocs.Domain.Enums;
using Keyloop.UnifiedDocs.Domain.ValueObjects;

namespace Keyloop.UnifiedDocs.Infrastructure.Clients;

public sealed class ServiceSystemClient : IExternalDocumentClient
{
    private readonly HttpClient _httpClient;
    private readonly ITenantContextAccessor _tenantContextAccessor;

    public ServiceSystemClient(HttpClient httpClient, ITenantContextAccessor tenantContextAccessor)
    {
        _httpClient = httpClient;
        _tenantContextAccessor = tenantContextAccessor;
    }

    public DocumentSource Source => DocumentSource.Service;

    public async Task<IReadOnlyList<RawExternalDocument>> GetDocumentsAsync(
        TenantId tenantId,
        Vin vin,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/mock/service/documents?vin={Uri.EscapeDataString(vin.Value)}");
        request.Headers.Add("X-Tenant-Id", tenantId.Value);
        request.Headers.Add("X-Correlation-Id", _tenantContextAccessor.CorrelationId);

        using var response = await _httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var documents = await response.Content.ReadFromJsonAsync<RawExternalDocument[]>(
            cancellationToken: cancellationToken);

        return documents ?? throw new InvalidDataException("Service returned an empty document response.");
    }
}
