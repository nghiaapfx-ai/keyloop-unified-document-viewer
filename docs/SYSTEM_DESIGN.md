# System Design: The Unified Document Viewer

## 1. Purpose and scope

The Unified Document Viewer returns a vehicle's documents from the Sales and Service systems through one API. It normalizes the source records into a common response, makes tenant and request context explicit, and allows one source to fail without discarding results from the other.

This is the target design for Scenario D, not a description of fully implemented behavior. The current API project is an ASP.NET Core starter scaffold; the components below are intended additions.

## 2. Assumptions

- **VIN input:** Trim leading and trailing whitespace, then normalize to uppercase using invariant casing before validation, lookup, or cache-key construction. For standard road-vehicle VINs, validate the 17-character format and reject `I`, `O`, and `Q`. Keep the validation rule isolated so it can be adjusted if supported markets or vehicle identifiers require a different policy. Invalid input returns `400 Bad Request` with `ProblemDetails`; it does not call either source.
- **Document identity:** External IDs may collide across Sales and Service. Produce a composite ID as `{SOURCE}:{EXTERNAL_ID}`, with an uppercase source name (for example, `SALES:DOC-101` and `SERVICE:DOC-101`).
- **Time normalization:** Represent `CreatedAtUtc` as `DateTimeOffset`, normalize source timestamps to UTC, and sort the combined document list newest first. Source adapters must define how timestamps without an offset are interpreted; do not silently treat an unspecified local time as UTC.
- **Tenant context:** Read `X-Tenant-Id` at the API boundary and propagate it through application calls, source requests where supported, structured logs, and tenant-scoped cache keys. Use `"dealer-default"` only in local/development when the header is absent. In other environments require tenant context or apply an explicitly configured identity policy; never silently use the development default.
- **Correlation context:** Preserve a valid incoming `X-Correlation-Id` or generate one at the API boundary. Return it in the response header and propagate the same value through logs and outbound HTTP requests.
- **Cache isolation:** Use `docs:{tenantId}:{vin}` as the normalized VIN document cache key. Cache contents and invalidation must remain tenant-scoped.
- **Per-source timeout:** Give Sales and Service independent, configurable timeout budgets. Initial design assumption: **2 seconds per branch**, subject to upstream latency/SLO validation. Each branch has its own linked cancellation source; the caller's cancellation token remains authoritative. Because branches execute concurrently, source waiting is bounded approximately by the longer branch budget, not the sum of both budgets, excluding local processing.
- **Degraded response:** If one source returns documents and the other errors or times out, return `200 OK`, include available documents, set `PartialFailure = true`, and report a per-source `SourceState` of `Ok`, `Error`, or `Timeout`. A source that succeeds with no documents is still `Ok`.
- **Total failure:** If both sources fail or time out and there is no usable cache hit, return `503 Service Unavailable` with `ProblemDetails`. Do not turn caller cancellation into a source timeout or a successful response.
- **Cached results:** A usable cache hit may be served according to the configured freshness policy when sources are unavailable. Cache age/freshness and stale-on-error behavior require product and operational agreement; any served cached content must retain its tenant isolation.
- **Audit:** Audit recording is best effort for the document-read path. Audit failures are isolated and logged and must not alter the response outcome.

## 3. Architecture

```mermaid
flowchart LR
    Client[Viewer client]
    subgraph Api["Api · ASP.NET Core"]
        Middleware[Context middleware<br/>tenant and correlation]
        Endpoint[Minimal API endpoint<br/>validation and HTTP mapping]
        Problem[ProblemDetails]
        Health[Health checks]
        Telemetry[Logging, metrics, tracing]
    end
    subgraph Application["Application"]
        UseCase[Get vehicle documents]
        Ports[Sales / Service / cache / audit interfaces]
        Merge[Normalize, merge, sort, classify outcomes]
    end
    subgraph Domain["Domain"]
        Models[Document and source-state concepts]
        Rules[Identity and normalization rules]
    end
    subgraph Infrastructure["Infrastructure"]
        SalesAdapter[Sales client]
        ServiceAdapter[Service client]
        Cache[Tenant-scoped document cache]
        Audit[Best-effort audit adapter]
    end
    Sales[(Sales system)]
    Service[(Service system)]
    CacheStore[(Cache store)]
    AuditSink[(Audit sink)]

    Client --> Middleware --> Endpoint
    Endpoint -->|validated VIN + context + CancellationToken| UseCase
    UseCase --> Ports
    UseCase --> Merge
    Merge --> Models
    Merge --> Rules
    Ports -. implemented by .-> SalesAdapter
    Ports -. implemented by .-> ServiceAdapter
    Ports -. implemented by .-> Cache
    Ports -. implemented by .-> Audit
    SalesAdapter --> Sales
    ServiceAdapter --> Service
    Cache --> CacheStore
    Audit --> AuditSink
    Endpoint -->|HTTP failures| Problem
    Endpoint --> Health
    Middleware -. request context .-> Telemetry
    UseCase -. operation events .-> Telemetry
    Endpoint -->|response + correlation header| Client
```

