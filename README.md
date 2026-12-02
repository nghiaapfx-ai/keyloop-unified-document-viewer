# Keyloop Unified Document Viewer

## Scenario D

The Unified Document Viewer is a .NET 10 API that combines vehicle documents from Sales and Service into one tenant-scoped response. It normalizes VINs, timestamps, and source-qualified document IDs; requests both sources concurrently; and returns available documents when one source fails.

See the [system design](docs/SYSTEM_DESIGN.md) and the repository's [Copilot instructions](.github/copilot-instructions.md) for architecture, behavior, and code-generation rules.

## Clean Architecture

The solution is divided into four projects with dependencies flowing inward:

- **Domain** — dependency-free business concepts, value objects, and rules.
- **Application** — use cases, contracts, options, and interfaces; references Domain only.
- **Infrastructure** — implementations for external clients, tenant-scoped memory cache, audit publishing, and development mock sources.
- **Api** — Minimal API endpoints, request-context middleware, dependency injection, health checks, telemetry, and `ProblemDetails`.

Automated tests are in `tests/Keyloop.UnifiedDocs.Tests`.

### Request Data Flow

1. **Context & Validation (`Api`):** `RequestContextMiddleware` extracts/propagates `X-Tenant-Id` and `X-Correlation-Id` into structured logs and response headers; the endpoint validates the 17-character VIN (`400 ProblemDetails` on invalid input).
2. **Tenant-Scoped Cache (`Application`):** Looks up `docs:{tenantId}:{vin}` in `IMemoryCache` to serve repeat requests (`fromCache: true`) while strictly isolating tenant data.
3. **Concurrent Fan-Out & Timeout Isolation (`Application` + `Infrastructure`):** Calls `Sales` and `Service` clients in parallel (`Task.WhenAll`) using linked `CancellationTokenSource` timeouts per branch.
4. **Normalization & Graceful Degradation:** Normalizes IDs (`SALES:...`, `SERVICE:...`) and UTC timestamps, sorts newest first, caches the result, and returns `200 OK` (with `partialFailure: true` if one branch failed/timed out) or `503 Service Unavailable` (`ProblemDetails`) if all sources fail.

