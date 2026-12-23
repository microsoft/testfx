// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Globalization;
using System.Text.Json;

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;
using Microsoft.Testing.Platform.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

[TestClass]
public sealed class ReproductionTests : AcceptanceTestBase<ReproductionTests.TestAssetFixture>
{
    [TestMethod]
    public async Task FailingRun_WritesOneRecipeWithTheExecutionOrderAndPrintsTheReplayCommand()
    {
        string resultsDirectory = CreateResultsDirectory();

        TestHostResult result = await ExecuteAsync($"--results-directory \"{resultsDirectory}\"");

        result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        string recipePath = Directory.GetFiles(resultsDirectory, "*.repro.json").Single();
        result.AssertOutputContains($"1 failed test(s) recorded in reproduction recipe '{recipePath}'.");

        using var recipe = JsonDocument.Parse(File.ReadAllText(recipePath));
        JsonElement root = recipe.RootElement;
        Assert.AreEqual("microsoft.testing.reproduction.recipe", root.GetProperty("kind").GetString());
        Assert.AreEqual(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.AreEqual(TestAssetFixture.ProjectName + ".dll", root.GetProperty("moduleName").GetString());
        Assert.IsFalse(root.GetProperty("concurrent").GetBoolean());
        Assert.AreSequenceEqual(
            new (string?, string?)[]
            {
                ("A_Innocent", "passed"),
                ("C_Polluter", "passed"),
                ("E_Victim", "failed"),
                ("Z_Clean", "passed"),
            },
            root.GetProperty("tests").EnumerateArray()
                .Select(test => (test.GetProperty("displayName").GetString(), test.GetProperty("outcome").GetString()))
                .Where(test => !test.Item1!.StartsWith("Rows", StringComparison.Ordinal))
                .ToArray());
        Assert.AreSequenceEqual(new[] { GetUid(recipePath, "E_Victim") }, root.GetProperty("failedUids").EnumerateArray().Select(uid => uid.GetString()).ToArray());
    }

    [TestMethod]
    public async Task PassingRun_WritesNoRecipe()
    {
        string resultsDirectory = CreateResultsDirectory();

        TestHostResult result = await ExecuteAsync(
            $"--results-directory \"{resultsDirectory}\"",
            new Dictionary<string, string?> { ["REPRO_ASSET_NO_POLLUTION"] = "1" });

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContains("failed: 0");
        Assert.IsEmpty(Directory.GetFiles(resultsDirectory, "*.repro.json", SearchOption.AllDirectories));
        result.AssertOutputDoesNotContain("reproduction recipe");
    }

    [TestMethod]
    public async Task Repro_ReplaysTheRecordedFailure()
    {
        string recipePath = await RecordFailingRunAsync();

        TestHostResult result = await ExecuteAsync($"--repro \"{recipePath}\" --results-directory \"{CreateResultsDirectory()}\"");

        result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        result.AssertOutputContains($"Reproduced: 'E_Victim' failed again after the 2 test(s) that preceded it in the recording.");
    }

    [TestMethod]
    public async Task Repro_WhenTheFailureDoesNotReproduce_ReportsItAndSucceeds()
    {
        string recipePath = await RecordFailingRunAsync();

        TestHostResult result = await ExecuteAsync(
            $"--repro \"{recipePath}\" --results-directory \"{CreateResultsDirectory()}\"",
            new Dictionary<string, string?> { ["REPRO_ASSET_NO_POLLUTION"] = "1" });

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContains($"Not reproduced: 'E_Victim' passed after the 2 test(s) that preceded it in the recording.");
    }

    [TestMethod]
    public async Task FindPolluter_FindsThePollutingTestAndWritesAMinimalRecipe()
    {
        string recipePath = await RecordFailingRunAsync();
        string resultsDirectory = CreateResultsDirectory();

        TestHostResult result = await ExecuteAsync($"--repro \"{recipePath}\" --find-polluter --results-directory \"{resultsDirectory}\"");

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContains("Polluter found: 'E_Victim' fails after 'C_Polluter'. The pair failed in 2 of 2 runs, and 'E_Victim' passed alone in 2 of 2 runs.");
        result.AssertOutputContains("The search launched 7 test host process(es).");
        string minimalRecipePath = Directory.GetFiles(resultsDirectory, "minimal.repro.json", SearchOption.AllDirectories).Single();
        result.AssertOutputContains($"Minimal two-test reproduction recipe written to '{minimalRecipePath}'.");

        using var minimalRecipe = JsonDocument.Parse(File.ReadAllText(minimalRecipePath));
        Assert.AreSequenceEqual(
            new[] { "C_Polluter", "E_Victim" },
            minimalRecipe.RootElement.GetProperty("tests").EnumerateArray().Select(test => test.GetProperty("displayName").GetString()).ToArray());

        // The minimal recipe is itself replayable.
        TestHostResult replay = await ExecuteAsync($"--repro \"{minimalRecipePath}\" --results-directory \"{CreateResultsDirectory()}\"");
        replay.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        replay.AssertOutputContains($"Reproduced: 'E_Victim' failed again after the 1 test(s) that preceded it in the recording.");
    }

    [TestMethod]
    public async Task FindPolluter_WhenTheRunBudgetIsExhausted_StopsWithTheDeadlineExitCode()
    {
        string recipePath = await RecordFailingRunAsync();

        TestHostResult result = await ExecuteAsync($"--repro \"{recipePath}\" --find-polluter --repro-max-runs 1 --results-directory \"{CreateResultsDirectory()}\"");

        result.AssertExitCodeIs(ExitCode.TestExecutionStoppedAtDeadline);
        result.AssertOutputContains("The limit of 1 test host process(es) was reached before a verdict.");
    }

    [TestMethod]
    public async Task Repro_WithAnInvalidRecipe_FailsWithInvalidCommandLine()
    {
        string resultsDirectory = CreateResultsDirectory();
        string recipePath = Path.Combine(resultsDirectory, "broken.repro.json");
        File.WriteAllText(recipePath, "{ \"kind\": \"recipe\", \"schemaVersion\": 99 }");

        TestHostResult result = await ExecuteAsync($"--repro \"{recipePath}\" --results-directory \"{resultsDirectory}\"");

        result.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        result.AssertOutputContains($"Reproduction recipe '{recipePath}' cannot be used:");
    }

    [TestMethod]
    public async Task Repro_WithATestFilter_IsRejected()
    {
        TestHostResult result = await ExecuteAsync("--repro missing.repro.json --filter-uid SomeTest");

        result.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        result.AssertOutputContains("Option '--repro' cannot be combined with option '--filter-uid'.");
    }

    [TestMethod]
    public async Task RetriedRun_WritesOneRecipePerAttempt()
    {
        string resultsDirectory = CreateResultsDirectory();

        TestHostResult result = await ExecuteAsync(
            $"--retry-failed-tests 1 --results-directory \"{resultsDirectory}\"",
            new Dictionary<string, string?> { ["REPRO_ASSET_VICTIM_ALWAYS_FAILS"] = "1" });

        result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        // Each attempt is a separate test host process that writes its own recipe under Retries/<id>/<attempt>/.
        string[] recipePaths = [.. Directory.GetFiles(Path.Combine(resultsDirectory, "Retries"), "*.repro.json", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)];
        Assert.HasCount(2, recipePaths, string.Join(Environment.NewLine, recipePaths));

        // Retry also publishes the final attempt's artifacts at the root of the results directory.
        string finalRecipePath = Directory.GetFiles(resultsDirectory, "*.repro.json").Single();
        Assert.AreEqual(File.ReadAllText(recipePaths[1]), File.ReadAllText(finalRecipePath));

        int[] processIds = [.. recipePaths.Select(GetProcessId)];
        Assert.AreNotEqual(processIds[0], processIds[1]);

        // The retry attempt only reruns the failed test, so its recipe only contains that test.
        string[][] recordedNames = [.. recipePaths.Select(GetPollutionTestNames).OrderBy(names => names.Length)];
        Assert.AreSequenceEqual(new[] { "E_Victim" }, recordedNames[0]);
        Assert.AreSequenceEqual(new[] { "A_Innocent", "C_Polluter", "E_Victim", "Z_Clean" }, recordedNames[1]);
    }

    [TestMethod]
    public async Task RandomizedRun_RecordsTheActualOrderAndReplaysItInsteadOfTheShuffle()
    {
        // Find a seed whose shuffle places the polluter before the victim and differs from the declared order.
        for (int seed = 1; seed <= 20; seed++)
        {
            string resultsDirectory = CreateResultsDirectory();
            string settingsPath = Path.Combine(resultsDirectory, "random.runsettings");
            File.WriteAllText(settingsPath, $"<RunSettings><MSTest><RandomizeTestOrder>true</RandomizeTestOrder><RandomTestOrderSeed>{seed.ToString(CultureInfo.InvariantCulture)}</RandomTestOrderSeed></MSTest></RunSettings>");
            TestHostResult result = await ExecuteAsync($"--settings \"{settingsPath}\" --results-directory \"{resultsDirectory}\"");
            string[] recipePaths = Directory.GetFiles(resultsDirectory, "*.repro.json");
            if (recipePaths.Length == 0)
            {
                result.AssertExitCodeIs(ExitCode.Success);
                continue;
            }

            result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
            using var recipe = JsonDocument.Parse(File.ReadAllText(recipePaths[0]));
            string[] recordedNames = [.. recipe.RootElement.GetProperty("tests").EnumerateArray().Select(test => test.GetProperty("displayName").GetString()!)];
            if (GetPollutionTestNames(recipePaths[0]).SequenceEqual(["A_Innocent", "C_Polluter", "E_Victim", "Z_Clean"]))
            {
                continue;
            }

            int victimIndex = Array.IndexOf(recordedNames, "E_Victim");
            Assert.IsLessThan(victimIndex, Array.IndexOf(recordedNames, "C_Polluter"));

            // The replay keeps the shuffle settings but must follow the recorded order.
            TestHostResult replay = await ExecuteAsync($"--repro \"{recipePaths[0]}\" --settings \"{settingsPath}\" --results-directory \"{CreateResultsDirectory()}\"");
            replay.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
            replay.AssertOutputContains($"Reproduced: 'E_Victim' failed again after the {victimIndex} test(s) that preceded it in the recording.");
            return;
        }

        Assert.Fail("No seed between 1 and 20 produced a failing shuffled order.");
    }

    [TestMethod]
    public async Task FoldedDataRows_FailingRowFollowedByPassingRow_IsRecordedAndReplayedAsAFailure()
    {
        string resultsDirectory = CreateResultsDirectory();
        var environment = new Dictionary<string, string?> { ["REPRO_ASSET_NO_POLLUTION"] = "1", ["REPRO_ASSET_ROW_FAILS"] = "1" };

        TestHostResult result = await ExecuteAsync($"--results-directory \"{resultsDirectory}\"", environment);

        result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        string recipePath = Directory.GetFiles(resultsDirectory, "*.repro.json").Single();
        using var recipe = JsonDocument.Parse(File.ReadAllText(recipePath));
        JsonElement rows = recipe.RootElement.GetProperty("tests").EnumerateArray()
            .Single(test => test.GetProperty("displayName").GetString()!.StartsWith("Rows", StringComparison.Ordinal));
        Assert.AreEqual("failed", rows.GetProperty("outcome").GetString());
        Assert.AreSequenceEqual(
            new[] { rows.GetProperty("uid").GetString() },
            recipe.RootElement.GetProperty("failedUids").EnumerateArray().Select(uid => uid.GetString()).ToArray());

        TestHostResult replay = await ExecuteAsync($"--repro \"{recipePath}\" --results-directory \"{CreateResultsDirectory()}\"", environment);
        replay.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        replay.AssertOutputContains($"Reproduced: '{rows.GetProperty("displayName").GetString()}' failed again after the 4 test(s) that preceded it in the recording.");

        // Once fixed, every row passes and the test is reported under the same identity, so the replay reports a fix
        // instead of rejecting the run as a different selection.
        TestHostResult fixedReplay = await ExecuteAsync(
            $"--repro \"{recipePath}\" --results-directory \"{CreateResultsDirectory()}\"",
            new Dictionary<string, string?> { ["REPRO_ASSET_NO_POLLUTION"] = "1" });
        fixedReplay.AssertExitCodeIs(ExitCode.Success);
        fixedReplay.AssertOutputContains($"Not reproduced: '{rows.GetProperty("displayName").GetString()}' passed");
    }

    [TestMethod]
    public async Task FindPolluter_WhenThePolluterAlsoFails_TheMinimalRecipeReplaysTheVictim()
    {
        var environment = new Dictionary<string, string?> { ["REPRO_ASSET_POLLUTER_FAILS"] = "1" };
        string resultsDirectory = CreateResultsDirectory();
        TestHostResult recording = await ExecuteAsync($"--results-directory \"{resultsDirectory}\"", environment);
        recording.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        string recipePath = Directory.GetFiles(resultsDirectory, "*.repro.json").Single();
        string searchDirectory = CreateResultsDirectory();

        TestHostResult search = await ExecuteAsync(
            $"--repro \"{recipePath}\" --repro-test {GetUid(recipePath, "E_Victim")} --find-polluter --results-directory \"{searchDirectory}\"",
            environment);

        search.AssertExitCodeIs(ExitCode.Success);
        search.AssertOutputContains("Polluter found: 'E_Victim' fails after 'C_Polluter'.");
        string minimalRecipePath = Directory.GetFiles(searchDirectory, "minimal.repro.json", SearchOption.AllDirectories).Single();

        // Both tests failed, and the polluter comes first; the default replay must still target the victim.
        TestHostResult replay = await ExecuteAsync($"--repro \"{minimalRecipePath}\" --results-directory \"{CreateResultsDirectory()}\"", environment);
        replay.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        replay.AssertOutputContains("Reproduced: 'E_Victim' failed again after the 1 test(s) that preceded it in the recording.");
    }

    [TestMethod]
    public async Task ParallelRun_IsRecordedAsConcurrentAndReplayedSerially()
    {
        string resultsDirectory = CreateResultsDirectory();
        string settingsPath = Path.Combine(resultsDirectory, "parallel.runsettings");
        File.WriteAllText(settingsPath, "<RunSettings><MSTest><Parallelize><Workers>4</Workers><Scope>MethodLevel</Scope></Parallelize></MSTest></RunSettings>");
        var environment = new Dictionary<string, string?> { ["REPRO_ASSET_VICTIM_ALWAYS_FAILS"] = "1", ["REPRO_ASSET_PAUSE"] = "1" };

        TestHostResult result = await ExecuteAsync($"--settings \"{settingsPath}\" --results-directory \"{resultsDirectory}\"", environment);

        result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        string recipePath = Directory.GetFiles(resultsDirectory, "*.repro.json").Single();
        using (var recipe = JsonDocument.Parse(File.ReadAllText(recipePath)))
        {
            Assert.IsTrue(recipe.RootElement.GetProperty("concurrent").GetBoolean());
        }

        // The replay forwards the parallel settings, but ordered execution must still run the tests one at a time;
        // the orchestrator rejects a replay host whose tests overlapped.
        TestHostResult replay = await ExecuteAsync($"--repro \"{recipePath}\" --settings \"{settingsPath}\" --results-directory \"{CreateResultsDirectory()}\"", environment);
        replay.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        replay.AssertOutputContains("Tests ran concurrently in the recorded run. The replay runs them serially, so timing-dependent interactions might not reproduce.");
        replay.AssertOutputContains("Reproduced: 'E_Victim' failed again after the ");
    }

    private static string[] GetPollutionTestNames(string recipePath)
        => [.. GetDisplayNames(recipePath).Where(name => !name.StartsWith("Rows", StringComparison.Ordinal))];

    private static int GetProcessId(string recipePath)
    {
        using var recipe = JsonDocument.Parse(File.ReadAllText(recipePath));
        return recipe.RootElement.GetProperty("processId").GetInt32();
    }

    private static string[] GetDisplayNames(string recipePath)
    {
        using var recipe = JsonDocument.Parse(File.ReadAllText(recipePath));
        return [.. recipe.RootElement.GetProperty("tests").EnumerateArray().Select(test => test.GetProperty("displayName").GetString()!)];
    }

    private static string GetUid(string recipePath, string displayName)
    {
        using var recipe = JsonDocument.Parse(File.ReadAllText(recipePath));
        return recipe.RootElement.GetProperty("tests").EnumerateArray()
            .Single(test => test.GetProperty("displayName").GetString() == displayName)
            .GetProperty("uid").GetString()!;
    }

    private async Task<string> RecordFailingRunAsync()
    {
        string resultsDirectory = CreateResultsDirectory();
        TestHostResult result = await ExecuteAsync($"--results-directory \"{resultsDirectory}\"");
        result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        return Directory.GetFiles(resultsDirectory, "*.repro.json").Single();
    }

    private string CreateResultsDirectory()
    {
        string path = Path.Combine(AssetFixture.ProjectPath, "Results", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public TestContext TestContext { get; set; } = null!;

    private Task<TestHostResult> ExecuteAsync(string command, Dictionary<string, string?>? environmentVariables = null)
        => TestHost.LocateFrom(AssetFixture.ProjectPath, TestAssetFixture.ProjectName, TargetFrameworks.NetCurrent)
            .ExecuteAsync(command, environmentVariables is null ? null : new(environmentVariables), cancellationToken: TestContext.CancellationToken);

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        public const string ProjectName = "ReproductionAsset";

        public string ProjectPath => GetAssetPath(ProjectName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (ProjectName, ProjectName,
            SourceCode
                .PatchTargetFrameworks(TargetFrameworks.NetCurrent)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion));

        private const string SourceCode = """
#file ReproductionAsset.csproj
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
    <LangVersion>latest</LangVersion>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="MSTest" Version="$MSTestVersion$" />
    <PackageReference Include="Microsoft.Testing.Extensions.Reproduction" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="Microsoft.Testing.Extensions.Retry" Version="$MicrosoftTestingPlatformVersion$" />
  </ItemGroup>
</Project>

#file PollutionTests.cs
using System;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ReproductionAsset;

[TestClass]
public sealed class PollutionTests
{
    private static bool s_polluted;

    [TestMethod]
    public void A_Innocent() => Pause();

    [TestMethod]
    public void C_Polluter()
    {
        Pause();
        s_polluted = Environment.GetEnvironmentVariable("REPRO_ASSET_NO_POLLUTION") is null;
        Assert.IsNull(Environment.GetEnvironmentVariable("REPRO_ASSET_POLLUTER_FAILS"), "The polluter fails after changing shared state.");
    }

    [TestMethod]
    public void E_Victim()
    {
        Pause();
        Assert.IsFalse(s_polluted || Environment.GetEnvironmentVariable("REPRO_ASSET_VICTIM_ALWAYS_FAILS") is not null, "Polluter changed shared state.");
    }

    [TestMethod]
    public void Z_Clean() => Pause();

    // Makes concurrent tests overlap reliably when the run is parallelized.
    private static void Pause()
    {
        if (Environment.GetEnvironmentVariable("REPRO_ASSET_PAUSE") is not null)
        {
            Thread.Sleep(500);
        }
    }
}

[TestClass]
public sealed class RowTests
{
    // Folded rows report several results under one test UID.
    [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Fold)]
    [DataRow(1)]
    [DataRow(2)]
    public void Rows(int row) => Assert.IsFalse(row == 1 && Environment.GetEnvironmentVariable("REPRO_ASSET_ROW_FAILS") is not null, "First row fails.");
}
""";
    }
}