### Component roles

- **Api:** Hosts the ASP.NET Core Minimal API, request-context middleware, dependency-injection composition, health checks, observability instrumentation, and HTTP response mapping. It validates transport input and maps application outcomes to status codes and `ProblemDetails`.
- **Application:** Orchestrates the document-read use case and defines ports for Sales, Service, cache, and audit operations. It starts the two source reads concurrently, applies independent timeouts, coordinates cache behavior, normalizes/merges results, and classifies partial and total failures.
- **Domain:** Holds framework-independent document concepts and business rules, including source-qualified identity and timestamp normalization requirements. It has no external package dependencies and does not depend on other layers.
- **Infrastructure:** Implements Application ports. It owns HTTP clients, source-specific wire models and mapping, cache technology, and audit integration. Source-specific failures are translated into explicit outcomes for the use case.
- **Sales and Service systems:** Independent upstream document providers. Their contracts, authentication, rate limits, and support for tenant/correlation headers are integration concerns.
- **Cache store:** Stores normalized or otherwise versioned results under a tenant-scoped key. Its technology and freshness policy are deployment/configuration decisions.
- **Audit sink:** Records audit events independently from the main read result; failure to record an event does not fail the read.

### Data flow

1. The client calls the document endpoint with a VIN and, where available, `X-Tenant-Id` and `X-Correlation-Id`.
2. API middleware establishes tenant and correlation context, applies the development-only tenant default where appropriate, and makes both values available to logs and downstream code.
3. The Minimal API trims and uppercases the VIN, validates it, and passes the normalized VIN, request context, and cancellation token to the Application use case.
4. The use case builds the tenant-scoped cache key and evaluates the configured cache policy. It starts Sales and Service reads concurrently with `Task.WhenAll`; each branch uses its own `CancellationTokenSource.CreateLinkedTokenSource` and timeout budget.
5. Infrastructure adapters send outbound requests with the correlation ID and tenant ID when supported, translate upstream responses, and report errors/timeouts without masking caller cancellation.
6. The use case assigns source states, qualifies document IDs with their source, normalizes timestamps to UTC, merges available results, and sorts by `CreatedAtUtc` descending. It updates or reads the cache according to the cache policy and attempts best-effort audit recording.
7. The API maps a complete or partial result to `200 OK`, maps total source failure without a usable cache hit to `503 Service Unavailable` with `ProblemDetails`, and returns the correlation ID in the response header.

### Request Data Flow

The following diagram illustrates the end-to-end execution path for `GET /api/v1/vehicles/{vin}/documents`:

