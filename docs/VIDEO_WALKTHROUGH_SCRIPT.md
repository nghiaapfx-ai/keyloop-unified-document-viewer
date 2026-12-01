# Scenario D: Unified Document Viewer — 8-Minute Walkthrough

**Target runtime:** 8 minutes  
**Format:** Spoken narration with VS Code and terminal screen cues

## 0:00–1:00 — Intro: Scenario D and Clean Architecture

**[Show the repository in VS Code; open the README and solution tree.]**

“Hi, in this walkthrough I’ll introduce Scenario D: Keyloop’s Unified Document Viewer. The problem is straightforward: vehicle documents live in separate Sales and Service systems, so the viewer needs one consistent response without hiding when one of those systems is unavailable.

The solution is a .NET 10 API, organized with Clean Architecture. Domain holds the dependency-free business concepts. Application coordinates the read and defines the ports. Infrastructure implements those ports with HTTP clients, caching, and audit logging. Api owns HTTP endpoints, middleware, dependency injection, health checks, and observability.

This separation keeps source-system and web concerns out of the domain. The full component and data-flow design is in `docs/SYSTEM_DESIGN.md`; repository-specific generation rules are in `.github/copilot-instructions.md`.”

## 1:00–3:00 — System design walkthrough

**[Open `docs/SYSTEM_DESIGN.md`; point to the Mermaid architecture diagram.]**

“A document request enters through the API. Middleware establishes `X-Tenant-Id` and `X-Correlation-Id`, returns those values in response headers, and adds them to the structured log scope. In Development, a missing tenant uses `dealer-default`; production requests need an explicit tenant.

After VIN normalization and validation, Application checks the tenant-scoped cache. The key is `docs:{tenantId}:{vin}`, so the same VIN for two dealers does not share a cache entry.

On a cache miss, the handler starts the Sales and Service requests concurrently with `Task.WhenAll`. Each source gets its own linked cancellation token and timeout. A source timeout is reported as `Timeout`; other source exceptions become `Error`; caller cancellation is propagated instead of being mistaken for a timeout.

If one source succeeds, the API returns `200 OK`, includes its available documents, sets `PartialFailure` to true, and reports each source’s state. If both sources fail and there is no cache hit, the API returns `503 Service Unavailable` with `ProblemDetails`. External IDs are qualified by source, timestamps are normalized to UTC, and the merged documents are sorted newest first.

For observability, the API creates an aggregation activity and records aggregation duration, downstream request outcomes, and partial failures. Request logs include correlation and tenant context. The metric labels stay low-cardinality: they identify the source and outcome, not the tenant or VIN.”

## 3:00–5:30 — Local VS Code demo

**[Open an integrated terminal at the repository root.]**

“Let’s run the application locally. The Development launch profile uses port 5245.”

```bash
dotnet run --project src/Keyloop.UnifiedDocs.Api
```

**[Open a second terminal.]**

“First, I’ll make a normal lookup and send both context headers.”

```bash
curl -i \
  -H 'X-Tenant-Id: dealer-a' \
  -H 'X-Correlation-Id: walkthrough-001' \
  'http://localhost:5245/api/v1/vehicles/1HGCM82633A004352/documents'
```

“The response is `200 OK`. Point out the echoed headers, the `Sources` states, the source-qualified document IDs, and the descending UTC timestamps. Now I’ll bypass the cache.”

```bash
curl -i \
  -H 'X-Tenant-Id: dealer-a' \
  'http://localhost:5245/api/v1/vehicles/1HGCM82633A004352/documents?bypassCache=true'
```

“Changing the tenant gives the same VIN a separate cache namespace.”

```bash
curl -i -H 'X-Tenant-Id: dealer-b' \
  'http://localhost:5245/api/v1/vehicles/1HGCM82633A004352/documents'
```

“The Development mock endpoints also expose `fail` and `delayMs`. Here, `fail=true` makes a mock source return 500, and `delayMs` adds a cancellable delay.”

```bash
curl -i 'http://localhost:5245/mock/sales/documents?vin=1HGCM82633A004352&fail=true'
curl -i 'http://localhost:5245/mock/service/documents?vin=1HGCM82633A004352&delayMs=2000'
```

“These direct calls exercise the mock endpoints. To demonstrate how the viewer aggregates a partial failure, the integration test injects `fail=true` into the Sales downstream request while Service succeeds. I’ll run that test, then the case where both mocks fail.”

```bash
dotnet test tests/Keyloop.UnifiedDocs.Tests/Keyloop.UnifiedDocs.Tests.csproj \
  --filter "FullyQualifiedName~Endpoint_returns_partial_success_when_a_mock_source_fails"

dotnet test tests/Keyloop.UnifiedDocs.Tests/Keyloop.UnifiedDocs.Tests.csproj \
  --filter "FullyQualifiedName~Endpoint_returns_problem_details_when_both_mock_sources_fail"
```

“The first returns a partial `200`; the second returns `503 ProblemDetails`. The tests use `WebApplicationFactory` and its in-memory server, so they exercise the actual API and mock endpoint pipeline without requiring a second listening server.”

## 5:30–7:00 — AI collaboration story

**[Show `.github/copilot-instructions.md`, then the design and test files.]**

“Copilot was guided with two complementary references: the system design describes the components and runtime behavior; the repository instructions enforce the project boundaries and resilience rules. Work was then requested in stages: Domain types, Application contracts and orchestration, Infrastructure adapters, API wiring, tests, and finally a targeted audit.

That audit found two subtle middleware problems. First, a production health request without a tenant was receiving the development default. Health checks now keep correlation context without manufacturing a tenant, while other production requests still require one. Second, `Response.Clear()` erased the tenant response header on an unhandled exception. The middleware now restores valid tenant and correlation headers, with regression tests for both cases.

The review also found that the timeout test needed to prove its fake client honored cancellation, and that outcome assertions should check the actual source states and returned composite IDs. Those tests were strengthened, and a separate caller-cancellation test now verifies cancellation is not classified as a source timeout.”

## 7:00–8:00 — Lessons, trade-offs, and next steps

**[Show the test summary or terminal.]**

“The main trade-off is availability versus completeness: a partial response keeps useful documents available, but makes source state explicit so clients do not mistake it for complete data. A process-local memory cache is simple for this demo, but a multi-instance deployment would need a distributed cache and an agreed freshness policy. The per-source timeout also needs tuning against real upstream service-level objectives.

The next steps are to validate the upstream contracts and authentication, decide production cache and stale-data policies, and add dependency health and telemetry exporters appropriate to deployment. Verification included a successful build, 23 passing tests, and local smoke checks for health, invalid VIN, and a complete lookup.

That’s the Unified Document Viewer: one tenant-aware API, parallel source reads, explicit degraded behavior, and clear boundaries for evolving the integrations.”
