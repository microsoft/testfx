// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions.Reproduction;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestHost;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

[TestClass]
public sealed class ReproductionRecipeTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void WriteThenRead_ValidRecipe_RoundTrips()
    {
        string path = Path.Combine(CreateDirectory(), "recipe.json");
        CreateRecipe().Write(path);

        (ReproductionRecipe? recipe, string? error) = ReproductionRecipe.Read(path, ReproductionRecipe.RecipeKind);

        Assert.IsNull(error);
        Assert.AreSequenceEqual(new[] { "A", "B" }, recipe!.Tests!.Select(test => test.Uid).ToArray());
        Assert.AreSequenceEqual(new[] { "B" }, recipe.FailedUids!.ToArray());
        Assert.IsFalse(recipe.Concurrent!.Value);
        Assert.Contains("\"concurrent\": false", File.ReadAllText(path));
    }

    [TestMethod]
    public void Read_MissingConcurrentField_IsRejected()
    {
        string path = Path.Combine(CreateDirectory(), "recipe.json");
        CreateRecipe().Write(path);
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"concurrent\": false,", string.Empty));

        (ReproductionRecipe? recipe, string? error) = ReproductionRecipe.Read(path, ReproductionRecipe.RecipeKind);

        Assert.IsNull(recipe);
        Assert.AreEqual("a required field is missing.", error);
    }

    [TestMethod]
    public void Validate_FailedUidsDoNotMatchEntries_IsRejected()
    {
        ReproductionRecipe recipe = CreateRecipe();
        recipe.FailedUids = ["A"];

        Assert.AreEqual("the failed UIDs do not match the failed test entries.", recipe.Validate(ReproductionRecipe.RecipeKind));
    }

    [TestMethod]
    [DataRow("-option")]
    [DataRow("@file")]
    [DataRow("quote\"d")]
    [DataRow("line\nbreak")]
    public void Validate_UidThatCannotBePassedToAReplayHost_IsRejected(string uid)
    {
        ReproductionRecipe recipe = CreateRecipe();
        recipe.Tests![0].Uid = uid;

        Assert.AreEqual("a test entry is incomplete or invalid.", recipe.Validate(ReproductionRecipe.RecipeKind));
    }

    [TestMethod]
    public void Validate_RecipeWithoutFailure_IsRejectedButObservationIsAccepted()
    {
        ReproductionRecipe recipe = CreateRecipe();
        recipe.Tests![1].Outcome = ReproductionOutcomes.Passed;
        recipe.FailedUids = [];

        Assert.AreEqual("the recipe does not record any failure.", recipe.Validate(ReproductionRecipe.RecipeKind));
        recipe.Kind = ReproductionRecipe.ObservationKind;
        Assert.IsNull(recipe.Validate(ReproductionRecipe.ObservationKind));
    }

    [TestMethod]
    public void Validate_UnsupportedSchemaVersion_IsRejected()
    {
        ReproductionRecipe recipe = CreateRecipe();
        recipe.SchemaVersion = 2;

        Assert.AreEqual("schema version 2 is not supported; expected 1.", recipe.Validate(ReproductionRecipe.RecipeKind));
    }

    [TestMethod]
    public void Timeline_SerialRunWithInterruptedTest_RecordsOrderOutcomesAndNoConcurrency()
    {
        var timeline = new ReproductionTimeline();
        DateTimeOffset origin = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        timeline.Start(origin);
        IDataProducer producer = Mock.Of<IDataProducer>(p => p.Uid == "fw" && p.Version == "1.0");

        timeline.Record(producer, "B", "Second", null, origin.AddMilliseconds(1), null);
        timeline.Record(producer, "B", "Second", ReproductionOutcomes.Failed, origin.AddMilliseconds(50), new TimingInfo(origin.AddMilliseconds(10), origin.AddMilliseconds(20), TimeSpan.FromMilliseconds(10)));
        timeline.Record(producer, "A", "First", ReproductionOutcomes.Passed, origin.AddMilliseconds(60), new TimingInfo(origin.AddMilliseconds(25), origin.AddMilliseconds(30), TimeSpan.FromMilliseconds(5)));
        timeline.Record(producer, "C", "Third", null, origin.AddMilliseconds(70), null);

        ReproductionRecipe recipe = timeline.CreateRecipe(ReproductionRecipe.RecipeKind, "Tests.dll", null, 42);

        Assert.AreSequenceEqual(new[] { "B", "A", "C" }, recipe.Tests!.Select(test => test.Uid).ToArray());
        Assert.AreSequenceEqual(
            new[] { ReproductionOutcomes.Failed, ReproductionOutcomes.Passed, ReproductionOutcomes.Cancelled },
            recipe.Tests!.Select(test => test.Outcome).ToArray());
        Assert.AreEqual(10, recipe.Tests![0].StartMilliseconds);
        Assert.AreEqual(20, recipe.Tests![0].EndMilliseconds);
        Assert.AreSequenceEqual(new[] { "B" }, recipe.FailedUids!.ToArray());
        Assert.IsFalse(recipe.Concurrent!.Value);
        Assert.AreEqual("fw", recipe.FrameworkUid);
        Assert.IsNull(recipe.Validate(ReproductionRecipe.RecipeKind));
    }

    [TestMethod]
    public void Timeline_SeveralResultsForOneUid_KeepTheFailureAndSpanAllResults()
    {
        var timeline = new ReproductionTimeline();
        DateTimeOffset origin = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        timeline.Start(origin);
        IDataProducer producer = Mock.Of<IDataProducer>(p => p.Uid == "fw" && p.Version == "1.0");

        // Folded data rows: the first row fails, the second passes, both under the same UID.
        timeline.Record(producer, "A", "Rows (1)", ReproductionOutcomes.Failed, origin.AddMilliseconds(20), new TimingInfo(origin.AddMilliseconds(10), origin.AddMilliseconds(20), TimeSpan.FromMilliseconds(10)));
        timeline.Record(producer, "A", "Rows (2)", ReproductionOutcomes.Passed, origin.AddMilliseconds(40), new TimingInfo(origin.AddMilliseconds(25), origin.AddMilliseconds(40), TimeSpan.FromMilliseconds(15)));

        ReproductionRecipe recipe = timeline.CreateRecipe(ReproductionRecipe.RecipeKind, "Tests.dll", null, 42);

        ReproductionTest test = recipe.Tests!.Single();
        Assert.AreEqual(ReproductionOutcomes.Failed, test.Outcome);
        Assert.AreEqual("Rows (1)", test.DisplayName);
        Assert.AreEqual(10, test.StartMilliseconds);
        Assert.AreEqual(40, test.EndMilliseconds);
        Assert.AreSequenceEqual(new[] { "A" }, recipe.FailedUids!.ToArray());
    }

    [TestMethod]
    public void Timeline_LaterRowsDeliveredAfterTheNextTestStarted_KeepFrameworkTimingAndTheFirstName()
    {
        var timeline = new ReproductionTimeline();
        DateTimeOffset origin = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        timeline.Start(origin);
        IDataProducer producer = Mock.Of<IDataProducer>(p => p.Uid == "fw" && p.Version == "1.0");

        // The message bus is asynchronous: the second row of A reaches the recorder after B has already started.
        timeline.Record(producer, "A", "Rows (1)", ReproductionOutcomes.Passed, origin.AddMilliseconds(20), new TimingInfo(origin.AddMilliseconds(10), origin.AddMilliseconds(20), TimeSpan.FromMilliseconds(10)));
        timeline.Record(producer, "A", "Rows (2)", ReproductionOutcomes.Failed, origin.AddMilliseconds(90), new TimingInfo(origin.AddMilliseconds(25), origin.AddMilliseconds(30), TimeSpan.FromMilliseconds(5)));
        timeline.Record(producer, "B", "Next", ReproductionOutcomes.Passed, origin.AddMilliseconds(95), new TimingInfo(origin.AddMilliseconds(40), origin.AddMilliseconds(50), TimeSpan.FromMilliseconds(10)));

        ReproductionRecipe recipe = timeline.CreateRecipe(ReproductionRecipe.RecipeKind, "Tests.dll", null, 42);

        ReproductionTest rows = recipe.Tests![0];
        Assert.AreEqual(ReproductionOutcomes.Failed, rows.Outcome);
        Assert.AreEqual("Rows (1)", rows.DisplayName);
        Assert.AreEqual(30, rows.EndMilliseconds);
        Assert.IsFalse(recipe.Concurrent!.Value);
    }

    [TestMethod]
    public async Task Recorder_SupersededRetryAttempt_IsNotRecorded()
    {
        var timeline = new ReproductionTimeline();
        var services = new Microsoft.Testing.Platform.Services.ServiceProvider();
        services.AddService(Mock.Of<Microsoft.Testing.Platform.Helpers.IClock>(clock => clock.UtcNow == new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero)));
        services.AddService(CreateOptions());
        var recorder = new ReproductionRecorder(services, timeline);
        IDataProducer producer = Mock.Of<IDataProducer>(p => p.Uid == "fw" && p.Version == "1.0");

        await recorder.ConsumeAsync(producer, CreateUpdate(new FailedTestNodeStateProperty("first attempt"), new RetryAttemptProperty(1, isSuperseded: true)), CancellationToken.None);
        await recorder.ConsumeAsync(producer, CreateUpdate(PassedTestNodeStateProperty.CachedInstance, new RetryAttemptProperty(2, isSuperseded: false)), CancellationToken.None);

        ReproductionRecipe recipe = timeline.CreateRecipe(ReproductionRecipe.RecipeKind, "Tests.dll", null, 42);
        Assert.AreEqual(ReproductionOutcomes.Passed, recipe.Tests!.Single().Outcome);
        Assert.IsEmpty(recipe.FailedUids!);

        static TestNodeUpdateMessage CreateUpdate(IProperty state, IProperty attempt)
            => new(default, new TestNode { Uid = "A", DisplayName = "Retried", Properties = new PropertyBag(state, attempt) });
    }

    [TestMethod]
    public void Validate_TargetThatIsNotARecordedFailure_IsRejected()
    {
        ReproductionRecipe recipe = CreateRecipe();
        recipe.TargetUid = "A";

        Assert.AreEqual("the target UID is not a recorded failure.", recipe.Validate(ReproductionRecipe.RecipeKind));
        recipe.TargetUid = "B";
        Assert.IsNull(recipe.Validate(ReproductionRecipe.RecipeKind));
    }

    [TestMethod]
    public void Timeline_OverlappingTests_AreMarkedConcurrent()
    {
        var timeline = new ReproductionTimeline();
        DateTimeOffset origin = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        timeline.Start(origin);
        IDataProducer producer = Mock.Of<IDataProducer>(p => p.Uid == "fw" && p.Version == "1.0");

        timeline.Record(producer, "A", "First", ReproductionOutcomes.Passed, origin, new TimingInfo(origin, origin.AddMilliseconds(30), TimeSpan.FromMilliseconds(30)));
        timeline.Record(producer, "B", "Second", ReproductionOutcomes.Failed, origin, new TimingInfo(origin.AddMilliseconds(10), origin.AddMilliseconds(20), TimeSpan.FromMilliseconds(10)));

        Assert.IsTrue(timeline.CreateRecipe(ReproductionRecipe.RecipeKind, "Tests.dll", null, 42).Concurrent!.Value);
    }

    [TestMethod]
    public void RemoveOwnedArguments_StripsReproductionAndResultsDirectoryOptionsOnly()
    {
        string[] arguments =
        [
            "--repro", "recipe.json",
            "--find-polluter",
            "--keep", "value",
            "--repro-timeout=5m",
            "--repro-max-runs:3",
            "--results-directory", "results",
            "--report-trx",
        ];

        string[] forwarded = ReproductionProbeRunner.RemoveOwnedArguments(arguments);

        Assert.AreSequenceEqual(new[] { "--keep", "value", "--report-trx" }, forwarded);
    }

    [TestMethod]
    [DataRow("repro-test")]
    [DataRow("find-polluter")]
    [DataRow("repro-max-runs")]
    [DataRow("repro-timeout")]
    public async Task ValidateCommandLineOptions_SubOptionWithoutRepro_IsInvalid(string subOption)
    {
        ValidationResult result = await new ReproductionCommandLineOptionsProvider().ValidateCommandLineOptionsAsync(CreateOptions(subOption));

        Assert.IsFalse(result.IsValid);
        Assert.AreEqual($"Option '--{subOption}' requires option '--repro'.", result.ErrorMessage);
    }

    [TestMethod]
    [DataRow("retry-failed-tests")]
    [DataRow("shard-count")]
    [DataRow("server")]
    [DataRow("filter-uid")]
    [DataRow("filter")]
    public async Task ValidateCommandLineOptions_ReproWithIncompatibleOption_IsInvalid(string incompatible)
    {
        ValidationResult result = await new ReproductionCommandLineOptionsProvider().ValidateCommandLineOptionsAsync(CreateOptions("repro", incompatible));

        Assert.IsFalse(result.IsValid);
        Assert.AreEqual($"Option '--repro' cannot be combined with option '--{incompatible}'.", result.ErrorMessage);
    }

    [TestMethod]
    public async Task ValidateCommandLineOptions_ReplayHostWithUidFilter_IsValid()
    {
        ValidationResult result = await new ReproductionCommandLineOptionsProvider().ValidateCommandLineOptionsAsync(CreateOptions("internal-reproduction-observation", "filter-uid"));

        Assert.IsTrue(result.IsValid);
    }

    [TestMethod]
    public async Task ReplayHostWithReproInheritedFromConfiguration_DoesNotReplayAgainAndAcceptsItsUidFilter()
    {
        ICommandLineOptions options = CreateOptions("repro", "internal-reproduction-observation", "filter-uid");

        Assert.IsFalse(ReproductionCommandLineOptionsProvider.IsReplayRequested(options));
        Assert.IsTrue((await new ReproductionCommandLineOptionsProvider().ValidateCommandLineOptionsAsync(options)).IsValid);
        Assert.IsTrue(ReproductionCommandLineOptionsProvider.IsReplayRequested(CreateOptions("repro")));
    }

    [TestMethod]
    public async Task ReplayHostWithReplaySettingsInheritedFromConfiguration_IsValid()
    {
        // The parent receives --repro on the command line and repro-timeout from configuration; the child only sees the latter.
        ValidationResult result = await new ReproductionCommandLineOptionsProvider().ValidateCommandLineOptionsAsync(
            CreateOptions("internal-reproduction-observation", "filter-uid", "repro-timeout", "repro-max-runs"));

        Assert.IsTrue(result.IsValid, result.ErrorMessage);
    }

    [TestMethod]
    [DataRow("server", true, false)]
    [DataRow("server", false, true)]
    [DataRow(null, false, true)]
    public void IsRecordingEnabled_DisabledOnlyForIdeServerMode(string? option, bool jsonRpc, bool expected)
    {
        var options = new Mock<ICommandLineOptions>();
        string[]? protocol = jsonRpc ? [] : ["dotnettestcli"];
        options.Setup(o => o.TryGetOptionArgumentList("server", out protocol)).Returns(option is not null);

        Assert.AreEqual(expected, ReproductionCommandLineOptionsProvider.IsRecordingEnabled(options.Object));
    }

    private static ICommandLineOptions CreateOptions(params string[] setOptions)
    {
        var options = new Mock<ICommandLineOptions>();
        options.Setup(o => o.IsOptionSet(It.IsAny<string>())).Returns<string>(name => setOptions.Contains(name));
        return options.Object;
    }

    private static ReproductionRecipe CreateRecipe()
        => new()
        {
            Kind = ReproductionRecipe.RecipeKind,
            SchemaVersion = ReproductionRecipe.CurrentSchemaVersion,
            ModuleName = "Tests.dll",
            Concurrent = false,
            Tests =
            [
                new() { Uid = "A", DisplayName = "First", Outcome = ReproductionOutcomes.Passed, StartMilliseconds = 0, EndMilliseconds = 5 },
                new() { Uid = "B", DisplayName = "Second", Outcome = ReproductionOutcomes.Failed, StartMilliseconds = 5, EndMilliseconds = 9 },
            ],
            FailedUids = ["B"],
        };

    private string CreateDirectory()
    {
        string directory = Path.Combine(TestContext.TestRunResultsDirectory!, "repro-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }
}
