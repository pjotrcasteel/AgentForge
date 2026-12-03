# ABI in VS Code Copilot Chat (v1.8 preview)

ABI integrates with GitHub Copilot Chat using a **custom agent and a local .NET MCP server**. This is the current supported VS Code integration mechanism; the older Chat Participant extension API is deprecated for the Copilot harness.

In the normal workflow, you select **ABI** from the Copilot agent picker and type **one task**, such as:

> Refactor the lighting engine

Copilot calls ABI's `preflight_task(prompt)` MCP tool to obtain a deterministic token forecast, budget decision, prompt-scope advice and a suggested narrower prompt. **The task is not executed.** Switch back to your implementation agent only after you review the findings.

## Upgrade from the former AgentForge preview

ABI is a new package/command identity. Uninstall the old `AgentForge.TokenBudget.Cli` package if it is installed, then install `ABI.TokenBudget.Cli`. Existing settings in the former application-data directory remain usable when no ABI settings exist; `ABI_CONFIG_PATH` takes precedence over the legacy environment variable. Review and remove the old `.github/agents/agentforge.agent.md` and `agentforge` MCP server entry from each workspace before running the new installer. Keep other servers and user-owned instructions intact. The installer refuses legacy conflicts instead of silently overwriting them.

## One-time Windows setup

Requirements: Visual Studio Code with GitHub Copilot Chat, .NET 10 installed, and the ABI .NET tool installed.

