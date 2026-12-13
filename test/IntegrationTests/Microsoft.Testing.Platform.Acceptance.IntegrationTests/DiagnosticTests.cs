// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Configurations;

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
[DoNotParallelize]
public class DiagnosticTests : AcceptanceTestBase<DiagnosticTests.TestAssetFixture>
{
    private const string AssetName = "DiagnosticTest";

    [DataRow("")]
    [DataRow("_1236_1")]
    [TestMethod]
    public void BuildDefaultDiagnosticFilePathPattern_MatchesFileLoggerFileName(string collisionSuffix)
    {
        const string Tfm = "net10.0";
        string arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        string diagPath = Path.Combine("artifacts", AggregatedConfiguration.DefaultTestResultFolderName);
        string filePath = Path.Combine(diagPath, $"{AssetName}_{Tfm}_{arch}_260805150845821{collisionSuffix}.diag");
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, Tfm);

        Assert.IsTrue(Regex.IsMatch(filePath, $"^{diagPathPattern}$"), $"'{filePath}' did not match '{diagPathPattern}'.");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenDiagnosticIsSpecified_ReportIsGeneratedInDefaultLocation(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, tfm);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--diagnostic", cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenDiagnosticAndOutputFilePrefixAreSpecified_ReportIsGeneratedInDefaultLocation(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = Path.Combine(diagPath, @"abcd_.*.diag").Replace(@"\", @"\\");

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--diagnostic --diagnostic-file-prefix abcd", cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenDiagnosticAndOutputDirectoryAreSpecified_ReportIsGeneratedInSpecifiedLocation(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, "test1");
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, tfm);

        Assert.IsTrue(Directory.CreateDirectory(diagPath).Exists);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync($"--diagnostic --diagnostic-output-directory {diagPath}", cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenDiagnosticAndOutputFilePrefixAndOutputDirectoryAreSpecified_ReportIsGeneratedInSpecifiedLocation(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, "test2");
        string diagPathPattern = Path.Combine(diagPath, @"abcde_.*.diag").Replace(@"\", @"\\");

        Assert.IsTrue(Directory.CreateDirectory(diagPath).Exists);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync($"--diagnostic --diagnostic-file-prefix abcde --diagnostic-output-directory {diagPath}", cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenDiagnosticOutputFilePrefixButNotDiagnosticIsSpecified_ReportGenerationFails(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--diagnostic-file-prefix cccc", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        testHostResult.AssertOutputContains("'--diagnostic-file-prefix' requires '--diagnostic' to be provided");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenDiagnosticOutputDirectoryButNotDiagnosticIsSpecified_ReportGenerationFails(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--diagnostic-output-directory cccc", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        testHostResult.AssertOutputContains("'--diagnostic-output-directory' requires '--diagnostic' to be provided");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenDiagnosticFilePrefixAndDiagnosticOutputDirectoryButNotDiagnosticAreSpecified_ReportGenerationFails(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--diagnostic-file-prefix aaaa --diagnostic-output-directory cccc", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.InvalidCommandLine);
        testHostResult.AssertOutputContains("'--diagnostic-output-directory' requires '--diagnostic' to be provided");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_EnableWithEnvironmentVariables_Succeeded(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, tfm);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            null,
            new Dictionary<string, string?>
            {
                { EnvironmentVariableConstants.TESTINGPLATFORM_DIAGNOSTIC, "1" },
            }, cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_EnableWithEnvironmentVariables_Verbosity_Succeeded(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, tfm);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            null,
            new Dictionary<string, string?>
            {
                { EnvironmentVariableConstants.TESTINGPLATFORM_DIAGNOSTIC, "1" },
                { EnvironmentVariableConstants.TESTINGPLATFORM_DIAGNOSTIC_VERBOSITY, "Trace" },
            },
            cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_RemovedFilePrefixEnvironmentVariable_IsIgnored(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, tfm);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            null,
            CreateDiagnosticEnvironment(removedPrefix: "MyPrefix"),
            cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
        testHostResult.AssertOutputDoesNotContain("is deprecated and will be removed in a future major version");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_FilePrefixEnvironmentVariable_CustomizesReport(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = Path.Combine(diagPath, @"MyPrefix_.*.diag").Replace(@"\", @"\\");

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            null,
            CreateDiagnosticEnvironment(prefix: "MyPrefix"),
            cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
        testHostResult.AssertOutputDoesNotContain("is deprecated and will be removed in a future major version");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_SupportedFilePrefixEnvironmentVariable_IgnoresRemovedAlias(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = Path.Combine(diagPath, @"NewPrefix_.*.diag").Replace(@"\", @"\\");

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            null,
            CreateDiagnosticEnvironment(prefix: "NewPrefix", removedPrefix: "OldPrefix"),
            cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);

        testHostResult.AssertOutputDoesNotContain("is deprecated and will be removed in a future major version");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_RemovedSynchronousWriteEnvironmentVariable_IsIgnored(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, tfm);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            null,
            CreateDiagnosticEnvironment(removedSynchronousWrite: "1"),
            cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
        testHostResult.AssertOutputDoesNotContain("is deprecated and will be removed in a future major version");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_SynchronousWriteEnvironmentVariable_EnablesSynchronousFlush(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, tfm);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            null,
            CreateDiagnosticEnvironment(synchronousWrite: "1"),
            cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern, flushType: "sync");
        testHostResult.AssertOutputDoesNotContain("is deprecated and will be removed in a future major version");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_SupportedSynchronousWriteEnvironmentVariable_IgnoresRemovedAlias(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, tfm);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);

        // The supported name requests sync flush; the removed name must have no effect.
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            null,
            CreateDiagnosticEnvironment(synchronousWrite: "1", removedSynchronousWrite: "0"),
            cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern, flushType: "sync");

        testHostResult.AssertOutputDoesNotContain("is deprecated and will be removed in a future major version");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_SupportedSynchronousWriteEnvironmentVariable_DisablesCliSynchronousFlush(string tfm)
    {
        string diagPath = Path.Combine(AssetFixture.TargetAssetPath, "bin", "Release", tfm, AggregatedConfiguration.DefaultTestResultFolderName);
        string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(diagPath, AssetName, tfm);

        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            "--diagnostic --diagnostic-synchronous-write",
            CreateDiagnosticEnvironment(synchronousWrite: "0", removedSynchronousWrite: "1"),
            cancellationToken: TestContext.CancellationToken);

        await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
        testHostResult.AssertOutputDoesNotContain("is deprecated and will be removed in a future major version");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_EnableWithEnvironmentVariables_Disable_Succeeded(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);

        TestHostResult testHostResult = await testHost.ExecuteAsync(
            "--diagnostic",
            new Dictionary<string, string?>
            {
                { EnvironmentVariableConstants.TESTINGPLATFORM_DIAGNOSTIC, "0" },
            },
            cancellationToken: TestContext.CancellationToken);
        testHostResult.AssertExitCodeIs(ExitCode.ZeroTests);
        testHostResult.AssertOutputDoesNotContain("Diagnostic file");

        testHostResult = await testHost.ExecuteAsync("--diagnostic", cancellationToken: TestContext.CancellationToken);
        testHostResult.AssertExitCodeIs(ExitCode.ZeroTests);
        testHostResult.AssertOutputContains("Diagnostic file");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenDisabled_ExtensionFactoryReceivesNoInformation(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);

        TestHostResult testHostResult = await testHost.ExecuteAsync(cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.ZeroTests);
        testHostResult.AssertOutputContains("Diagnostic service: disabled");
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenResultsDirectoryIsConfigured_ExtensionFactoryReceivesRelocatedInformation(string tfm)
    {
        string resultsDirectory = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"), tfm);
        string configFile = Path.Combine(AssetFixture.TargetAssetPath, $"{Guid.NewGuid():N}.testconfig.json");
        File.WriteAllText(
            configFile,
            $$"""
            {
              "platformOptions": {
                "resultDirectory": {{System.Text.Json.JsonSerializer.Serialize(resultsDirectory)}}
              }
            }
            """);

        try
        {
            string diagPathPattern = BuildDefaultDiagnosticFilePathPattern(resultsDirectory, AssetName, tfm);
            var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);

            TestHostResult testHostResult = await testHost.ExecuteAsync(
                $"--diagnostic --config-file \"{configFile}\"",
                cancellationToken: TestContext.CancellationToken);

            string diagnosticPath = await AssertDiagnosticReportWasGeneratedAsync(testHostResult, diagPathPattern);
            testHostResult.AssertOutputContains($"Diagnostic service: {diagnosticPath}|Trace|False");
        }
        finally
        {
            File.Delete(configFile);
        }
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_MixedLogging_HasConsistentRecordsAndActionableHeader(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        foreach (bool synchronousWrite in new[] { false, true })
        {
            string directory = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
            string mode = synchronousWrite ? "--diagnostic-synchronous-write" : string.Empty;
            TestHostResult result = await testHost.ExecuteAsync(
                $"--diagnostic --diagnostic-output-directory \"{directory}\" {mode}",
                CreateDiagnosticEnvironment(),
                cancellationToken: TestContext.CancellationToken);

            result.AssertExitCodeIs(ExitCode.ZeroTests);
            string file = Assert.ContainsSingle(Directory.GetFiles(directory, "*.diag"));
            string content = await File.ReadAllTextAsync(file, TestContext.CancellationToken);
            Assert.Contains($" INFORMATION Working directory: {testHost.DirectoryName}{Environment.NewLine}", content);
            Assert.Contains($" INFORMATION Infrastructure hang timeout: {TimeSpan.FromMinutes(5)}{Environment.NewLine}", content);
            Assert.DoesNotContain("TotalAvailableMemoryBytes(GB)", content);
            Assert.DoesNotMatchRegex(@"(?m)^\[\d{2}:\d{2}:\d{2}\.\d{3} ", content);
            MatchCollection records = Regex.Matches(content, @"(?m)^(\S+) DiagnosticAudit INFORMATION (.+)\r?$");
            Assert.HasCount(2, records);
            foreach (Match record in records)
            {
                Assert.IsTrue(DateTimeOffset.TryParseExact(record.Groups[1].Value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out _));
            }

            string expected = """
                Synchronous message: <markup> "quotes" λ
                Asynchronous message: <markup> "quotes" λ

                """;
            Assert.AreEqual(
                expected.Replace("\r\n", "\n"),
                string.Join("\n", records.Select(record => record.Groups[2].Value.TrimEnd('\r'))) + "\n");
        }
    }

    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    [TestMethod]
    public async Task Diag_WhenConfigurationIsMissing_FlushesOriginalException(string tfm)
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(AssetFixture.TargetAssetPath, AssetName, tfm);
        foreach (bool synchronousWrite in new[] { false, true })
        {
            string directory = Path.Combine(AssetFixture.TargetAssetPath, Guid.NewGuid().ToString("N"));
            string missingConfiguration = Path.Combine(directory, "missing.testconfig.json");
            string mode = synchronousWrite ? "--diagnostic-synchronous-write" : string.Empty;
            TestHostResult result = await testHost.ExecuteAsync(
                $"--diagnostic --diagnostic-output-directory \"{directory}\" --config-file \"{missingConfiguration}\" {mode}",
                CreateDiagnosticEnvironment(),
                cancellationToken: TestContext.CancellationToken);

            // The asset catches FileNotFoundException and returns this distinct code.
            Assert.AreEqual(42, result.ExitCode, result.ToString());
            string file = Assert.ContainsSingle(Directory.GetFiles(directory, "*.diag"));
            string content = await File.ReadAllTextAsync(file, TestContext.CancellationToken);
            Assert.Contains(" ERROR Test application build failed.", content);
            Assert.Contains("System.IO.FileNotFoundException:", content);
            Assert.Contains(missingConfiguration, content);
            Assert.Contains("JsonConfigurationProvider", content);
        }
    }

    private static Dictionary<string, string?> CreateDiagnosticEnvironment(
        string? prefix = null,
        string? synchronousWrite = null,
        string? removedPrefix = null,
        string? removedSynchronousWrite = null)
        => new()
        {
            [EnvironmentVariableConstants.TESTINGPLATFORM_DIAGNOSTIC] = "1",
            [EnvironmentVariableConstants.TESTINGPLATFORM_DIAGNOSTIC_VERBOSITY] = "Trace",
            [EnvironmentVariableConstants.TESTINGPLATFORM_DIAGNOSTIC_OUTPUT_DIRECTORY] = null,
            [EnvironmentVariableConstants.TESTINGPLATFORM_DIAGNOSTIC_FILE_PREFIX] = prefix,
            [EnvironmentVariableConstants.TESTINGPLATFORM_DIAGNOSTIC_SYNCHRONOUS_WRITE] = synchronousWrite,
            ["TESTINGPLATFORM_DEFAULT_HANG_TIMEOUT"] = null,
            ["TESTINGPLATFORM_DIAGNOSTIC_OUTPUT_FILEPREFIX"] = removedPrefix,
            ["TESTINGPLATFORM_DIAGNOSTIC_FILELOGGER_SYNCHRONOUSWRITE"] = removedSynchronousWrite,
        };

    private static async Task<string> AssertDiagnosticReportWasGeneratedAsync(TestHostResult testHostResult, string diagPathPattern, string level = "Trace", string flushType = "async")
    {
        testHostResult.AssertExitCodeIs(ExitCode.ZeroTests);

        string outputPattern = $"""
Diagnostic file \(level '{level}' with {flushType} flush\): {diagPathPattern}
""";
        testHostResult.AssertOutputMatchesRegex(outputPattern);
        Match match = Regex.Match(testHostResult.StandardOutput, diagPathPattern);
        Assert.IsTrue(match.Success, $"{testHostResult}\n{diagPathPattern}");

        string diagContentsPattern =
"""
.+ Microsoft.Testing.Platform.Builder.TestApplication INFORMATION Version: .+
.+ Microsoft.Testing.Platform.Builder.TestApplication INFORMATION Logging mode: .+
.+ Microsoft.Testing.Platform.Builder.TestApplication INFORMATION Logging level: .+
.+ Microsoft.Testing.Platform.Builder.TestApplication INFORMATION CreateBuilderAsync entry time: .+
.+ Microsoft.Testing.Platform.Builder.TestApplication INFORMATION PID: .+
""";
        (bool isMatch, string content) = await CheckDiagnosticContentsMatchAsync(match.Value, diagContentsPattern);
        Assert.IsTrue(isMatch, $"{content}\n{diagContentsPattern}");
        return match.Value;
    }

    private static async Task<(bool IsMatch, string Content)> CheckDiagnosticContentsMatchAsync(string path, string pattern)
    {
        using var reader = new StreamReader(path);
        string content = await reader.ReadToEndAsync();
        return (Regex.IsMatch(content, pattern), content);
    }

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        private const string TestCode = """
#file DiagnosticTest.csproj
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
        <ImplicitUsings>enable</ImplicitUsings>
        <Nullable>enable</Nullable>
        <OutputType>Exe</OutputType>
        <UseAppHost>true</UseAppHost>
        <LangVersion>preview</LangVersion>
    </PropertyGroup>
    <ItemGroup>
        <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    </ItemGroup>
</Project>

#file Program.cs
#pragma warning disable TPEXP

using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Extensions.TestFramework;
using Microsoft.Testing.Platform.Logging;
using Microsoft.Testing.Platform.Services;

public class Program
{
    public static async Task<int> Main(string[] args)
    {
        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
        builder.RegisterTestFramework(
            serviceProvider => new DiagnosticTestFrameworkCapabilities(serviceProvider.GetDiagnosticLoggingInformation()),
            (capabilities, services) => new DummyTestFramework(((DiagnosticTestFrameworkCapabilities)capabilities).DiagnosticLoggingInformation, services.GetRequiredService<ILoggerFactory>()));
        try
        {
            using ITestApplication app = await builder.BuildAsync();
            return await app.RunAsync();
        }
        catch (FileNotFoundException exception)
        {
            Console.Error.WriteLine(exception);
            return 42;
        }
    }
}

public sealed class DiagnosticTestFrameworkCapabilities(
    IDiagnosticLoggingInformation? diagnosticLoggingInformation) : ITestFrameworkCapabilities
{
    public IDiagnosticLoggingInformation? DiagnosticLoggingInformation { get; } = diagnosticLoggingInformation;

    public IReadOnlyCollection<ITestFrameworkCapability> Capabilities => [];
}

public class DummyTestFramework : ITestFramework
{
    private readonly ILogger _logger;

    public DummyTestFramework(IDiagnosticLoggingInformation? diagnosticLoggingInformation, ILoggerFactory loggerFactory)
    {
        _logger = loggerFactory.CreateLogger("DiagnosticAudit");
        Console.WriteLine(diagnosticLoggingInformation is null
            ? "Diagnostic service: disabled"
            : $"Diagnostic service: {diagnosticLoggingInformation.LogFile.FullName}|{diagnosticLoggingInformation.LogLevel}|{diagnosticLoggingInformation.SynchronousWrite}");
    }

    public string Uid => nameof(DummyTestFramework);

    public string Version => "2.0.0";

    public string DisplayName => nameof(DummyTestFramework);

    public string Description => nameof(DummyTestFramework);

    public Task<bool> IsEnabledAsync() => Task.FromResult(true);

    public Task<CreateTestSessionResult> CreateTestSessionAsync(CreateTestSessionContext context)
        => Task.FromResult(new CreateTestSessionResult() { IsSuccess = true });
    public Task<CloseTestSessionResult> CloseTestSessionAsync(CloseTestSessionContext context)
        => Task.FromResult(new CloseTestSessionResult() { IsSuccess = true });
    public async Task ExecuteRequestAsync(ExecuteRequestContext context)
    {
       _logger.LogInformation("Synchronous message: <markup> \"quotes\" \u03bb");
       await _logger.LogInformationAsync("Asynchronous message: <markup> \"quotes\" \u03bb");
       context.Complete();
    }
}
""";

        public string TargetAssetPath => GetAssetPath(AssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (AssetName, AssetName,
                TestCode
                .PatchTargetFrameworks(TargetFrameworks.All)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion));
    }

    public TestContext TestContext { get; set; }
}
