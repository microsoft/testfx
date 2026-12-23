// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Reproduction;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class ReproductionSearchTests
{
    [TestMethod]
    public async Task FindPolluter_SinglePolluter_IsolatesItWithInterleavedControls()
    {
        ReproductionRecipe recipe = CreateRecipe(8);
        var host = new FakeHost(selection => FailsAfter(selection, "T5"));

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.PolluterFound, result.Verdict);
        Assert.AreEqual(0, result.ExitCode);
        Assert.AreEqual("T5", result.Polluter!.Uid);

        // Alone, executed prefix, bisection of 8 candidates (left halves: T0-T3 passes, T4-T7 fails; T4-T5 then T5),
        // then pair, alone and pair controls.
        string[][] expectedSelections =
        [
            ["TARGET"],
            ["T0", "T1", "T2", "T3", "T4", "T5", "T6", "T7", "TARGET"],
            ["T0", "T1", "T2", "T3", "TARGET"],
            ["T4", "T5", "T6", "T7", "TARGET"],
            ["T4", "T5", "TARGET"],
            ["T4", "TARGET"],
            ["T5", "TARGET"],
            ["T5", "TARGET"],
            ["TARGET"],
            ["T5", "TARGET"],
        ];
        Assert.HasCount(expectedSelections.Length, host.Selections);
        for (int i = 0; i < expectedSelections.Length; i++)
        {
            Assert.AreSequenceEqual(expectedSelections[i], host.Selections[i]);
        }
    }

    [TestMethod]
    public async Task FindPolluter_TargetFailsAlone_IsInconclusiveAfterOneRun()
    {
        ReproductionRecipe recipe = CreateRecipe(4);
        var host = new FakeHost(_ => true);

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.Inconclusive, result.Verdict);
        Assert.AreEqual(1, result.ExitCode);
        Assert.HasCount(1, host.Selections);
    }

    [TestMethod]
    public async Task FindPolluter_PrefixDoesNotReproduce_IsInconclusive()
    {
        ReproductionRecipe recipe = CreateRecipe(4);
        var host = new FakeHost(_ => false);

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.Inconclusive, result.Verdict);
        Assert.HasCount(2, host.Selections);
    }

    [TestMethod]
    public async Task FindPolluter_TwoTestsRequiredTogether_ReportsNoSingleCandidate()
    {
        ReproductionRecipe recipe = CreateRecipe(4);
        var host = new FakeHost(selection => selection.Contains("T0") && selection.Contains("T3"));

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.Inconclusive, result.Verdict);
        Assert.IsNull(result.Polluter);
        Assert.HasCount(4, host.Selections);
    }

    [TestMethod]
    public async Task FindPolluter_SecondPairControlPasses_DoesNotReportPolluter()
    {
        ReproductionRecipe recipe = CreateRecipe(2);
        int pairRuns = 0;
        var host = new FakeHost(selection => FailsAfter(selection, "T0") && !(selection.Length == 2 && ++pairRuns == 3));

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.Inconclusive, result.Verdict);
        Assert.IsNull(result.Polluter);
    }

    [TestMethod]
    public async Task FindPolluter_CandidateEndsDifferentlyInPair_IsInconclusive()
    {
        ReproductionRecipe recipe = CreateRecipe(2);
        var host = new FakeHost(selection => FailsAfter(selection, "T0"))
        {
            PrefixOutcome = (uid, selection) => selection.Length == 2 ? ReproductionOutcomes.Failed : ReproductionOutcomes.Passed,
        };

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.Inconclusive, result.Verdict);
        Assert.IsNull(result.Polluter);
    }

    [TestMethod]
    public async Task FindPolluter_SkippedPrefixTestCanBeThePolluter()
    {
        // A test can change shared state and then report skipped (for example with Assert.Inconclusive).
        ReproductionRecipe recipe = CreateRecipe(3);
        recipe.Tests![0].Outcome = ReproductionOutcomes.Skipped;
        recipe.Tests[1].Outcome = ReproductionOutcomes.Skipped;
        var host = new FakeHost(selection => FailsAfter(selection, "T1"))
        {
            PrefixOutcome = (uid, _) => uid is "T0" or "T1" ? ReproductionOutcomes.Skipped : ReproductionOutcomes.Passed,
        };

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.PolluterFound, result.Verdict);
        Assert.AreEqual("T1", result.Polluter!.Uid);
        Assert.AreSequenceEqual(["T0", "T1", "T2", "TARGET"], host.Selections[1]);
    }

    [TestMethod]
    public async Task FindPolluter_PrefixSkippedDifferentlyThanRecorded_IsInconclusive()
    {
        ReproductionRecipe recipe = CreateRecipe(2);
        var host = new FakeHost(selection => FailsAfter(selection, "T0"))
        {
            PrefixOutcome = (_, _) => ReproductionOutcomes.Skipped,
        };

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.Inconclusive, result.Verdict);
        Assert.HasCount(2, host.Selections);
    }

    [TestMethod]
    public async Task FindPolluter_HostRunsDifferentOrder_IsInfrastructureFailure()
    {
        ReproductionRecipe recipe = CreateRecipe(2);
        var host = new FakeHost(selection => FailsAfter(selection, "T0")) { Reverse = true };

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.InfrastructureFailure, result.Verdict);
        Assert.AreEqual(1, result.ExitCode);
    }

    [TestMethod]
    public async Task FindPolluter_ExitCodeDoesNotMatchOutcomes_IsInfrastructureFailure()
    {
        ReproductionRecipe recipe = CreateRecipe(2);
        var host = new FakeHost(_ => false) { ExitCodeOverride = 2 };

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.InfrastructureFailure, result.Verdict);
    }

    [TestMethod]
    public async Task FindPolluter_RunBudgetExhausted_StopsWithDeadlineExitCode()
    {
        ReproductionRecipe recipe = CreateRecipe(8);
        var host = new FakeHost(selection => FailsAfter(selection, "T5"));

        ReproductionResult result = await CreateSearch(recipe, host, maxRuns: 3).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.BudgetExhausted, result.Verdict);
        Assert.AreEqual(15, result.ExitCode);
        Assert.HasCount(3, host.Selections);
    }

    [TestMethod]
    public async Task FindPolluter_TargetSkippedInProbe_IsInconclusive()
    {
        ReproductionRecipe recipe = CreateRecipe(2);
        var host = new FakeHost(_ => false) { TargetOutcome = ReproductionOutcomes.Skipped };

        ReproductionResult result = await CreateSearch(recipe, host).FindPolluterAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.Inconclusive, result.Verdict);
    }

    [TestMethod]
    public async Task Replay_TargetFailsAgain_ReturnsFailedExitCodeAndReportsDivergence()
    {
        ReproductionRecipe recipe = CreateRecipe(3);
        var host = new FakeHost(selection => FailsAfter(selection, "T1"))
        {
            PrefixOutcome = (uid, _) => uid == "T2" ? ReproductionOutcomes.Failed : ReproductionOutcomes.Passed,
        };

        ReproductionResult result = await CreateSearch(recipe, host).ReplayAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.Reproduced, result.Verdict);
        Assert.AreEqual(2, result.ExitCode);
        Assert.HasCount(1, result.Warnings);
        Assert.Contains("'Test T2' (passed -> failed)", result.Warnings[0]);
        Assert.AreSequenceEqual(["T0", "T1", "T2", "TARGET"], host.Selections.Single());
        Assert.IsTrue(host.ForwardedOutput.Single());
    }

    [TestMethod]
    public async Task Replay_TargetPasses_ReturnsSuccessExitCode()
    {
        ReproductionRecipe recipe = CreateRecipe(3);
        var host = new FakeHost(_ => false);

        ReproductionResult result = await CreateSearch(recipe, host).ReplayAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.NotReproduced, result.Verdict);
        Assert.AreEqual(0, result.ExitCode);
        Assert.IsEmpty(result.Warnings);
    }

    [TestMethod]
    public async Task Replay_ErrorTargetEndsInError_IsReproduced()
    {
        ReproductionRecipe recipe = CreateRecipe(1);
        recipe.Tests![1].Outcome = ReproductionOutcomes.Error;
        var host = new FakeHost(_ => true) { TargetOutcome = ReproductionOutcomes.Error };

        ReproductionResult result = await CreateSearch(recipe, host).ReplayAsync(CancellationToken.None);

        Assert.AreEqual(ReproductionVerdict.Reproduced, result.Verdict);
    }

    private static bool FailsAfter(string[] selection, string polluter)
        => selection.Contains(polluter);

    private static ReproductionSearch CreateSearch(ReproductionRecipe recipe, FakeHost host, int maxRuns = 64)
        => new(recipe, recipe.Tests!.Single(test => test.Uid == "TARGET"), maxRuns, host.RunAsync, _ => Task.CompletedTask);

    private static ReproductionRecipe CreateRecipe(int prefixCount)
    {
        List<ReproductionTest> tests =
        [
            .. Enumerable.Range(0, prefixCount).Select(i => CreateTest($"T{i}", ReproductionOutcomes.Passed)),
            CreateTest("TARGET", ReproductionOutcomes.Failed),
        ];

        return new ReproductionRecipe
        {
            Kind = ReproductionRecipe.RecipeKind,
            SchemaVersion = ReproductionRecipe.CurrentSchemaVersion,
            ModuleName = "Tests.dll",
            Concurrent = false,
            Tests = tests,
            FailedUids = ["TARGET"],
        };
    }

    private static ReproductionTest CreateTest(string uid, string outcome)
        => new() { Uid = uid, DisplayName = $"Test {uid}", Outcome = outcome };

    private sealed class FakeHost(Func<string[], bool> targetFails)
    {
        public List<string[]> Selections { get; } = [];

        public List<bool> ForwardedOutput { get; } = [];

        public Func<string, string[], string> PrefixOutcome { get; set; } = (_, _) => ReproductionOutcomes.Passed;

        public string? TargetOutcome { get; set; }

        public bool Reverse { get; set; }

        public int? ExitCodeOverride { get; set; }

        public Task<ReproductionProbeObservation> RunAsync(int run, IReadOnlyList<ReproductionTest> selection, bool forwardOutput, CancellationToken cancellationToken)
        {
            string[] uids = [.. selection.Select(test => test.Uid!)];
            Selections.Add(uids);
            ForwardedOutput.Add(forwardOutput);
            List<ReproductionTest> observed =
            [
                .. selection.Take(selection.Count - 1).Select(test => CreateObserved(test, PrefixOutcome(test.Uid!, uids))),
                CreateObserved(selection[selection.Count - 1], TargetOutcome ?? (targetFails(uids) ? ReproductionOutcomes.Failed : ReproductionOutcomes.Passed)),
            ];
            if (Reverse)
            {
                observed.Reverse();
            }

            int exitCode = ExitCodeOverride ?? (observed.Any(test => ReproductionRecipe.IsFailure(test.Outcome)) ? 2 : 0);
            return Task.FromResult(new ReproductionProbeObservation(exitCode, observed));
        }

        private static ReproductionTest CreateObserved(ReproductionTest test, string outcome)
            => new() { Uid = test.Uid, DisplayName = test.DisplayName, Outcome = outcome };
    }
}
