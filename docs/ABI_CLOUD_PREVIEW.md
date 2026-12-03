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

## Acceptance and outstanding work

Offline contract tests cover identity scope, payload restrictions, response parsing, missing usage, consent, data minimization, failure isolation and billing-unit compatibility. CI also builds the container and checks anonymous access rejection. Real token issuance, role assignment, approved model invocation and private CA trust still require an authorized deployment acceptance test.

No cloud persistence, distributed budget limits, remote MCP, marketplace registration, or organization-wide provider usage ingestion is implemented yet. Do not deploy to production before these controls and governance are approved. Reported reviewer usage is not persisted in this phase and does not establish actual cost or savings.
