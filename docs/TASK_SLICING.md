# Dependency-safe task slicing

Use AgentForge to extract one reviewable milestone from a deliberately structured Markdown plan. No model or SDK call is made by the slice command.

## Plan format

```markdown
# Shared requirements

Preserve public APIs.
Run the applicable regression tests.
Keep changes limited to the approved scope.

## M1 - Add the contract
Depends on: none

Add the contract and its unit tests.

## M2 - Integrate the contract
Depends on: M1

Update the consumer.
Require human approval before continuing.

## M3 - Verify the integration
Depends on: M1,M2

Run integration tests and record evidence.
```

- The exact first line is `# Shared requirements`. Put every global constraint, acceptance criterion and cross-cutting approval requirement in this section.
- Use `## M<number> - Title` for each milestone, followed immediately by `Depends on: none` or comma-separated milestone IDs. Use deeper headings for subsections. Explicit dependency declarations must describe all prerequisites; informal references in prose are not interpreted as dependencies.
- Code fences are supported. Invalid or ambiguous headings, unclosed fences, duplicate IDs, unknown or self dependencies, cycles and inconsistent completion claims are rejected.
- Put stage-specific requirements, tests and acceptance gates inside that stage. Later milestone text is intentionally omitted from the packet. Review cross-milestone requirements against the full plan before execution.

## Workflow (PowerShell)

```powershell
agentforge slice .\plan.md > .\next.md
# Inspect next.md and verify it against the full plan.
agentforge preflight .\next.md
```

After M1 has actually completed, including required tests and approvals:

```powershell
agentforge slice .\plan.md --completed M1 > .\next.md
agentforge preflight .\next.md
```

Always supply the complete set of finished milestone IDs on each invocation, not only the last ID. AgentForge checks that reported completion is dependency-closed; it does not verify completion or approval evidence. Ready milestones are selected in original document order. The original source is never changed. Use a separate output file, not the original plan path.

The candidate contains the shared text and selected milestone text with line endings normalized to LF, plus an explicit scope and review contract. It does not summarize or rewrite the selected content. The candidate goes to stdout; diagnostics go to stderr. Exit code 0 means a candidate was generated, not that it is approved or within budget. Exit 2 means all milestones were reported complete; exit 1 means invalid input. No packet is emitted in either case.

The command accepts plans up to 64,000 characters (maximum 100 milestones), and the emitted candidate must fit the same character limit. Character counts compare prompt sizes, not tokens or credits. Re-estimate the candidate separately before execution; actual savings require matched real execution data. The existing CLI/MCP preflight continues to work for arbitrary prompts. The slice command is a local CLI workflow, not an automatic MCP execution or a change to the original parser.
