// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class DiagnosticUnhandledExceptionLifecycleTests : AcceptanceTestBase<DiagnosticUnhandledExceptionLifecycleTests.TestAssetFixture>
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public async Task Diagnostic_WhenCapabilitiesFactoryFailsAfterUnhandledExceptionSubscription_ExitPolicyRemainsSafe()
    {
        var testHost = TestInfrastructure.TestHost.LocateFrom(
            AssetFixture.TargetAssetPath,
            "DiagnosticUnhandledExceptionLifecycle",
            TargetFrameworks.NetCurrent);
        using TempDirectory clone = new();
        testHost = await CloneTestHostAsync(testHost, clone, "DiagnosticUnhandledExceptionLifecycle");

        string diagnosticsDirectory = Path.Combine(testHost.DirectoryName, "diagnostics");
        TestHostResult result = await testHost.ExecuteAsync(
            $"--diagnostic --diagnostic-synchronous-write --diagnostic-output-directory \"{diagnosticsDirectory}\"",
            environmentVariables: new()
            {
                [EnvironmentVariableConstants.TESTINGPLATFORM_EXIT_PROCESS_ON_UNHANDLED_EXCEPTION] = "1",
                // Bound the file logger's semaphore wait; its default timeout is five minutes.
                [EnvironmentVariableConstants.TESTINGPLATFORM_DEFAULT_HANG_TIMEOUT] = "15s",
            },
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIsNot(ExitCode.Success);
        result.AssertOutputDoesNotContain("FINALIZER_PROCESSING_TIMEOUT");
        result.AssertOutputContains("BUILD_EXCEPTION_CAUGHT");
        result.AssertOutputContains("[UnhandledExceptionHandler.OnTaskSchedulerUnobservedTaskException(testhost controller workflow)]");
        result.AssertOutputContains("post-build-unhandled");
        result.AssertOutputDoesNotContain("ObjectDisposedException");

        string diagnosticFile = Assert.ContainsSingle(Directory.GetFiles(diagnosticsDirectory, "*.diag"));
        string diagnosticLog = File.ReadAllText(diagnosticFile);
        Assert.Contains("Test application build failed.", diagnosticLog);
        Assert.Contains("capabilities-factory-failure", diagnosticLog);
        Assert.Contains("Infrastructure hang timeout: 00:00:15", diagnosticLog);
    }

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        private const string AssetName = "DiagnosticUnhandledExceptionLifecycle";

        private const string Sources = """
#file DiagnosticUnhandledExceptionLifecycle.csproj

<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
    <OutputType>Exe</OutputType>
    <UseAppHost>true</UseAppHost>
    <Nullable>enable</Nullable>
    <LangVersion>preview</LangVersion>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
  </ItemGroup>
</Project>

#file Program.cs
using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Testing.Platform.Builder;
using Microsoft.Testing.Platform.Capabilities.TestFramework;
using Microsoft.Testing.Platform.Extensions.TestFramework;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
        builder.RegisterTestFramework(
            _ => throw new InvalidOperationException("capabilities-factory-failure"),
            (_, _) => throw new InvalidOperationException("The framework factory must not run."));

        try
        {
            await builder.BuildAsync();
        }
        catch (InvalidOperationException exception) when (exception.Message == "capabilities-factory-failure")
        {
            Console.WriteLine("BUILD_EXCEPTION_CAUGHT");
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            Task unobservedTask = Task.Run(() => throw new InvalidOperationException("post-build-unhandled"));
            while (!unobservedTask.IsCompleted)
            {
                Thread.Yield();
            }

            unobservedTask = null!;
            const int finalizerProcessingTimeoutSeconds = 15;
            // An exception escaping the unobserved-task handler can strand the finalizer thread.
            ManualResetEventSlim finalizerProcessingCompleted = new();
            Thread finalizerThread = new(() =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                finalizerProcessingCompleted.Set();
            })
            {
                IsBackground = true,
            };
            finalizerThread.Start();
            if (!finalizerProcessingCompleted.Wait(TimeSpan.FromSeconds(finalizerProcessingTimeoutSeconds)))
            {
                Console.WriteLine("FINALIZER_PROCESSING_TIMEOUT");
                Console.Out.Flush();
                Environment.FailFast("Finalizer processing did not complete within the test asset bound.");
            }
        }

        return 0;
    }
}
""";

        public string TargetAssetPath => GetAssetPath(AssetName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate()
            => (
                AssetName,
                AssetName,
                Sources
                    .PatchTargetFrameworks(TargetFrameworks.All)
                    .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion));
    }
}
