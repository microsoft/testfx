// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Extensions;

using ExecutionScope = Microsoft.VisualStudio.TestTools.UnitTesting.ExecutionScope;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel, Workers = 0)]

if (MSTest.Analyzers.Test.AnalyzerProcessCompatibilityTests.TryRunControlledChild())
{
    return 17;
}

#if MUTATION_TESTING
if (Environment.GetEnvironmentVariable("MutationTestingModule") == "global-configs-generator"
    && !args.Contains("--filter", StringComparer.Ordinal))
{
    // Stryker's MTP runner does not forward its test-case-filter option to the host.
    args = [.. args, "--filter", $"FullyQualifiedName~{typeof(MSTest.Analyzers.Test.GlobalConfigGeneratorContinuationTests).FullName}."];
}
#endif

// DebuggerUtility.AttachVSToCurrentProcess();
ITestApplicationBuilder builder = await TestApplication.CreateBuilderAsync(args);
builder.AddAffectedTestsProvider();

builder.AddMSTest(() => [Assembly.GetEntryAssembly()!]);
#if ENABLE_CODECOVERAGE
builder.AddCodeCoverageProvider();
#endif
builder.AddCrashDumpProvider();
builder.AddHangDumpProvider();
builder.AddTrxReportProvider();
builder.AddJUnitReportProvider();
builder.AddAzureDevOpsProvider();
builder.AddCtrfReportProvider();

using IDisposable? telemetry = builder.AddTestFxOpenTelemetry();

using ITestApplication app = await builder.BuildAsync();
return await app.RunAsync();