1. Download the `abi-dotnet10-tool-preview` package artifact from the latest **successful** [ABI CI run](https://github.com/pjotrcasteel/AgentForge/actions/workflows/ci.yml) and extract the `.nupkg` file into a local `downloads` folder. This preview is **not yet published to NuGet.org**. Alternatively, clone the source repository and run `dotnet pack .\src\TokenBudget.Cli -c Release --output .\downloads`.
2. In PowerShell, from the folder containing `downloads`, install or update the CLI:

```powershell
dotnet tool install --global --add-source .\downloads ABI.TokenBudget.Cli --version 1.8.0-preview.1
# If a prior version is already installed, use 'dotnet tool update' with the same options instead.
abi setup
```

3. Open your development project (for example, `Wyrmforge`) as a folder in VS Code. In its terminal run:

```powershell
abi vscode init
```

Run `abi doctor` in the same terminal to check your agent files, MCP server configuration, executable on PATH, and selected provider/model. It is read-only and works offline. Missing credit balances remain **unknown** and never prevent a token-only preflight.

The installer creates `.github/agents/abi.agent.md` and `.vscode/mcp.json` in **that workspace only**. It refuses to overwrite conflicting files. If `.vscode/mcp.json` already has other servers, it keeps that file unchanged and uses a separate portable `.mcp.json` when available. No credentials or prompt history are written to either file.

4. In Copilot Chat, choose the **Copilot** harness and select **ABI** from the custom-agent picker. Start the `abi` MCP server if prompted and review the workspace/MCP trust request. Enter your task in ordinary language; there are no budget switches to type on each request.

5. Expand the tool call and confirm it was **ABI → preflight_task**, not an answer invented by the language model. The tool output should contain token P10/P50/P90, a provider budget decision and prompt-scope guidance. [VS Code documents this verification process](https://code.visualstudio.com/docs/agent-customization/mcp-servers).

## Compare model prices during preflight

If live Copilot pricing was explicitly enabled in setup, preflight reads the current model catalog once and compares the configured model against up to three lower-price candidates. The comparison uses the same estimated workload and billing unit. Stale, future-dated, incomplete and ambiguous model prices are excluded. If the configured model has no unambiguous current price, there is no savings comparison.

For broad or underspecified tasks, ABI advises narrowing scope before considering a cheaper model. A lower modeled price is not proof of equivalent capability, tool support, context capacity, output quality or actual credits saved. The configured model and budget decision remain unchanged. No task is submitted and no model is automatically switched.

Without pricing consent the workflow stays offline, and catalog price comparisons are unavailable.

## Optional real-account check

After `abi setup`, run `abi copilot status` in the terminal. Confirm **yes** only if you want a live SDK request for model pricing and account quota information. No model is called to answer a prompt; ABI does not submit a task or start a session.

This command uses the account *label* and model from setup; it does not establish that the label matches the SDK-authenticated user. The SDK may expose premium-interaction quotas while the actual AI-credit balance remains unavailable. Saved allowances and used credits retain the time you entered them. Stale or missing timestamps do not silently become fresh. Declining consent makes no SDK calls.

## Refresh your credit snapshot without setup

When the GitHub billing dashboard shows a new AI-credit balance, run:

```powershell
abi copilot balance
```

Enter the allowance and used credits explicitly for the same account and billing period. Use nonnegative whole credits without separators, or type `unknown` when a figure is unavailable. Blank input or end of input cancels without saving. The command keeps your model, account label and SDK pricing preference unchanged and does not contact GitHub. Remaining credits are shown only when both figures are known. The timestamp records your manual entry, not provider verification; it does not measure a specific task's usage.

Rerunning setup with unchanged credit defaults preserves the original observation timestamp. Switching account labels clears the previous account's credit defaults and live-pricing consent. Mixing a newly entered value with an old retained value does not create a fresh observation. Refresh both figures before relying on the remaining-balance policy.

## Security and accounting

- The MCP tool is **read-only**. It does not run a development task, modify source, upload the prompt to an AI reviewer, or override a deterministic decision. It inspects only local repository metadata when the VS Code server starts in a Git checkout.
- `abi setup` stores non-secret account preferences in your user application-data folder. No keys are written to MCP configuration. Live Copilot **model-pricing lookup** occurs only if you explicitly enabled it during setup; it does not submit task content.
- A Copilot Chat preflight **itself may consume your GitHub AI credits**. Those credits are separate from the *forecasted* future task. ABI does not receive a reliable automatic per-chat credit balance from the VS Code model picker.
- Select the actual model in `abi setup` to match the one you intend to use in Copilot. Until prices or allowance balances are available, provider cost remains **unknown**, not zero. Your reported 30,000 monthly credits is an account-specific configuration, not a universal default.
- The custom agent exposes only `abi/*` MCP tools. It has no edit, shell, or task-execution tools. Switch to a different Copilot agent for implementation after reviewing the forecast and approval gates.
- The MCP prompt argument is always interpreted as **literal task text**, never as a filesystem path. This prevents an AI-supplied filename from causing the tool to read an arbitrary document.

## Troubleshooting

- **`abi` not found:** restart VS Code after global tool installation, check `abi --help` in the integrated terminal and verify the tool is on your PATH.
- **MCP server not starting:** run `abi mcp` in a terminal to check that it starts without writing ordinary text to standard output. Stop it with Ctrl+C, then use **MCP: List Servers → abi → Show Output** in VS Code.
- **Agent missing from picker:** check that `.github/agents/abi.agent.md` exists in the opened workspace and that the Copilot harness is selected.
- **Existing configuration conflict:** the installer does not overwrite user-owned `.vscode/mcp.json`, `.mcp.json` or custom-agent files. Merge the server entry manually and rerun `abi vscode init` only after reviewing it.

## Limitations and next acceptance gate

The C# integration and fixture-based tests can be verified in GitHub Actions, but **live VS Code/Copilot MCP interoperability and authenticated account balances need an opt-in test on your machine**. A passing build does not prove the selected Copilot chat model's credit usage or future-run forecast accuracy.

Official references: [VS Code custom agents](https://code.visualstudio.com/docs/agent-customization/custom-agents), [MCP configuration](https://code.visualstudio.com/docs/agents/reference/mcp-configuration), [Copilot tool selection](https://code.visualstudio.com/docs/agents/reference/custom-agent-file-reference).
