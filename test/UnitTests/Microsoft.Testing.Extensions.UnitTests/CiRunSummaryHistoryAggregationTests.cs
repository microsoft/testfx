// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias ghactions;

using System.Text.Json.Nodes;

using Microsoft.Testing.Extensions.AzureDevOpsReport;
using Microsoft.Testing.Platform.Extensions.ArtifactPostProcessing;

using GitHubCiRunSummaryAggregation = ghactions::Microsoft.Testing.Extensions.CiRunSummaryAggregation;
using GitHubCiRunSummaryModule = ghactions::Microsoft.Testing.Extensions.CiRunSummaryModule;
using GitHubSummaryPostProcessor = ghactions::Microsoft.Testing.Extensions.GitHubActionsReport.GitHubActionsSummaryArtifactPostProcessor;

namespace Microsoft.Testing.Extensions.UnitTests;

#pragma warning disable TPEXP // Artifact post-processing is experimental.

[TestClass]
public sealed class CiRunSummaryHistoryAggregationTests : IDisposable
{
    private const string AzureDevOps = AzureDevOpsSummaryArtifactPostProcessor.Provider;
    private const string GitHubActions = GitHubSummaryPostProcessor.Provider;
    private const string HistoryPath = "run-history.json";

    // The per-test deployment path leaves too little room for the atomic write suffix on .NET Framework.
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"ci-history-{Guid.NewGuid():N}");

    [TestMethod]
    [DataRow(AzureDevOps, 1)]
    [DataRow(AzureDevOps, 90)]
    [DataRow(GitHubActions, 1)]
    [DataRow(GitHubActions, 90)]
    public async Task ReadAndAggregate_ValidHistoryPreservesEntriesAndWindowAsync(string provider, int window)
    {
        InputArtifact input = await WriteHistoryFragmentAsync(provider, window);
        var context = new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None);
        (string TestId, string Outcome, int HistoryWindowInDays, double P95DurationMilliseconds, double P99DurationMilliseconds)[] expected =
        [
            ("pass-id", "passed", 90, 10d, 20d),
            ("fail-id", "failed", 30, 12d, 12d),
            ("skip-id", "skipped", 0, 0d, 0d),
        ];

        if (provider == GitHubActions)
        {
            GitHubCiRunSummaryModule module = Assert.ContainsSingle(GitHubCiRunSummaryAggregation.ReadAndAggregate([input], provider, context).Modules);
            Assert.AreEqual(HistoryPath, module.GitHubActionsHistoryPath);
            Assert.AreEqual(window, module.GitHubActionsHistoryWindowInDays);
            Assert.AreSequenceEqual(expected, module.HistoryTests.Select(test =>
                (test.TestId, test.Outcome, test.HistoryWindowInDays, test.P95DurationMilliseconds, test.P99DurationMilliseconds)).ToArray());
        }
        else
        {
            CiRunSummaryModule module = Assert.ContainsSingle(CiRunSummaryAggregation.ReadAndAggregate([input], provider, context).Modules);
            Assert.AreEqual(HistoryPath, module.GitHubActionsHistoryPath);
            Assert.AreEqual(window, module.GitHubActionsHistoryWindowInDays);
            Assert.AreSequenceEqual(expected, module.HistoryTests.Select(test =>
                (test.TestId, test.Outcome, test.HistoryWindowInDays, test.P95DurationMilliseconds, test.P99DurationMilliseconds)).ToArray());
        }
    }

    [TestMethod]
    [DataRow("historyTests", "[null]")]
    [DataRow("testId", "\" \"")]
    [DataRow("displayName", "\" \"")]
    [DataRow("fullyQualifiedName", "\" \"")]
    [DataRow("outcome", "\"Passed\"")]
    [DataRow("durationTicks", "-1")]
    [DataRow("historicalPassCount", "-1")]
    [DataRow("historicalFailCount", "-1")]
    [DataRow("historyWindowInDays", "-1")]
    [DataRow("historyWindowInDays", "91")]
    [DataRow("durationSampleCount", "-1")]
    [DataRow("p95DurationMilliseconds", "-1")]
    [DataRow("p99DurationMilliseconds", "9")]
    [DataRow("gitHubActionsHistoryPath", "\" \"")]
    [DataRow("gitHubActionsHistoryWindowInDays", "0")]
    [DataRow("gitHubActionsHistoryWindowInDays", "91")]
    public async Task ReadAndAggregate_InvalidHistoryMetadataRejectsModuleAsync(string field, string jsonValue)
    {
        foreach (string provider in new[] { AzureDevOps, GitHubActions })
        {
            InputArtifact input = await WriteHistoryFragmentAsync(provider, window: 30);
            JsonObject fragment = JsonNode.Parse(File.ReadAllText(input.Path))!.AsObject();
            JsonNode module = fragment["module"]!;
            JsonNode target = field is "historyTests" or "gitHubActionsHistoryPath" or "gitHubActionsHistoryWindowInDays"
                ? module
                : module["historyTests"]![0]!;
            Assert.IsTrue(target.AsObject().ContainsKey(field), $"The fixture must already contain '{field}'.");
            target[field] = JsonNode.Parse(jsonValue);
            File.WriteAllText(input.Path, fragment.ToJsonString());

            var context = new ArtifactPostProcessingContext(ArtifactPostProcessingTruncationReason.None);
            FormatException error = provider == GitHubActions
                ? Assert.ThrowsExactly<FormatException>(() => GitHubCiRunSummaryAggregation.ReadAndAggregate([input], provider, context))
                : Assert.ThrowsExactly<FormatException>(() => CiRunSummaryAggregation.ReadAndAggregate([input], provider, context));
            Assert.AreEqual($"Invalid CI summary module in '{input.Path}'.", error.Message);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private async Task<InputArtifact> WriteHistoryFragmentAsync(string provider, int window)
    {
        var module = new CiRunSummaryModule
        {
            AssemblyName = "Tests",
            ModulePath = Path.Combine(_directory, "Tests.dll"),
            TargetFramework = "net10.0",
            Architecture = "x64",
            SessionUid = "session",
            AttemptNumber = 1,
            TotalTests = 3,
            PassedTests = 1,
            FailedTests = 1,
            SkippedTests = 1,
            GitHubActionsHistoryPath = HistoryPath,
            GitHubActionsHistoryWindowInDays = window,
            HistoryTests =
            [
                new()
                {
                    TestId = "pass-id", DisplayName = "Pass", FullyQualifiedName = "Tests.Pass", Outcome = "passed",
                    DurationTicks = 15 * TimeSpan.TicksPerMillisecond, HistoryWindowInDays = 90,
                    HistoricalPassCount = 2, HistoricalFailCount = 1, DurationSampleCount = 2,
                    P95DurationMilliseconds = 10, P99DurationMilliseconds = 20,
                },
                new()
                {
                    TestId = "fail-id", DisplayName = "Fail", FullyQualifiedName = "Tests.Fail", Outcome = "failed",
                    DurationTicks = 12 * TimeSpan.TicksPerMillisecond, HistoryWindowInDays = 30,
                    HistoricalFailCount = 1, DurationSampleCount = 1, P95DurationMilliseconds = 12, P99DurationMilliseconds = 12,
                },
                new() { TestId = "skip-id", DisplayName = "Skip", FullyQualifiedName = "Tests.Skip", Outcome = "skipped" },
            ],
        };
        string path = await CiRunSummaryAggregation.WriteFragmentAsync(_directory, provider, provider, module);
        string kind = provider == GitHubActions ? GitHubSummaryPostProcessor.FragmentArtifactKind : AzureDevOpsSummaryArtifactPostProcessor.FragmentArtifactKind;
        return new InputArtifact(path, kind, module.ModulePath, module.TargetFramework, module.Architecture, executionId: null);
    }
}
