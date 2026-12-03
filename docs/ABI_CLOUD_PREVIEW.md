# ABI cloud agent — preview foundation

This is a dedicated authenticated budget intelligence host, separate from the existing local API and CLI. It does not execute development tasks, browse caller repositories, or replace a marketplace.

## Deployment configuration

Build from the repository root:

```sh
docker build -f src/TokenBudget.Cloud/Dockerfile -t abi-cloud .
```

Set these environment variables using the deployment's private configuration:

| Variable | Purpose |
| --- | --- |
| Identity__TenantId | Explicit Entra tenant GUID |
| Identity__Audience | ABI API token audience |
| Identity__RequiredRole | Required app role assigned to authorized callers |
| Gateway__Endpoint | Full approved HTTPS Responses API URL ending in /responses |
| Gateway__Scope | Gateway resource scope ending in /.default |
| Gateway__ManagedIdentityClientId | User-assigned managed identity client GUID |
| Gateway__Model | Approved model deployment name |
| Gateway__MaxOutputTokens | Output bound, default 800, permitted range 128–2048 |
| Persistence__Server | Approved Azure SQL server |
| Persistence__Database | ABI database name |
| Persistence__ManagedIdentityClientId | Explicit user-assigned managed identity for SQL |

No provider defaults or API key fallback are supplied. Attach the configured user-assigned managed identity to the Azure workload, obtain approval for the Gateway connection and deployments, and install the approved private CA chain through the private deployment process. TLS verification remains enabled. No internal endpoints, CA certificates, IDs or organization-specific infrastructure are included.

The host expects Entra v2 access tokens issued to its configured audience and tenant, with the required app role and an object ID claim. Incoming HTTPS termination and network restrictions are deployment responsibilities. Health is anonymous and returns no configuration or model information.

## API

`POST /v1/budget/preflight` requires a bearer token. Example synthetic body:

```json
{
  "plan": "Fix a validation defect and run regression tests.",
  "modelId": "example-execution-model",
  "provider": "GitHubCopilot",
  "budget": { "maxCumulativeTokens": 100000 },
  "allowAiReview": false
}
```

The execution model in the request is only a forecast scenario, not the model invoked by ABI. Pricing and balance snapshots are optional, caller-supplied scenarios; unknown values remain unknown. The authenticated subject scopes the scenario but does not establish a provider account's actual entitlement.

Set allowAiReview to true only when the caller approves sending structured budget metrics to the configured Gateway. The reviewer receives no raw task text, repository path, account identifier or milestone description. It makes at most one stateless, bounded non-streaming Responses request, with storage and background processing disabled. The deterministic assessment remains authoritative. Model advice and reported input/output/cache/reasoning token usage are returned separately; missing usage is null. No conversion to credits is invented.

On throttling or provider rejection, return the deterministic forecast and a separate review status, with Retry-After seconds where available. No automatic replay of potentially billable POST requests is performed in this slice. A later retry policy must explicitly account for duplicate spend, backoff and an overall budget. Local rate limiting is per process, not a distributed spending cap.

## Durable forecast and self-consumption evidence

Apply `deploy/sql/001-cloud-forecast-ledger.sql` through a deployment identity before accepting requests. Grant the runtime managed identity only the required SELECT, INSERT and UPDATE permissions on the ledger table; no DDL or DELETE permission is required. Runtime connections are encrypted and validate the SQL server certificate. The host requires explicit SQL configuration, with no silent in-memory or SQLite fallback.

Every valid preflight inserts the original metrics-only forecast before optional model invocation. Keys are derived from authenticated tenant ID, object ID and generated estimate ID; all reads and updates use all three keys. This is application-enforced isolation, not SQL row-level security. The ledger contains no plan, repository path, generated advice or credentials. Model/deployment names and authenticated identifiers are still private metadata.

An opted-in model invocation starts in Pending state. Recorded means an outcome has been written, not necessarily that provider usage is known. Missing counters remain null. A failed initial write prevents model invocation. If the final write cannot be confirmed after an invocation, the response exposes ReviewOutcomeNotConfirmed and retains the returned review and metrics; the durable record may remain pending. A process crash or cancellation can also leave a pending record. Never automatically replay such an invocation or interpret its unknown cost as zero.

`GET /v1/budget/forecasts/{estimateId}` returns the stored forecast and separate review metrics only for the authenticated caller; other callers receive 404. The health endpoint is a liveness check, not proof of SQL readiness. Storage does not authenticate caller-supplied price/balance snapshots or enforce a distributed spend cap. Requests are not globally deduplicated.

## Acceptance and outstanding work

Offline contract tests cover identity scope, payload restrictions, response parsing, missing usage, consent, data minimization, failure isolation and billing-unit compatibility. CI also builds the container and checks anonymous access rejection. Real token issuance, role assignment, approved model invocation and private CA trust still require an authorized deployment acceptance test.

Cloud SQL persistence and self-consumption evidence are now implemented. CI includes SQL Server integration tests of the exact schema and account isolation. Azure managed identity connectivity remains a deployment acceptance check. Distributed budget limits, remote MCP, marketplace registration, actual organizational provider ingestion, retention policy and verified savings remain outstanding. Do not deploy to production before required controls and governance are approved.