For the full end-to-end flow diagram and step-by-step breakdown, see [`docs/SYSTEM_DESIGN.md`](docs/SYSTEM_DESIGN.md#request-data-flow).

## Prerequisites and commands

Install the .NET 10 SDK. From the repository root:

```bash
dotnet restore
dotnet build
dotnet run --project src/Keyloop.UnifiedDocs.Api
dotnet test
```

The development launch profile serves HTTP at `http://localhost:5245`. The API uses `dealer-default` when `X-Tenant-Id` is absent in Development. Mock endpoints are available in Development only.

## Running & Testing via Swagger UI

1. Start the API from the repository root:

   ```bash
   dotnet run --project src/Keyloop.UnifiedDocs.Api
   ```

2. Open `http://localhost:<port>/swagger` in a browser. The Development launch profile uses port `5245` (`http://localhost:5245/swagger`); if you configured port `5080`, use `http://localhost:5080/swagger`. Swagger UI is enabled in Development or when `EnableSwagger` is set to `true`.
3. Expand **GET /api/v1/vehicles/{vin}/documents**, select **Try it out**, and run these scenarios:

   - **Normal lookup:** Enter `WVWZZZ1JZ3W386752`. Optionally set `X-Tenant-Id` and `X-Correlation-Id`; in Development the tenant defaults to `dealer-default`, and a correlation ID is generated when omitted. Execute the request. Expect `200 OK`, both source states `Ok`, and merged documents with `SALES:` and `SERVICE:` IDs sorted by `CreatedAtUtc` descending.
   - **Cache and tenant isolation:** Execute the same VIN with `X-Tenant-Id: dealer-a`. Execute it again without bypassing the cache; expect `"fromCache": true`. Change the header to `dealer-b` and execute again; expect `"fromCache": false` because that tenant has a separate cache entry.
   - **Invalid VIN:** Enter `12` and execute; expect `400 Bad Request` with `ProblemDetails`.

4. To exercise the source mocks, expand **GET /mock/sales/documents** or **GET /mock/service/documents** and choose **Try it out**. Enter the VIN, then set `fail=true` to receive a mock `500`, or set `delayMs` to delay the response. A partial source scenario is one mock failing while the other succeeds; total source failure is both mocks failing.

   The mock query parameters apply to direct mock requests; the viewer's outbound clients send only `vin`. To verify the viewer's aggregated `200 OK` partial response and `503 ProblemDetails` total-failure response, run the integration tests, which inject `fail=true` into downstream mock requests:

   ```bash
   dotnet test tests/Keyloop.UnifiedDocs.Tests/Keyloop.UnifiedDocs.Tests.csproj \
     --filter "FullyQualifiedName~Endpoint_returns_partial_success_when_a_mock_source_fails"

   dotnet test tests/Keyloop.UnifiedDocs.Tests/Keyloop.UnifiedDocs.Tests.csproj \
     --filter "FullyQualifiedName~Endpoint_returns_problem_details_when_both_mock_sources_fail"
   ```

## HTTP examples

The examples below use a valid 17-character VIN and assume the API is running at `http://localhost:5245`.

### Normal lookup

```bash
curl -i \
  -H 'X-Tenant-Id: dealer-default' \
  -H 'X-Correlation-Id: read-001' \
  'http://localhost:5245/api/v1/vehicles/1HGCM82633A004352/documents'
```

### Bypass the cache

```bash
curl -i \
  -H 'X-Tenant-Id: dealer-default' \
  'http://localhost:5245/api/v1/vehicles/1HGCM82633A004352/documents?bypassCache=true'
```

### Tenant isolation

The cache key includes both tenant ID and normalized VIN. These requests use separate cache entries:

```bash
curl -i -H 'X-Tenant-Id: dealer-a' \
  'http://localhost:5245/api/v1/vehicles/1HGCM82633A004352/documents'

curl -i -H 'X-Tenant-Id: dealer-b' \
  'http://localhost:5245/api/v1/vehicles/1HGCM82633A004352/documents'
```

### Mock source delay and failure controls

The mock source endpoints accept `delayMs` and `fail`. These commands exercise each mock directly; `fail=true` returns HTTP 500, while a positive `delayMs` delays the response and observes request cancellation.

```bash
# Delayed but successful Sales response
curl -i \
  'http://localhost:5245/mock/sales/documents?vin=1HGCM82633A004352&delayMs=500'

# One source fails while the other succeeds (partial-source scenario)
curl -i \
  'http://localhost:5245/mock/sales/documents?vin=1HGCM82633A004352&fail=true'
curl -i \
  'http://localhost:5245/mock/service/documents?vin=1HGCM82633A004352'

# Both sources fail (total-source-failure scenario)
curl -i \
  'http://localhost:5245/mock/sales/documents?vin=1HGCM82633A004352&fail=true'
curl -i \
  'http://localhost:5245/mock/service/documents?vin=1HGCM82633A004352&fail=true'
```

The viewer's outbound clients call the mock paths with `vin`; they do not forward `delayMs` or `fail` from the viewer request. Aggregated partial- and total-failure behavior is exercised in the integration tests, which inject these query parameters into the downstream mock requests.

## AI Collaboration Narrative

GitHub Copilot was guided by the repository-level [Copilot instructions](.github/copilot-instructions.md) and the [system design](docs/SYSTEM_DESIGN.md). Work was requested in staged prompts—Domain, Application, Infrastructure, API, tests, and then a focused audit—so each layer could be checked against the architecture and response contract before proceeding.

During verification, the audit caught and fixed two middleware edge cases: production health requests without a tenant were incorrectly given the development default, and `Response.Clear()` removed `X-Tenant-Id` from unhandled-exception responses. It also identified a missing regression test for caller cancellation and weak assertions around source outcomes and returned composite IDs; those tests were added or strengthened.

Quality was checked with a successful `dotnet build`, a full `dotnet test` run (**25 passed, 0 failed**), and local HTTP smoke checks for health, invalid VIN handling, and a successful combined lookup. The integration tests use `WebApplicationFactory<Program>` and its in-memory test server to exercise mock-source success, partial failure, and total failure.
