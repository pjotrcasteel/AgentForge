using Microsoft.VisualStudio.TestTools.UnitTesting;
using TokenBudget.Application;
using TokenBudget.Cli.Commands;

namespace TokenBudget.Cli.Tests;

[TestClass]
public sealed class PlanSliceTests
{
    private const string Shared = "# Shared requirements\nNo public API breaks.\nRun regression tests.\n";
    private const string First = "## M1 - Add contract\nDepends on: none\nAdd Contract.cs.\n";
    private const string Second = "## M2 - Integrate\nDepends on: M1\nUpdate Consumer.cs.\nRequire human approval.\n";
    private const string Third = "## M3 - Verify\nDepends on: M2\nRun integration tests and capture visual proof.\n";

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void NextPacketPreservesSharedRequirementsAndOnlySelectedMilestone()
    {
        PlanSlice? slice = new PlanSlicePlanner().CreateNext(Shared + First + Second + Third, []);

        Assert.IsNotNull(slice);
        Assert.AreEqual("M1", slice.MilestoneId);
        StringAssert.Contains(slice.Prompt, Shared);
        StringAssert.Contains(slice.Prompt, First.TrimEnd());
        StringAssert.Contains(slice.Prompt, "Review this packet against the full source plan");
        Assert.IsFalse(slice.Prompt.Contains("Consumer.cs", StringComparison.Ordinal));
        Assert.IsFalse(slice.Prompt.Contains("## M3", StringComparison.Ordinal));
        Assert.AreEqual((Shared + First + Second + Third).Length, slice.OriginalCharacters);
    }

    [TestMethod]
    public void ForwardDependenciesAreResolvedBeforeDocumentOrder()
    {
        PlanSlice? slice = new PlanSlicePlanner().CreateNext(Shared + Second + First + Third, []);

        Assert.IsNotNull(slice);
        Assert.AreEqual("M1", slice.MilestoneId);
    }

    [TestMethod]
    public void CompletedPrerequisiteUnlocksNextMilestoneAndRetainsApproval()
    {
        PlanSlice? slice = new PlanSlicePlanner().CreateNext(Shared + First + Second + Third, ["m1"]);

        Assert.IsNotNull(slice);
        Assert.AreEqual("M2", slice.MilestoneId);
        StringAssert.Contains(slice.Prompt, Second.TrimEnd());
        StringAssert.Contains(slice.Prompt, "Stop at required approval gates");
        Assert.IsFalse(slice.Prompt.Contains("Add Contract.cs.", StringComparison.Ordinal));
    }

    [TestMethod]
    public void CompletedPlanProducesNoPacket()
    {
        Assert.IsNull(new PlanSlicePlanner().CreateNext(Shared + First + Second + Third, ["M1", "M2", "M3"]));
    }

    [TestMethod]
    [DataRow("M2")]
    [DataRow("M1,M3")]
    [DataRow("M9")]
    [DataRow("M1,m1")]
    public void InvalidCompletionClaimsAreRejected(string completed)
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            new PlanSlicePlanner().CreateNext(Shared + First + Second + Third, completed.Split(',')));
    }

    [TestMethod]
    [DataRow("## M1 - First\nDepends on: M9\n")]
    [DataRow("## M1 - First\nDepends on: M1\n")]
    [DataRow("## M1 - First\nDepends on: M2\n## M2 - Second\nDepends on: M1\n")]
    [DataRow("## M1 - First\nDepends on: none\n## m1 - Duplicate\nDepends on: none\n")]
    [DataRow("## M1 - First\nNo dependency declaration.\n")]
    [DataRow("## M1 - First\nDepends on: none\n## Shared constraints\nDo not drop these.\n")]
    [DataRow("## M1 - First\nDepends on: M2,M2\n## M2 - Second\nDepends on: none\n")]
    public void InvalidGraphsAndAmbiguousBoundariesFailClosed(string stages)
    {
        Assert.ThrowsExactly<ArgumentException>(() => new PlanSlicePlanner().CreateNext(Shared + stages, []));
    }

    [TestMethod]
    public void CycleInLaterMilestonesBlocksEvenAnIndependentFirstMilestone()
    {
        const string cycle = "## M2 - A\nDepends on: M3\n## M3 - B\nDepends on: M2\n";
        Assert.ThrowsExactly<ArgumentException>(() => new PlanSlicePlanner().CreateNext(Shared + First + cycle, []));
    }

    [TestMethod]
    public void FencedMilestoneLookalikesArePreservedWithoutBecomingStages()
    {
        string example = new string((char)96, 3) + "\n## M9 - Example\nDepends on: none\n" + new string((char)96, 3) + "\n";
        PlanSlice? slice = new PlanSlicePlanner().CreateNext(Shared + First + example + Second, []);

        Assert.IsNotNull(slice);
        StringAssert.Contains(slice.Prompt, example.TrimEnd());
        Assert.IsFalse(slice.Prompt.Contains("Update Consumer.cs.", StringComparison.Ordinal));
    }

    [TestMethod]
    public void UnclosedFenceAndUnstructuredPlanAreRejected()
    {
        Assert.ThrowsExactly<ArgumentException>(() =>
            new PlanSlicePlanner().CreateNext(Shared + First + "~~~\nexample", []));
        Assert.ThrowsExactly<ArgumentException>(() =>
            new PlanSlicePlanner().CreateNext("Refactor the entire solution.", []));
    }

    [TestMethod]
    public void CandidateCannotExceedPreflightCharacterLimit()
    {
        string plan = Shared + First;
        plan += new string('x', 64_000 - plan.Length);

        Assert.ThrowsExactly<ArgumentException>(() => new PlanSlicePlanner().CreateNext(plan, []));
    }

    [TestMethod]
    public async Task CliWritesOnlyCandidateToStandardOutputAndDoesNotChangeSource()
    {
        string path = Path.GetTempFileName();
        try
        {
            string plan = Shared + First + Second + Third;
            await File.WriteAllTextAsync(path, plan, TestContext.CancellationToken);
            using var output = new StringWriter();
            using var diagnostics = new StringWriter();

            int status = await PlanSliceCommand.RunAsync(["slice", path, "--completed", "M1"], output,
                diagnostics, TestContext.CancellationToken);

            Assert.AreEqual(0, status);
            StringAssert.Contains(output.ToString(), "## M2 - Integrate");
            StringAssert.Contains(diagnostics.ToString(), "not token or credit savings");
            Assert.IsFalse(output.ToString().Contains("Candidate M2:", StringComparison.Ordinal));
            Assert.AreEqual(plan, await File.ReadAllTextAsync(path, TestContext.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestMethod]
    public async Task CliInvalidPlanDoesNotEmitPartialPacket()
    {
        string path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, Shared + "## M1 - First\nDepends on: M9\n", TestContext.CancellationToken);
            using var output = new StringWriter();
            using var diagnostics = new StringWriter();

            int status = await PlanSliceCommand.RunAsync(["slice", path], output, diagnostics, TestContext.CancellationToken);

            Assert.AreEqual(1, status);
            Assert.AreEqual(string.Empty, output.ToString());
            StringAssert.Contains(diagnostics.ToString(), "Unknown or self dependency");
        }
        finally
        {
            File.Delete(path);
        }
    }
}
