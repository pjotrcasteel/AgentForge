using System.Text.RegularExpressions;

namespace TokenBudget.Application;

/// <summary>A reviewable next-milestone packet; completion is asserted by the caller, not verified by AgentForge.</summary>
public sealed record PlanSlice(string MilestoneId, string Prompt, int OriginalCharacters);

/// <summary>Extracts one milestone from an explicitly structured plan without executing or rewriting requirements.</summary>
public sealed partial class PlanSlicePlanner
{
    private const int MaxPlanCharacters = 64_000;
    private const int MaxMilestones = 100;

    /// <summary>Return the first dependency-ready unfinished milestone, or null when all are reported complete.</summary>
    public PlanSlice? CreateNext(string plan, IEnumerable<string> completed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(plan);
        ArgumentNullException.ThrowIfNull(completed);
        if (plan.Length > MaxPlanCharacters)
        {
            throw new ArgumentException("Plan must not exceed 64,000 characters.", nameof(plan));
        }

        string[] lines = plan.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        if (lines[0] != "# Shared requirements")
        {
            throw new ArgumentException("A slice plan must begin with '# Shared requirements'.", nameof(plan));
        }

        List<Stage> stages = ParseStages(lines);
        ValidateGraph(stages);
        var finished = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string id in completed)
        {
            if (!stages.Any(stage => stage.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) || !finished.Add(id))
            {
                throw new ArgumentException("Unknown or duplicate completed milestone: " + id, nameof(completed));
            }
        }

        if (stages.Any(stage => finished.Contains(stage.Id) && !stage.Dependencies.All(finished.Contains)))
        {
            throw new ArgumentException("Reported completion must include every prerequisite of a completed milestone.", nameof(completed));
        }

        Stage? next = stages.FirstOrDefault(stage => !finished.Contains(stage.Id) && stage.Dependencies.All(finished.Contains));
        if (next is null)
        {
            return null;
        }

        string shared = string.Join('\n', lines[..stages[0].StartLine]);
        string body = string.Join('\n', lines[next.StartLine..next.EndLine]);
        string boundary = "# AgentForge slice candidate\n" +
            "Review this packet against the full source plan before execution. Confirm that all cross-cutting requirements and prerequisite evidence are present.\n" +
            $"Current execution scope: ONLY milestone {next.Id}. Do not start omitted milestones.\n" +
            "Completion is caller-reported, not independently verified. Preserve all tests, acceptance criteria, visual proof and approval gates. " +
            "Stop at required approval gates; report results and re-estimate the next slice separately.\n\n";
        string prompt = boundary + shared + "\n\n" + body;
        if (prompt.Length > MaxPlanCharacters)
        {
            throw new ArgumentException("The generated packet exceeds the preflight limit; reduce shared context or the selected milestone.");
        }

        return new PlanSlice(next.Id, prompt, plan.Length);
    }

    private static List<Stage> ParseStages(string[] lines)
    {
        var stages = new List<Stage>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string? fence = null;
        for (int i = 1; i < lines.Length; i++)
        {
            string trimmed = lines[i].TrimStart();
            Match marker = FencePattern().Match(trimmed);
            if (fence is not null)
            {
                if (marker.Success && marker.Value[0] == fence[0] && marker.Length >= fence.Length &&
                    string.IsNullOrWhiteSpace(trimmed[marker.Length..]))
                {
                    fence = null;
                }

                continue;
            }

            if (marker.Success)
            {
                fence = marker.Value;
                continue;
            }

            Match heading = StageHeading().Match(lines[i]);
            if (heading.Success)
            {
                string id = heading.Groups["id"].Value;
                if (!ids.Add(id) || stages.Count >= MaxMilestones)
                {
                    throw new ArgumentException("Duplicate milestone or more than 100 milestones: " + id);
                }

                if (i + 1 >= lines.Length || !lines[i + 1].StartsWith("Depends on: ", StringComparison.OrdinalIgnoreCase))
                {
                    throw new ArgumentException("Milestone " + id + " must declare 'Depends on: none' or a comma-separated list on the next line.");
                }

                string[] dependencies = ParseDependencies(lines[i + 1]["Depends on: ".Length..]);
                if (stages.Count > 0)
                {
                    stages[^1] = stages[^1] with { EndLine = i };
                }

                stages.Add(new Stage(id, i, lines.Length, dependencies));
                i++;
            }
            else if (TopHeading().IsMatch(lines[i]) || trimmed.Contains("<!--", StringComparison.Ordinal) ||
                trimmed.Contains("-->", StringComparison.Ordinal))
            {
                throw new ArgumentException("Use only explicit '## M1 - Title' milestone headings, deeper subheadings, and no HTML comments outside fences.");
            }
        }

        if (fence is not null || stages.Count == 0)
        {
            throw new ArgumentException("The plan must have at least one milestone and all code fences must be closed.");
        }

        return stages;
    }

    private static string[] ParseDependencies(string value)
    {
        if (value.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        string[] ids = value.Split(',', StringSplitOptions.TrimEntries);
        if (ids.Any(id => !MilestoneId().IsMatch(id)) || ids.Distinct(StringComparer.OrdinalIgnoreCase).Count() != ids.Length)
        {
            throw new ArgumentException("Dependencies must be 'none' or unique comma-separated milestone IDs, e.g. M1,M2.");
        }

        return ids;
    }

    private static void ValidateGraph(List<Stage> stages)
    {
        var ids = stages.Select(stage => stage.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (Stage stage in stages)
        {
            if (stage.Dependencies.Any(id => !ids.Contains(id) || id.Equals(stage.Id, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("Unknown or self dependency in milestone " + stage.Id + ".");
            }
        }

        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (resolved.Count < stages.Count)
        {
            Stage? ready = stages.FirstOrDefault(stage => !resolved.Contains(stage.Id) && stage.Dependencies.All(resolved.Contains));
            if (ready is null)
            {
                throw new ArgumentException("Milestone dependency cycle detected. No slice was generated.");
            }

            resolved.Add(ready.Id);
        }
    }

    [GeneratedRegex(@"^## (?<id>M[0-9]{1,3}) - \S.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex StageHeading();

    [GeneratedRegex(@"^M[0-9]{1,3}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MilestoneId();

    [GeneratedRegex(@"^\s*#{1,2}(?:\s|$)", RegexOptions.CultureInvariant)]
    private static partial Regex TopHeading();

    [GeneratedRegex("^(\x60{3,}|~{3,})", RegexOptions.CultureInvariant)]
    private static partial Regex FencePattern();

    private sealed record Stage(string Id, int StartLine, int EndLine, IReadOnlyList<string> Dependencies);
}
