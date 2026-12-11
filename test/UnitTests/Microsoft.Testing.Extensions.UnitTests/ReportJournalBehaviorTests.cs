// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Text.Json;

using Microsoft.Testing.Extensions.CtrfReport;
using Microsoft.Testing.Extensions.HtmlReport;
using Microsoft.Testing.Extensions.JUnitReport;
using Microsoft.Testing.Extensions.UnitTests.Helpers;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestHost;
using Microsoft.Testing.Platform.Helpers;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.TestHost;

using Moq;

namespace Microsoft.Testing.Extensions.UnitTests;

// The recovery journal is shared source compiled into each reporter, so every scenario runs
// against all three shipping generators rather than a single probe. Report paths are resolved
// against the process current directory, so read-lock it against tests that change it.
[TestClass]
[ResourceLock(WellKnownResources.CurrentDirectory, Mode = ResourceAccessMode.Read)]
public sealed class ReportJournalBehaviorTests
{
    private const string JournalPath = "journal.jsonl";
    private const int QueueCapacity = 4096;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("html")]
    [DataRow("junit")]
    [DataRow("ctrf")]
    public async Task FullWriterQueue_DropsOnlyOverflowAndRecordsCountInCompletion(string format)
    {
        ReportBehaviorFixture fixture = CreateFixture(format);
        object instance = Create(format, fixture);
        using var disposable = (IDisposable)instance;
        var session = new ReportBehaviorFixture.Session();

        // The header occupies one slot, so the last two results overflow the bounded queue.
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionStartingAsync(session);
        string[] uids = [.. Enumerable.Range(0, QueueCapacity + 1).Select(index => "t" + index.ToString(CultureInfo.InvariantCulture))];
        foreach (string uid in uids)
        {
            await ((IDataConsumer)instance).ConsumeAsync(null!, Node(uid), CancellationToken.None);
        }

        await fixture.FinishAsync((ITestSessionLifetimeHandler)instance, session);

        Assert.AreSequenceEqual(uids, ReportedUids(format, fixture.WrittenFiles[ReportFileName(format)].Text));
        string[] records = JournalRecords(fixture);
        Assert.HasCount(QueueCapacity + 1, records);
        Assert.AreEqual(0, RecordType(records[0]));
        Assert.AreSequenceEqual(uids.Take(QueueCapacity - 1), records.Skip(1).Take(QueueCapacity - 1).Select(JournaledUid));
        AssertCompletion(records[^1], format, droppedRecords: 2);
        Assert.IsTrue(fixture.WrittenFiles[JournalPath].IsDisposed);
        string firstDrop = $"Report recovery journal '{JournalPath}' dropped records because its writer queue is full or unavailable. Normal report generation is unaffected; crash recovery may be partial.";
        AssertWarnings(fixture, firstDrop, DroppedSummary(2));
    }

    [TestMethod]
    [DataRow("html")]
    [DataRow("junit")]
    [DataRow("ctrf")]
    public async Task WriterOpenFailure_CountsBatchAndDrainedRecordsAndStopsJournaling(string format)
    {
        ReportBehaviorFixture fixture = CreateFixture(format);
        fixture.FileSystem.Setup(value => value.NewFileStream(JournalPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            .Throws(new IOException("journal denied"));
        var writer = new ManualWriter(fixture);
        object instance = Create(format, fixture);
        using var disposable = (IDisposable)instance;
        var session = new ReportBehaviorFixture.Session();
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionStartingAsync(session);
        string[] beforeFailure = [.. Enumerable.Range(0, 70).Select(index => "before" + index.ToString(CultureInfo.InvariantCulture))];
        foreach (string uid in beforeFailure)
        {
            await ((IDataConsumer)instance).ConsumeAsync(null!, Node(uid), CancellationToken.None);
        }

        // The writer takes a 64-record batch (header + 63 results), fails, and drains the other 7.
        await writer.RunAsync(TestContext.CancellationToken);
        await ((IDataConsumer)instance).ConsumeAsync(null!, Node("after-failure"), CancellationToken.None);
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionFinishingAsync(session);

        string[] expectedReported = [.. beforeFailure, "after-failure"];
        Assert.AreSequenceEqual(expectedReported, ReportedUids(format, fixture.WrittenFiles[ReportFileName(format)].Text));
        Assert.ContainsSingle(fixture.Artifacts);
        Assert.IsFalse(fixture.WrittenFiles.ContainsKey(JournalPath));
        AssertWarnings(
            fixture,
            $"Report recovery journal '{JournalPath}' could not be written. The report will still be generated in process, but it might not be recoverable after a crash. Reason: journal denied",
            DroppedSummary(71));
    }

    [TestMethod]
    [DataRow("html")]
    [DataRow("junit")]
    [DataRow("ctrf")]
    public async Task WriterDrainTimeout_WarnsOnceAndDisposalDoesNotWaitAgain(string format)
    {
        ReportBehaviorFixture fixture = CreateFixture(format);
        fixture.TaskService.Setup(value => value.Delay(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        object instance = Create(format, fixture);
        var session = new ReportBehaviorFixture.Session();
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionStartingAsync(session);
        await ((IDataConsumer)instance).ConsumeAsync(null!, Node("only"), CancellationToken.None);

        // The fixture never runs the writer, so its task stays pending and the delay wins.
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionFinishingAsync(session);
        // Disposal must not wait the 30-second hang timeout again for the abandoned writer.
        await WithinGuardAsync(Task.Run(((IDisposable)instance).Dispose, CancellationToken.None), TimeSpan.FromSeconds(20), TestContext.CancellationToken);

        Assert.AreSequenceEqual(new[] { "only" }, ReportedUids(format, fixture.WrittenFiles[ReportFileName(format)].Text));
        Assert.ContainsSingle(fixture.Artifacts);
        Assert.IsFalse(fixture.WrittenFiles.ContainsKey(JournalPath));
        fixture.TaskService.Verify(value => value.Delay(TimeSpan.FromSeconds(30), CancellationToken.None), Times.Once);
        fixture.TaskService.Verify(value => value.Delay(It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Once);
        Assert.AreSequenceEqual(
            new[] { $"Report recovery journal '{JournalPath}' writer did not drain within the hang timeout. Normal report generation is unaffected, but crash recovery may be partial." },
            Logged(fixture, LogLevel.Warning));
    }

    [TestMethod]
    [DataRow("html")]
    [DataRow("junit")]
    [DataRow("ctrf")]
    public async Task DisposeWithoutFinishing_DrainsQueuedRecordsWithoutCompletionAndRejectsLaterRecords(string format)
    {
        ReportBehaviorFixture fixture = CreateFixture(format);
        var writer = new ManualWriter(fixture);
        object instance = Create(format, fixture);
        var session = new ReportBehaviorFixture.Session();
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionStartingAsync(session);
        await ((IDataConsumer)instance).ConsumeAsync(null!, Node("first"), CancellationToken.None);
        await ((IDataConsumer)instance).ConsumeAsync(null!, Node("second"), CancellationToken.None);
        Task running = writer.RunAsync(CancellationToken.None);

        // Disposal seals the queue, so the running writer drains it and exits.
        ((IDisposable)instance).Dispose();
        await WithinGuardAsync(running, TestContext.CancellationToken);
        await ((IDataConsumer)instance).ConsumeAsync(null!, Node("after-dispose"), CancellationToken.None);
        ((IDisposable)instance).Dispose();

        string[] records = JournalRecords(fixture);
        Assert.HasCount(3, records);
        Assert.AreEqual(0, RecordType(records[0]));
        Assert.AreSequenceEqual(new[] { "first", "second" }, records.Skip(1).Select(JournaledUid));
        Assert.IsTrue(fixture.WrittenFiles[JournalPath].IsDisposed);
        Assert.IsEmpty(fixture.Artifacts);
        Assert.AreSequenceEqual(
            new[] { $"Report recovery journal '{JournalPath}' dropped records because its writer queue is full or unavailable. Normal report generation is unaffected; crash recovery may be partial." },
            Logged(fixture, LogLevel.Warning));
        Assert.IsEmpty(Logged(fixture, LogLevel.Debug));
    }

    [TestMethod]
    [DataRow("html")]
    [DataRow("junit")]
    [DataRow("ctrf")]
    public async Task FaultedWriterTask_IsReportedOnceDuringIdempotentDisposal(string format)
    {
        ReportBehaviorFixture fixture = CreateFixture(format);
        var original = new IOException("writer task failed");
        fixture.TaskService.Setup(value => value.RunLongRunning(It.IsAny<Func<Task>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns(Task.FromException(original));
        object instance = Create(format, fixture);
        var session = new ReportBehaviorFixture.Session();
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionStartingAsync(session);

        ((IDisposable)instance).Dispose();
        ((IDisposable)instance).Dispose();

        Assert.AreSequenceEqual(
            new[] { $"Failed to drain report recovery journal '{JournalPath}' during disposal: {new AggregateException(original).Message}" },
            Logged(fixture, LogLevel.Debug));
        Assert.IsEmpty(Logged(fixture, LogLevel.Warning));
    }

    [TestMethod]
    [DataRow("html", -1)]
    [DataRow("html", 0)]
    [DataRow("html", 1)]
    [DataRow("junit", -1)]
    [DataRow("junit", 0)]
    [DataRow("junit", 1)]
    [DataRow("ctrf", -1)]
    [DataRow("ctrf", 0)]
    [DataRow("ctrf", 1)]
    public async Task RecordByteLimit_IsInclusiveAndLatchesBudgetWithoutDroppingReportResults(string format, int offset)
    {
        const int recordLimit = 4 * 1024 * 1024;
        const int fullTraitValueLength = 900;

        // Captured identity and output fields are truncated; only the trait count is unbounded. Calibrate
        // each format's real serialization so the record lands exactly on the requested byte count.
        int withoutTraits = await MeasureRecordBytesAsync(format, []);
        int oneTrait = await MeasureRecordBytesAsync(format, ["x"]);
        Assert.AreEqual(1, await MeasureRecordBytesAsync(format, ["xx"]) - oneTrait, "Trait values must be journaled once for byte-exact sizing.");
        int firstTraitOverhead = oneTrait - withoutTraits - 1;
        int nextTraitOverhead = await MeasureRecordBytesAsync(format, ["x", "x"]) - oneTrait - 1;
        int remaining = recordLimit + offset - withoutTraits - firstTraitOverhead;
        int fullTraits = remaining / (nextTraitOverhead + fullTraitValueLength);
        string[] traitValues = [.. Enumerable.Repeat(new string('x', fullTraitValueLength), fullTraits), new string('x', remaining - (fullTraits * (nextTraitOverhead + fullTraitValueLength)))];
        ReportBehaviorFixture fixture = CreateFixture(format);
        var journal = new FlushSignalingFile();
        fixture.FileSystem.Setup(value => value.NewFileStream(JournalPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)).Returns(journal);
        var writer = new ManualWriter(fixture);
        object instance = Create(format, fixture);
        using var disposable = (IDisposable)instance;
        var session = new ReportBehaviorFixture.Session();
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionStartingAsync(session);
        await ((IDataConsumer)instance).ConsumeAsync(null!, Node("oversized", traitValues), CancellationToken.None);
        await ((IDataConsumer)instance).ConsumeAsync(null!, Node("queued-after-large"), CancellationToken.None);
        Task running = writer.RunAsync(TestContext.CancellationToken);

        // The first flush happens only after the whole first batch has passed the limit check, so the
        // next record is supplied after the budget decision instead of joining that batch.
        await WithinGuardAsync(journal.FirstFlush, TestContext.CancellationToken);
        await ((IDataConsumer)instance).ConsumeAsync(null!, Node("after-budget"), CancellationToken.None);
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionFinishingAsync(session);
        await running;

        string[] reported = ReportedUids(format, fixture.WrittenFiles[ReportFileName(format)].Text);
        Assert.AreSequenceEqual(new[] { "oversized", "queued-after-large", "after-budget" }, reported);
        string[] records = journal.Text.Split(['\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.AreEqual(0, RecordType(records[0]));
        if (offset > 0)
        {
            Assert.HasCount(2, records);
            AssertCompletion(records[1], format, droppedRecords: 3);
            AssertWarnings(
                fixture,
                $"Report recovery journal '{JournalPath}' dropped records because its configured size or record limit was reached. Normal report generation is unaffected; crash recovery may be partial.",
                DroppedSummary(3));
        }
        else
        {
            Assert.HasCount(5, records);
            Assert.AreEqual(recordLimit + offset, Encoding.UTF8.GetByteCount(records[1]) + 1);
            Assert.AreSequenceEqual(new[] { "oversized", "queued-after-large", "after-budget" }, records.Skip(1).Take(3).Select(JournaledUid));
            AssertCompletion(records[4], format, droppedRecords: 0);
            Assert.IsEmpty(Logged(fixture, LogLevel.Warning));
        }
    }

    private static async Task<int> MeasureRecordBytesAsync(string format, string[] traitValues)
    {
        ReportBehaviorFixture fixture = CreateFixture(format);
        object instance = Create(format, fixture);
        using var disposable = (IDisposable)instance;
        var session = new ReportBehaviorFixture.Session();
        await ((ITestSessionLifetimeHandler)instance).OnTestSessionStartingAsync(session);
        await ((IDataConsumer)instance).ConsumeAsync(null!, Node("oversized", traitValues), CancellationToken.None);
        await fixture.FinishAsync((ITestSessionLifetimeHandler)instance, session);
        return Encoding.UTF8.GetByteCount(JournalRecords(fixture)[1]) + 1;
    }

    private static ReportBehaviorFixture CreateFixture(string format)
    {
        string option = "report-" + format;
        var fixture = new ReportBehaviorFixture(new()
        {
            [option] = [],
            [option + "-filename"] = [Path.GetFileName(ReportFileName(format))],
            [PlatformCommandLineProvider.TestHostControllerPIDOptionKey] = ["1"],
        });
        fixture.Environment.Setup(value => value.GetEnvironmentVariable(
            "TESTINGPLATFORM_" + format.ToUpperInvariant() + "REPORT_JOURNAL")).Returns(JournalPath);
        fixture.Logger.Setup(value => value.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        return fixture;
    }

    private static object Create(string format, ReportBehaviorFixture fixture)
        => format switch
        {
            "html" => new HtmlReportGenerator(fixture.Services),
            "junit" => new JUnitReportGenerator(fixture.Services),
            _ => new CtrfReportGenerator(fixture.Services),
        };

    private static string ReportFileName(string format)
        => "results" + Path.DirectorySeparatorChar + format switch { "html" => "report.html", "junit" => "report.xml", _ => "report.json" };

    private static TestNodeUpdateMessage Node(string uid)
        => Node(uid, []);

    private static TestNodeUpdateMessage Node(string uid, string[] traitValues)
    {
        var properties = new PropertyBag(PassedTestNodeStateProperty.CachedInstance);
        foreach (string value in traitValues)
        {
            properties.Add(new TestMetadataProperty("k", value));
        }

        return new(new SessionUid("source"), new TestNode { Uid = uid, DisplayName = uid, Properties = properties });
    }

    private static string[] ReportedUids(string format, string report)
    {
        if (format == "junit")
        {
            return [.. XDocument.Parse(report).Descendants("testcase").Select(value => value.Attribute("name")!.Value)];
        }

        using var document = JsonDocument.Parse(format == "html" ? HtmlReportEngine.ExtractReportJson(report) : report);
        JsonElement body = format == "html" ? document.RootElement : document.RootElement.GetProperty("results");
        return [.. body.GetProperty("tests").EnumerateArray().Select(value => value.GetProperty(format == "html" ? "uid" : "testId").GetString()!)];
    }

    private static string[] JournalRecords(ReportBehaviorFixture fixture)
        => fixture.WrittenFiles[JournalPath].Text.Split(['\n'], StringSplitOptions.RemoveEmptyEntries);

    private static int RecordType(string record)
    {
        using var document = JsonDocument.Parse(record);
        return document.RootElement.GetProperty("Type").GetInt32();
    }

    private static string JournaledUid(string record)
    {
        using var document = JsonDocument.Parse(record);
        Assert.AreEqual(1, document.RootElement.GetProperty("Type").GetInt32());
        return document.RootElement.GetProperty("Result").GetProperty("Uid").GetString()!;
    }

    private static void AssertCompletion(string record, string format, int droppedRecords)
    {
        using var document = JsonDocument.Parse(record);
        Assert.AreEqual(2, document.RootElement.GetProperty("Type").GetInt32());
        Assert.AreEqual(Path.GetFullPath(ReportFileName(format)), document.RootElement.GetProperty("ReportFileName").GetString());
        Assert.AreEqual(droppedRecords, document.RootElement.GetProperty("DroppedJournalRecords").GetInt32());
    }

    private static string DroppedSummary(int count)
        => $"Report recovery journal '{JournalPath}' dropped {count} record(s) because its bounded writer queue was full or unavailable, or its safety limits were reached. Normal report generation is unaffected, but crash recovery may be partial.";

    // The cause warning must be logged exactly once and first. Both finishing passes currently emit the
    // drop summary, so only its content is asserted, not its multiplicity.
    private static void AssertWarnings(ReportBehaviorFixture fixture, string cause, string summary)
    {
        string[] warnings = Logged(fixture, LogLevel.Warning);
        Assert.AreEqual(cause, warnings[0]);
        Assert.AreSequenceEqual(new[] { cause, summary }, warnings.Distinct());
        Assert.ContainsSingle(warnings.Where(warning => warning == cause));
    }

    private static string[] Logged(ReportBehaviorFixture fixture, LogLevel level)
    {
        IEnumerable<string> messages = fixture.Logger.Invocations
            .Where(invocation => invocation.Method.Name is nameof(ILogger.Log) or nameof(ILogger.LogAsync) && (LogLevel)invocation.Arguments[0] == level)
            .Select(invocation => (string)invocation.Arguments[1]);
        return [.. messages];
    }

    // A failure guard, not a timing oracle: completion is driven by the queue handshake.
    private static Task WithinGuardAsync(Task task, CancellationToken cancellationToken)
        => WithinGuardAsync(task, TimeSpan.FromSeconds(30), cancellationToken);

    private static async Task WithinGuardAsync(Task task, TimeSpan guard, CancellationToken cancellationToken)
    {
        Assert.AreSame(task, await Task.WhenAny(task, Task.Delay(guard, cancellationToken)));
        await task;
    }

    // An in-memory journal that signals its first flush, which follows a batch's budget decision.
    private sealed class FlushSignalingFile : IFileStream
    {
        private readonly TaskCompletionSource<object?> _flushed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly SignalingStream _stream;

        public FlushSignalingFile() => _stream = new SignalingStream(_flushed);

        public Task FirstFlush => _flushed.Task;

        public Stream Stream => _stream;

        public string Name => JournalPath;

        public string Text => Encoding.UTF8.GetString(_stream.ToArray());

        public void Dispose() => _stream.Dispose();

#if NETCOREAPP
        public ValueTask DisposeAsync()
        {
            Dispose();
            return default;
        }
#endif

        private sealed class SignalingStream(TaskCompletionSource<object?> flushed) : MemoryStream
        {
            public override async Task FlushAsync(CancellationToken cancellationToken)
            {
                await base.FlushAsync(cancellationToken);
                flushed.TrySetResult(null);
            }
        }
    }

    // Captures the journal writer so a test decides exactly when it runs relative to queued records.
    // Like production's RunLongRunning, the writer gets a dedicated thread so its first batch does not
    // wait behind thread-pool work on a loaded machine.
    private sealed class ManualWriter
    {
        private readonly TaskCompletionSource<object?> _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Func<Task>? _writer;

        public ManualWriter(ReportBehaviorFixture fixture)
            => fixture.TaskService.Setup(value => value.RunLongRunning(It.IsAny<Func<Task>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<Func<Task>, string, CancellationToken>((writer, _, _) => _writer = writer)
                .Returns(_completed.Task);

        public Task RunAsync(CancellationToken cancellationToken)
        {
            Func<Task> writer = _writer ?? throw new InvalidOperationException("The journal writer was not started.");
            _ = Task.Factory.StartNew(
                async () =>
                {
                    try
                    {
                        await writer();
                        _completed.TrySetResult(null);
                    }
                    catch (Exception error)
                    {
                        _completed.TrySetException(error);
                    }
                },
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);
            return WithinGuardAsync(_completed.Task, cancellationToken);
        }
    }
}
