// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class CrashDumpOpenTelemetryTests : AcceptanceTestBase<CrashDumpOpenTelemetryTests.TestAssetFixture>
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    [DataRow(true, true, false, DisplayName = "CrashTelemetry_Crash")]
    [DataRow(false, true, false, DisplayName = "CrashTelemetry_OtelDisabled")]
    [DataRow(true, false, false, DisplayName = "CrashTelemetry_SequenceDisabled")]
    [DataRow(true, true, true, DisplayName = "CrashTelemetry_Graceful")]
    public async Task CrashRecovery_ExportsOnlyUnmatchedStartsWhenOptedIn(bool telemetry, bool sequence, bool graceful)
    {
        string directory = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var host = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, "CrashTelemetry", TargetFrameworks.NetCurrent);
        DateTimeOffset launched = DateTimeOffset.UtcNow;
        TestHostResult result = await host.ExecuteAsync(
            $"--crashdump --crashdump-type Mini --crash-sequence {(sequence ? "on" : "off")} --results-directory \"{directory}\"",
            environmentVariables: new()
            {
                ["CRASH_TELEMETRY_DIRECTORY"] = directory,
                ["CRASH_TELEMETRY_GRACEFUL"] = graceful ? "1" : null,
                ["CRASH_TELEMETRY_SEQUENCE"] = sequence ? "1" : "0",
                ["OTEL_SDK_DISABLED"] = telemetry ? "false" : "true",
                ["OTEL_TRACES_SAMPLER"] = "always_on",
                ["TRACEPARENT"] = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01",
                ["TRACESTATE"] = "vendor=crash-test",
                ["TESTINGPLATFORM_TRACEPARENT"] = null,
                ["TESTINGPLATFORM_TRACESTATE"] = null,
            },
            cancellationToken: TestContext.CancellationToken);
        DateTimeOffset exited = DateTimeOffset.UtcNow;
        result.AssertExitCodeIs(graceful ? ExitCode.Success : ExitCode.TestHostProcessExitedNonGracefully);

        VerifyBinaryProvenance(directory);
        string[] dumps = Directory.GetFiles(directory, "*.dmp");
        Assert.HasCount(graceful ? 0 : 1, dumps, result.ToString());
        string[] journals = Directory.GetFiles(directory, "*.sequence.log");
        Assert.HasCount(sequence && !graceful ? 1 : 0, journals);

        JsonElement[] spans =
        [
            .. Directory.GetFiles(directory, "spans-*.jsonl")
            .SelectMany(File.ReadAllLines)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)),
        ];
        JsonElement[] recovered = [.. spans.Where(span => span.GetProperty("name").GetString() == "TestExecution.Incomplete")];
        if (!telemetry)
        {
            Assert.IsEmpty(spans);
            return;
        }

        JsonElement controller = Assert.ContainsSingle(spans.Where(span => span.GetProperty("name").GetString() == "TestHostController"));
        const string traceId = "0af7651916cd43dd8448eb211c80319c";
        Assert.AreEqual(traceId, controller.GetProperty("traceId").GetString());
        Assert.AreEqual("b7ad6b7169203331", controller.GetProperty("parentSpanId").GetString());
        JsonElement controllerRun = Assert.ContainsSingle(spans.Where(span =>
            span.GetProperty("name").GetString() == "Run"
            && span.GetProperty("parentSpanId").GetString() == controller.GetProperty("spanId").GetString()));
        Assert.ContainsSingle(spans.Where(span =>
            span.GetProperty("name").GetString() == "TestHostBuilder"
            && span.GetProperty("parentSpanId").GetString() == controllerRun.GetProperty("spanId").GetString()));
        Assert.ContainsOnly(span => span.GetProperty("traceId").GetString() == traceId, spans, "Host and controller must share a trace.");
        Assert.ContainsOnly(span => span.GetProperty("traceState").GetString() == "vendor=crash-test", spans);
        Assert.HasCount(spans.Length, spans.Select(span => span.GetProperty("spanId").GetString()).Distinct());
        JsonElement completed = Assert.ContainsSingle(spans.Where(span =>
            span.GetProperty("tags").TryGetProperty("test.case.id", out JsonElement id) && id.GetString() == "completed"));
        Assert.AreEqual("pass", completed.GetProperty("tags").GetProperty("test.case.result.status").GetString());

        if (!sequence || graceful)
        {
            Assert.IsEmpty(recovered);
            return;
        }

        JsonElement synthetic = Assert.ContainsSingle(recovered);
        Assert.ContainsSingle(spans.Where(span => span.GetProperty("tags").TryGetProperty("test.case.id", out JsonElement id) && id.GetString() == "crashing"));
        JsonElement tags = synthetic.GetProperty("tags");
        Assert.AreEqual("crashing", tags.GetProperty("test.case.id").GetString());
        Assert.AreEqual("Crashing test", tags.GetProperty("test.case.name").GetString());
        Assert.AreEqual("error", tags.GetProperty("test.case.result.status").GetString());
        Assert.IsTrue(tags.GetProperty("test.case.incomplete").GetBoolean());
        Assert.IsTrue(tags.GetProperty("test.case.incomplete.end_time_is_upper_bound").GetBoolean());
        Assert.IsFalse(tags.TryGetProperty("test.case.attempt.id", out _), "V1 cannot claim per-attempt recovery.");
        Assert.AreEqual("Error", synthetic.GetProperty("status").GetString());
        Assert.AreEqual(controllerRun.GetProperty("spanId").GetString(), synthetic.GetProperty("parentSpanId").GetString());
        JsonElement link = Assert.ContainsSingle(synthetic.GetProperty("links").EnumerateArray());
        Assert.AreEqual(traceId, link.GetProperty("traceId").GetString());
        Assert.AreEqual(controllerRun.GetProperty("spanId").GetString(), link.GetProperty("spanId").GetString());
        Assert.AreSequenceEqual(new[] { new Uri(dumps[0]).AbsoluteUri }, tags.GetProperty("test.host.crash.dump.uris").EnumerateArray().Select(value => value.GetString()));
        Assert.AreEqual(new Uri(journals[0]).AbsoluteUri, tags.GetProperty("test.host.crash.sequence.uri").GetString());
        string[] start = File.ReadAllLines(journals[0]).Single(line => line.StartsWith("STARTED\t", StringComparison.Ordinal) && line.Split('\t')[2] == "crashing").Split('\t');
        Assert.AreEqual(DateTimeOffset.Parse(start[1], CultureInfo.InvariantCulture), synthetic.GetProperty("start").GetDateTimeOffset());
        Assert.IsInRange(launched, exited, synthetic.GetProperty("end").GetDateTimeOffset());
        Assert.IsGreaterThan(synthetic.GetProperty("start").GetDateTimeOffset(), synthetic.GetProperty("end").GetDateTimeOffset());
    }

    private void VerifyBinaryProvenance(string directory)
    {
        using var assets = JsonDocument.Parse(File.ReadAllText(Path.Combine(AssetFixture.TargetAssetPath, "obj", "project.assets.json")));
        string[] caches = [.. assets.RootElement.GetProperty("packageFolders").EnumerateObject().Select(folder => folder.Name)];
        JsonElement target = assets.RootElement.GetProperty("targets").EnumerateObject().First().Value;
        string[] files = Directory.GetFiles(directory, "binaries-*.json");
        Assert.HasCount(2, files, "Both the controller and the actual host must report their loaded shipping binaries.");
        foreach (string file in files)
        {
            using var binaries = JsonDocument.Parse(File.ReadAllText(file));
            foreach (JsonElement binary in binaries.RootElement.EnumerateArray())
            {
                string id = binary.GetProperty("id").GetString()!;
                JsonProperty library = target.EnumerateObject().Single(property => property.Name.StartsWith(id + "/", StringComparison.Ordinal));
                string version = library.Name[(id.Length + 1)..];
                string packageName = $"{id}.{version}.nupkg";
                string relative = assets.RootElement.GetProperty("libraries").GetProperty(library.Name).GetProperty("path").GetString()!;
                string cachedPackage = Assert.ContainsSingle(caches.Select(cache => Path.Combine(cache, relative, packageName.ToLowerInvariant())).Where(File.Exists));
                string shippingPackage = Path.Combine(Constants.ArtifactsPackagesShipping, packageName);
                Assert.AreEqual(
                    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(shippingPackage))),
                    Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(cachedPackage))));
                string runtimeAsset = library.Value.GetProperty("runtime").EnumerateObject().Single(property => property.Name.EndsWith(id + ".dll", StringComparison.Ordinal)).Name;
                using ZipArchive package = ZipFile.OpenRead(shippingPackage);
                using Stream payload = package.GetEntry(runtimeAsset)!.Open();
                Assert.AreEqual(Convert.ToHexString(SHA256.HashData(payload)), binary.GetProperty("sha256").GetString());
                Console.WriteLine($"[CRASH-OTEL-PROVENANCE] {library.Name} {runtimeAsset} {binary.GetProperty("path").GetString()}");
            }
        }
    }

    public sealed class TestAssetFixture : TestAssetFixtureBase
    {
        public string TargetAssetPath => GetAssetPath("CrashTelemetry");

        public override (string ID, string Name, string Code) GetAssetsToGenerate()
            => ("CrashTelemetry", "CrashTelemetry", Sources
                .PatchTargetFrameworks(TargetFrameworks.NetCurrent)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion)
                .PatchCodeWithReplace("$OpenTelemetryVersion$", OpenTelemetryVersion));

        private const string Sources = """
#file CrashTelemetry.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$TargetFrameworks$</TargetFramework>
    <OutputType>Exe</OutputType>
    <UseAppHost>true</UseAppHost>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <NoWarn>$(NoWarn);TPEXP</NoWarn>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.Testing.Extensions.CrashDump" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="Microsoft.Testing.Extensions.OpenTelemetry" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="OpenTelemetry" Version="$OpenTelemetryVersion$" />
  </ItemGroup>
</Project>

#file Program.cs
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Testing.Extensions;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Extensions.Messages;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Messages;
using Microsoft.Testing.Platform.Requests;
using Microsoft.Testing.Platform.Services;
using Microsoft.Testing.Platform.TestHost;
using OpenTelemetry;
using OpenTelemetry.Trace;

string directory = Environment.GetEnvironmentVariable("CRASH_TELEMETRY_DIRECTORY")!;
using var exporter = new FileExporter(Path.Combine(directory, $"spans-{Environment.ProcessId}.jsonl"));
using TracerProvider provider = Sdk.CreateTracerProviderBuilder()
    .AddTestingPlatformInstrumentation()
    .SetSampler(new AlwaysOnSampler())
    .AddProcessor(new SimpleActivityExportProcessor(exporter))
    .Build();
ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
builder.RegisterTestFramework(_ => new TestFrameworkCapabilities(), (_, _) => new CrashFramework());
builder.AddCrashDumpProvider();
builder.AddTestingPlatformDiagnostics();
using ITestApplication app = await builder.BuildAsync();
Assembly[] assemblies = [typeof(ITestApplication).Assembly, typeof(CrashDumpExtensions).Assembly, typeof(OpenTelemetryProviderExtensions).Assembly];
File.WriteAllText(Path.Combine(directory, $"binaries-{Environment.ProcessId}.json"), JsonSerializer.Serialize(assemblies.Select(assembly => new
{
    id = assembly.GetName().Name,
    path = assembly.Location,
    sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assembly.Location))),
})));
return await app.RunAsync();

sealed class FileExporter(string path) : BaseExporter<Activity>
{
    private readonly object _gate = new();

    public override ExportResult Export(in Batch<Activity> batch)
    {
        lock (_gate)
        {
            foreach (Activity activity in batch)
            {
                File.AppendAllText(path, JsonSerializer.Serialize(new
                {
                    name = activity.OperationName,
                    traceId = activity.TraceId.ToHexString(),
                    spanId = activity.SpanId.ToHexString(),
                    parentSpanId = activity.ParentSpanId.ToHexString(),
                    traceState = activity.TraceStateString,
                    start = activity.StartTimeUtc,
                    end = activity.StartTimeUtc + activity.Duration,
                    status = activity.Status.ToString(),
                    tags = activity.TagObjects.ToDictionary(pair => pair.Key, pair => pair.Value),
                    links = activity.Links.Select(link => new { traceId = link.Context.TraceId.ToHexString(), spanId = link.Context.SpanId.ToHexString() }),
                }) + Environment.NewLine);
                if (activity.GetTagItem("test.case.id") as string == "completed")
                {
                    CompletedSpan.Exported.TrySetResult();
                }
            }
        }

        return ExportResult.Success;
    }
}

static class CompletedSpan
{
    public static readonly TaskCompletionSource Exported = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

sealed class CrashFramework : ITestFramework, IDataProducer
{
    public string Uid => nameof(CrashFramework);
    public string Version => "1.0.0";
    public string DisplayName => Uid;
    public string Description => Uid;
    public Type[] DataTypesProduced => [typeof(TestNodeUpdateMessage)];
    public Task<bool> IsEnabledAsync() => Task.FromResult(true);
    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context) => Task.FromResult(new CreateTestSessionResult { IsSuccess = true });
    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context) => Task.FromResult(new CloseTestSessionResult { IsSuccess = true });

    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
        if (context.Request is not RunTestExecutionRequest request)
        {
            context.Complete();
            return;
        }

        TestNodeUpdateMessage Update(string uid, string name, TestNodeStateProperty state) => new(request.Session.SessionUid, new TestNode
        {
            Uid = uid,
            DisplayName = name,
            Properties = new PropertyBag(state),
        });
        using (TestExecution completed = await context.StartTestExecutionAsync(this, Update("completed", "Completed test", InProgressTestNodeStateProperty.CachedInstance)))
        {
            await completed.CompleteAsync([Update("completed", "Completed test", PassedTestNodeStateProperty.CachedInstance)], DateTimeOffset.UtcNow);
        }

        using TestExecution crashing = await context.StartTestExecutionAsync(this, Update("crashing", "Crashing test", InProgressTestNodeStateProperty.CachedInstance));
        string? journal = Environment.GetEnvironmentVariable("TESTINGPLATFORM_CRASHDUMP_SEQUENCE_FILE");
        if (journal is not null && Environment.GetEnvironmentVariable("CRASH_TELEMETRY_SEQUENCE") == "1")
        {
            // Wait for the real asynchronous consumer to flush both transitions, not a timing guess.
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (true)
            {
                using var stream = new FileStream(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var reader = new StreamReader(stream);
                string[] lines = (await reader.ReadToEndAsync()).Split('\n');
                if (lines.Any(line => line.StartsWith("STARTED\t", StringComparison.Ordinal) && line.Split('\t')[2] == "crashing")
                    && lines.Any(line => line.StartsWith("ENDED\t", StringComparison.Ordinal) && line.Split('\t')[2] == "completed"))
                {
                    break;
                }

                await Task.Delay(20, timeout.Token);
            }
        }

        if (Environment.GetEnvironmentVariable("CRASH_TELEMETRY_GRACEFUL") == "1")
        {
            await crashing.CompleteAsync([Update("crashing", "Crashing test", PassedTestNodeStateProperty.CachedInstance)], DateTimeOffset.UtcNow);
            context.Complete();
            return;
        }

        if (Environment.GetEnvironmentVariable("OTEL_SDK_DISABLED") != "true")
        {
            // CompleteAsync only publishes the result; the asynchronous telemetry consumer closes the span later.
            // Crash only after the completed span reached the exporter so the run deterministically has one
            // finished test and one interrupted test.
            await CompletedSpan.Exported.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }

        Environment.FailFast("Crash telemetry acceptance test.");
    }
}
""";
    }
}
