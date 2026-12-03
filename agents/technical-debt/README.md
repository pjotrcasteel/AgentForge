# Technical Debt Cloud Agent

Independent AgentForge project, not part of ABI. Status: M1 synthetic gateway contract slice; not production-ready or deployed.

## Offline verification

From this directory run `dotnet run --project src/TechnicalDebtAgent.csproj -- --self-test`.
The fake gateway verifies inline stateless history, throttling retry, a model-selected read-only tool and rejection of an uncited result. No cloud calls are made.

## Cloud acceptance

Build with `docker build -t technical-debt-agent .` from this directory. Publish to an approved registry. Deploy the manual job in infra/main.bicep into an existing authorized Container Apps environment using the organization's assigned identity. Configure the full HTTPS Responses URL, token scope, approved model and identity client ID via deployment parameters. For private registries configure registry authentication separately. Install any enterprise CA via the approved image build process; never disable TLS checks. Do not commit tenant configuration or source. Start the job manually after gateway permissions are granted.

A live run must complete the synthetic fixture investigation, including a real model-selected tool call. This is a compatibility probe, not proof of durable execution or genuine repository intelligence. The model's substantive reasoning is not independently verified yet. Model usage can incur costs. Retries may incur duplicate inference charges.

## Next slices

- M2: durable authorized task API, recovery, cancellation and artifact storage.
- M3: repository tools pinned to immutable revisions, deterministic evidence validation and debt evaluations.
- M4: OpenSpec drafts and validation; no automatic source or backlog changes.
- M5: marketplace interoperability, policy, budget controls and deployment acceptance.

No internal endpoints, tenant credentials, real repository samples or internal documentation belong in this public project.
