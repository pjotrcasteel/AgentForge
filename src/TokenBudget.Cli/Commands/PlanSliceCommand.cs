using TokenBudget.Application;

namespace TokenBudget.Cli.Commands;

/// <summary>Produces a reviewable milestone packet from a local structured plan without provider calls or execution.</summary>
internal static class PlanSliceCommand
{
    public static Task<int> RunAsync(string[] args) =>
        RunAsync(args, Console.Out, Console.Error);

    internal static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter diagnostics,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (args.Length < 2 || !File.Exists(args[1]) || new FileInfo(args[1]).Length > 256 * 1024)
            {
                throw new ArgumentException("Supply an existing plan file of at most 256 KiB: agentforge slice <plan.md> [--completed M1,M2].");
            }

            CliOptions options = CliOptions.Parse(args, 2, "completed");
            string[] completed = options.Contains("completed")
                ? options.Require("completed").Split(',', StringSplitOptions.TrimEntries)
                : [];
            string plan = await File.ReadAllTextAsync(args[1], cancellationToken);
            PlanSlice? slice = new PlanSlicePlanner().CreateNext(plan, completed);
            if (slice is null)
            {
                await diagnostics.WriteLineAsync("All milestones are reported complete. No packet generated.");
                return 2;
            }

            await diagnostics.WriteLineAsync($"Candidate {slice.MilestoneId}: {slice.Prompt.Length} packet characters; {slice.OriginalCharacters} original characters.");
            await diagnostics.WriteLineAsync("Review against the full plan and preflight the packet before execution. Character counts are not token or credit savings.");
            await output.WriteLineAsync(slice.Prompt);
            return 0;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            await diagnostics.WriteLineAsync("AgentForge slice: " + exception.Message);
            return 1;
        }
    }
}
