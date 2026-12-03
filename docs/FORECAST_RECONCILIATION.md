# Forecast receipts and completed-run comparison

This workflow closes the loop between a preflight forecast and a completed, explicitly matched provider session. It does not execute AI tasks or collect usage from a running Copilot chat automatically.

## 1. Capture the forecast before starting work

Configure the intended provider, account label and model using `agentforge setup`. Then run:

```powershell
agentforge forecast .\plan.md --output .\private-data\forecast.json
```

Create the private output directory first. A natural-language task argument is also supported. The usual preflight report and exit codes remain in force; a saved receipt is not an approval to execute. The command creates a new file and refuses to overwrite an existing one.

The versioned receipt contains the estimate ID, timestamp, provider/account label, model, estimator version, token quantiles and current usable cost quantiles if available. It does not contain task text, repository paths, prompts, source files, credentials, or account balance. Missing/stale pricing is not saved as zero. Keep receipts and usage databases outside tracked files: account labels and session IDs are still work metadata.

## 2. Obtain cumulative usage for the same completed execution

Obtain the session's cumulative usage from a permitted provider telemetry source. Use the existing checkpoint JSON schema described in [session reconciliation](SESSION_RECONCILIATION.md), with `completed: true` and no embedded `match`. Do not substitute account-wide balance changes, per-call events, or another task's totals. The operator must confirm the same scope, model, completion and any required approvals; the tool cannot independently establish them.

## 3. Reconcile

```powershell
agentforge reconcile .\private-data\session.json --forecast .\private-data\forecast.json --db .\private-data\history.db
```

The command rejects mismatched account/provider/model, mixed-model or noncumulative observations, usage observed before the forecast, incomplete checkpoints and invalid quantiles. It imports the linked checkpoint through the existing idempotent session ledger, then reports actual token total, actual/P50 ratio, whether actual tokens fell within predicted P90, forecast costs and separately typed actual credit evidence. Replaying a session does not increase its count. A receipt is intended for one execution; do not reuse it for different tasks or session IDs. Receipt identity and same-scope matching are operator assertions, not cryptographic or provider verification.

Only compatible Copilot AI-credit observations marked verified by the operator are compared against credit forecasts. Experimental SDK nano-AIU values remain provisional. USD usage is not inferred from tokens. Unknown credit comparison is null, not zero.

## 4. Review historical evidence

```powershell
agentforge provider-calibration --provider copilot --account <label> --model <model-id> --db .\private-data\history.db
```

This reuses existing calibration diagnostics and conservative readiness gates. Neither a single successful comparison nor low actual usage establishes cost savings, task quality or statistical calibration. Forecast changes remain manual. The next acceptance step is a real, authorized matched session with independently observed usage.
