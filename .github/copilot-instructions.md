# Copilot instructions

These instructions apply to all generated and modified code in **Keyloop.UnifiedDocs**, a .NET Unified Document Viewer (Scenario D). Follow the existing `net10.0`, nullable-reference-type, and implicit-using settings.

## Clean Architecture

Keep dependencies flowing inward:

- **Domain** contains business concepts and rules only. It must have zero external package references and must not reference Application, Infrastructure, or Api.
- **Application** contains use cases and abstractions. It may reference Domain only. Do not use `HttpClient`, `IMemoryCache`, ASP.NET types, or infrastructure implementations here.
- **Infrastructure** implements Application interfaces and owns external-source clients, caching, and other technology-specific implementations.
- **Api** is the composition and transport layer. Put Minimal API endpoints, middleware, dependency injection setup, health checks, observability, and HTTP `ProblemDetails` handling here.

Keep project references consistent with these boundaries. Do not move infrastructure or HTTP concerns into Domain or Application to make a use case easier to implement.

## Tenant, correlation, and resilience

- Propagate `X-Tenant-Id` and `X-Correlation-Id` through request middleware, structured logs, outbound HTTP requests, and cache operations. Preserve a supplied correlation ID or establish one at the API boundary, then use the same value throughout the request.
- Use `"dealer-default"` as the tenant default only in local/development environments; do not silently apply that fallback in other environments.
- Include tenant identity in document cache keys using the exact format `docs:{tenantId}:{vin}`.
- Query the Sales and Service sources concurrently with `Task.WhenAll`. Give each branch its own timeout using a `CancellationTokenSource` created with `CreateLinkedTokenSource` from the caller's token. Dispose every linked source.
- Pass the caller's `CancellationToken` through asynchronous calls. Distinguish a branch timeout from cancellation of the overall request; do not turn caller cancellation into a source timeout or a successful response.
- If one source succeeds and the other fails or times out, return `200 OK`, set `PartialFailure = true`, report each source's `SourceState` as `Ok`, `Error`, or `Timeout`, and include all available documents.
- If both sources fail and there is no cache hit, return `503 Service Unavailable` with `ProblemDetails`. Do not represent total failure as an empty successful result.
- Preserve and correctly scope any valid cache-hit behavior; a cached result is not a reason to omit tenant isolation.

## Document normalization and async safety

- Build each composite document ID as `{SOURCE}:{EXTERNAL_ID}`, with the source in uppercase (for example, `SALES:DOC-101` and `SERVICE:DOC-101`). Do not assume external IDs are unique across sources.
- Normalize every `CreatedAtUtc` value to UTC and represent it as `DateTimeOffset`. Return documents sorted by `CreatedAtUtc` descending.
- Dispose cancellation sources and other disposable resources deterministically.
- Audit logging is best effort: an audit failure must never fail or change the outcome of the main document-read flow. Handle and log audit failures separately from source-read failures.
