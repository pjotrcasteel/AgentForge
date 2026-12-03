# ABI — AI Budget Intelligence

## Product boundary

ABI is a dedicated AI budget intelligence agent. It is not a general-purpose agent marketplace, coding agent, autonomous implementation platform, or new organizational AI gateway.

Its intended users are engineering teams and budget owners. Its responsibilities are to forecast token and credit consumption, evaluate budgets, compare model costs, recommend scope and prompt improvements, reconcile observed usage, and explain calibration evidence.

## Cloud target

The next implementation milestone is an authenticated cloud-hosted .NET backend with remote MCP integration and a private, account-isolated persistence layer. The cloud agent is intended to be discoverable through an existing agent marketplace. No marketplace replacement is planned.

An optional local CLI and local MCP integration remain useful for developer workflows and local provider interactions. Provider credentials and usage evidence must be explicitly authorized; the cloud cannot assume access to a user's IDE session or local filesystem. Tenant isolation, access control, consent, auditability, data minimization, and secret management are deployment prerequisites.

## Current state

The existing engine, forecast receipts, reconciliation workflow, CLI, and local MCP integration are implemented locally. The product identity is ABI. A first authenticated cloud host and stateless Responses gateway adapter are implemented in source; see [cloud preview](ABI_CLOUD_PREVIEW.md). Cloud deployment and remote MCP are not yet implemented. Real provider metering and measured savings require validation. Forecasts are advisory; ABI must not automatically execute development tasks or approve spending.

Keep the public repository generic. Do not commit organization-specific infrastructure, repository details, credentials, or actual billing data.