```text
Client / Swagger UI
       │
       │  GET /api/v1/vehicles/{vin}/documents
       │  Headers: X-Tenant-Id, X-Correlation-Id (optional)
       ▼
┌──────────────────────────────────────────────────────────┐
│ 1. API & Middleware Layer (Keyloop.UnifiedDocs.Api)      │
│  • RequestContextMiddleware:                             │
│    - Extract or default X-Tenant-Id & X-Correlation-Id   │
│    - Attach to IRequestContext, Log Scope & Response     │
│  • Endpoint Input Validation:                            │
│    - Validate 17-character alphanumeric VIN format       │
│    - Invalid VIN -> 400 Bad Request (ProblemDetails)     │
└──────────────────────────────┬───────────────────────────┘
                               │ Validated Query (VIN, TenantId, CorrelationId)
                               ▼
┌──────────────────────────────────────────────────────────┐
│ 2. Application Layer (DocumentAggregationService)        │
│  • Tenant-Scoped Cache Lookup:                           │
│    - Key: "docs:{tenantId}:{normalizedVin}"              │
│    - Cache Hit -> Return 200 OK (fromCache: true)        │
│  • Cache Miss -> Concurrent Fan-Out (Task.WhenAll):      │
│    ├──► Branch A: ISalesDocumentClient (Linked CTS)      │
│    └──► Branch B: IServiceDocumentClient (Linked CTS)    │
└──────────────┬───────────────────────────┬───────────────┘
               │                           │
               ▼                           ▼
┌────────────────────────────┐ ┌────────────────────────────┐
│ 3a. Sales Adapter          │ │ 3b. Service Adapter        │
│  • Propagate Context Hdrs  │ │  • Propagate Context Hdrs  │
│  • Per-Branch Timeout      │ │  • Per-Branch Timeout      │
│  • Map Sales DTO -> Domain │ │  • Map Service DTO -> Domain│
└──────────────┬─────────────┘ └─────────────┬──────────────┘
               │ (Success / Timeout / Error) │
               └──────────────┬──────────────┘
                              ▼
┌──────────────────────────────────────────────────────────┐
│ 4. Normalization, Resilience & Response Decision         │
│  • All sources failed or timed out?                      │
│    └──► Yes: Return 503 Service Unavailable (ProblemDetails)
│  • At least one source succeeded:                        │
│    - Normalize IDs: "{SOURCE}:{EXTERNAL_ID}"             │
│    - Convert timestamps -> UTC (CreatedAtUtc)            │
│    - Merge & sort descending by CreatedAtUtc             │
│    - Set partialFailure = true if any branch failed      │
│    - Record per-source status (Succeeded/TimedOut/Failed)│
│    - Store in IMemoryCache (tenant-scoped TTL)           │
│    └──► Return 200 OK (UnifiedDocumentsResponse)         │
└──────────────────────────────────────────────────────────┘
```

```mermaid
sequenceDiagram
    autonumber
    participant Client as Client / Swagger UI
    participant API as Aggregation API
    participant Cache as Tenant Cache (IMemoryCache)
    participant Sales as Sales API
    participant Service as Service API

    Client->>API: GET /api/v1/vehicles/{vin}/documents<br/>(X-Tenant-Id, X-Correlation-Id)
    API->>API: Extract context & validate 17-char VIN

    alt Invalid VIN format
        API-->>Client: 400 Bad Request (ProblemDetails)
    else Valid VIN
        API->>Cache: Lookup "docs:{tenantId}:{vin}"
        alt Cache Hit
            Cache-->>API: Cached documents
            API-->>Client: 200 OK (fromCache: true)
        else Cache Miss
            par Query both systems concurrently (per-branch timeout)
                API->>Sales: Fetch sales documents (with Tenant & Correlation headers)
                Sales-->>API: Sales documents or timeout/error
            and
                API->>Service: Fetch service documents (with Tenant & Correlation headers)
                Service-->>API: Service documents or timeout/error
            end

            alt Both sources failed or timed out
                API-->>Client: 503 Service Unavailable (ProblemDetails)
            else At least one source succeeded
                API->>API: Normalize IDs ({SOURCE}:{ID}), UTC timestamps & sort desc
                API->>Cache: Store tenant-scoped result (TTL)
                API-->>Client: 200 OK (documents + partialFailure flag & source status)
            end
        end
    end
```

## 4. API and outcome contract

The document response should include the normalized VIN, the document collection, `PartialFailure`, and an explicit state for each source (`Ok`, `Error`, or `Timeout`). Successful empty results remain distinguishable from unavailable sources.

| Condition | HTTP result | Response behavior |
|---|---|---|
| Invalid VIN or missing required production tenant context | `400 Bad Request` | `ProblemDetails`; no source requests |
| Both sources succeed, including zero documents | `200 OK` | Both states `Ok`, `PartialFailure = false` |
| One source succeeds and one fails or times out | `200 OK` | Include available documents, report both states, `PartialFailure = true` |
| Both sources fail or time out; usable cache hit exists | `200 OK` | Serve cache according to freshness policy and identify cached/degraded semantics in the contract |
| Both sources fail or time out; no usable cache hit | `503 Service Unavailable` | `ProblemDetails` |
| Caller cancels the request | Request is canceled | Propagate cancellation; do not misclassify it as an upstream timeout |

## 5. Technology choices and trade-offs

