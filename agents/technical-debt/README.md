# Technical Debt Cloud Agent

Independent AgentForge project, not part of ABI. Status: M2 durable synthetic investigation preview; not production-ready or deployed.

## Offline verification

From this directory run `dotnet run --project src/TechnicalDebtAgent.csproj -- --self-test`.
The fake gateway verifies inline stateless history, throttling retry, a model-selected read-only tool and rejection of an uncited result. No cloud calls are made.

## Cloud acceptance

Build with `docker build -t technical-debt-agent .` from this directory. Publish to an approved registry. Deploy the manual job in infra/main.bicep into an existing authorized Container Apps environment using the organization's assigned identity. Configure the full HTTPS Responses URL, token scope, approved model and identity client ID via deployment parameters. For private registries configure registry authentication separately. Install any enterprise CA via the approved image build process; never disable TLS checks. Do not commit tenant configuration or source. Start the job manually after gateway permissions are granted.

A live run must complete the synthetic fixture investigation, including a real model-selected tool call. This is a compatibility probe, not proof of durable execution or genuine repository intelligence. The model's substantive reasoning is not independently verified yet. Model usage can incur costs. Retries may incur duplicate inference charges.

## Next slices

- M3: repository tools pinned to immutable revisions, deterministic evidence validation and debt evaluations.
- M4: OpenSpec drafts and validation; no automatic source or backlog changes.
- M5: marketplace interoperability, policy, budget controls and deployment acceptance.

No internal endpoints, tenant credentials, real repository samples or internal documentation belong in this public project.

## Durable fixture API (M2)

Use infra/durable.bicep with an existing private Blob container and two approved identities. Grant both scoped Blob Data Contributor access; grant only the worker gateway access. Configure a single-tenant Entra v2 API registration, audience, and the TechnicalDebt.Investigate app role. Assign the role to authorized clients. Registry access, CA trust, retention, network routing and RBAC are provisioned separately. Deploy only in a controlled pilot; the worker scans the container every minute and handles at most one task per execution.

- PUT /v1/investigations/{client-generated-guid}: submit the fixed synthetic objective (no prompt or source input).
- GET /v1/investigations/{guid}: status and completed result.
- POST /v1/investigations/{guid}/cancel: conditional cancellation.

Send a valid Entra bearer token for the API, not the gateway. The same owner and ID returns the existing task. Other owners receive 404. A five-minute lease fences stale writes; interrupted work restarts once. Cancellation prevents stale result commits but does not stop an already submitted model request. No per-turn resume, hard monetary budget or production throughput guarantee yet. Keep the fixture-only scope until the authentication and storage deployment has been verified.