| Concern | Choice | Trade-off |
|---|---|---|
| Runtime and HTTP API | .NET 10 / ASP.NET Core Minimal APIs | Small endpoint surface and built-in hosting/DI; explicit endpoint mapping and response contracts need discipline as the API grows. |
| Layering | Separate Domain, Application, Infrastructure, and Api projects | Makes dependency direction enforceable and supports isolated testing; requires deliberate mapping between transport, domain, and upstream models. |
| Upstream integration | Typed `HttpClient` clients registered through `IHttpClientFactory` in Infrastructure | Centralizes client configuration and connection management; each source still needs its own authentication, timeout, and error mapping. |
| Parallel calls | `Task.WhenAll` with per-branch linked cancellation sources | Reduces latency and preserves independent source states; consumes concurrent upstream capacity and requires careful cancellation/exception classification. |
| Resilience | Explicit per-source timeout budgets; narrowly scoped retries only when upstream semantics and the end-to-end budget permit | Retries can hide transient faults, but amplify load and latency. Do not retry caller cancellation, validation failures, or non-transient errors; avoid retrying by default until source contracts justify it. |
| Cache | Tenant-scoped cache behind an Application port; a process-local memory cache is suitable for a single-instance/local deployment | Memory cache is simple and low latency but is not shared across instances and is lost on restart. A distributed cache improves consistency and scale but adds network dependency, operations, and serialization/versioning concerns. |
| Errors | Stable application outcomes mapped by Api to HTTP status and `ProblemDetails` | Keeps HTTP concerns out of Application; requires a deliberate mapping so upstream details and sensitive data are not leaked. |
| Time representation | `DateTimeOffset` normalized to UTC | Preserves an unambiguous instant across sources; a source that omits its offset needs an explicit adapter policy rather than an implicit local-time conversion. |
| Observability | .NET logging, metrics, and distributed tracing with OpenTelemetry-compatible instrumentation/export | Enables vendor-neutral instrumentation; exporters, retention, sampling, and cardinality controls must be configured for each environment. |

## 6. Observability strategy

### Structured logs

- Emit structured events for request start/completion, source-call start/completion, cache hit/miss, partial failure, total failure, and audit failure.
- Include `CorrelationId` and `TenantId` consistently in request and source-operation log scopes. Also include normalized VIN only if it is approved for the logging data classification; otherwise use a non-reversible or suitably protected identifier.
- Record source name, outcome/state, elapsed time, cache outcome, and sanitized error category. Do not log document contents, credentials, authorization headers, or raw upstream error bodies.
- Log source failures at a level appropriate to the degraded/total outcome; expected cancellation due to caller disconnect should not be logged as an upstream fault.

### Metrics

Expose low-cardinality metrics such as:

- Request count and duration by route and final outcome/status.
- Upstream call count, duration, and outcome by source (`Sales` / `Service`).
- Partial-failure and total-failure counts.
- Cache hit/miss count and cache operation duration.
- Timeout counts by source.

Do not use `TenantId`, VIN, correlation ID, document ID, or other unbounded identifiers as metric labels. They create high cardinality and may expose sensitive information.

### Tracing

- Create a server span for each API request and child spans for the Application operation, cache operations, audit attempt, and each outbound source request.
- Propagate W3C trace context through HTTP clients where supported; also send `X-Correlation-Id` and `X-Tenant-Id` according to upstream contracts.
- Annotate spans with source, outcome, and timeout information without recording document payloads or secrets. Keep sampling configurable and ensure error/degraded requests remain diagnosable.

### Health checks

Expose process/readiness health separately from upstream dependency diagnostics. A transient Sales or Service outage should be observable and may affect dependency health reporting, but should not necessarily make the API process unready if it can still serve partial or cached results. Keep liveness checks independent of remote dependencies.

## 7. GenAI collaboration approach

Use GenAI as an engineering assistant for bounded work: explain design alternatives, draft adapters and tests, identify edge cases, and review changes against the architecture and response contract. Keep a human responsible for architectural decisions, source-system contract verification, privacy/security review, and production approval.

- Provide only the minimum sanitized context needed; do not submit credentials, customer/vehicle records, production logs, or other restricted data to tools that are not approved for that data.
- Ask for focused changes and require generated code to preserve project boundaries, cancellation propagation, tenant isolation, and explicit failure states.
- Verify generated changes with code review, focused automated tests (including one-source timeout/failure and total-failure cases), and build/type checks. Treat generated explanations and tests as proposals, not evidence that behavior is correct.
- Do not allow generated code to deploy, modify production data, or change security-sensitive configuration without explicit human review and authorization.


