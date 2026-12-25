// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections;
using System.Reflection;
using System.Runtime.InteropServices;

using Microsoft.Testing.Extensions.MSBuild;
using Microsoft.Testing.Platform.CommandLine;
using Microsoft.Testing.Platform.Configurations;
using Microsoft.Testing.Platform.Extensions.CommandLine;

using Moq;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class MSBuildLifecycleCallbacksTests
{
    private const string MSBuildNodeOptionKey = "internal-msbuild-node";

    [TestMethod]
    public void GetCommandLineOptions_InternalMSBuildNodeOption_IsHiddenAndBuiltIn()
    {
        MSBuildCommandLineProvider provider = new();

        CommandLineOption option = Assert.ContainsSingle(provider.GetCommandLineOptions());

        Assert.AreEqual("MSBuildCommandLineProvider", provider.Uid);
        Assert.AreEqual(MSBuildNodeOptionKey, option.Name);
        Assert.IsTrue(option.IsHidden);
        bool isBuiltIn = (bool)typeof(CommandLineOption)
            .GetProperty("IsBuiltIn", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(option)!;
        Assert.IsTrue(isBuiltIn);
    }

    [TestMethod]
    public void TimeoutHelper_DefaultsAreInitializedAndConsistent()
    {
        Type timeoutType = typeof(MSBuildCommandLineProvider).Assembly.GetType(
            "Microsoft.Testing.Platform.Helpers.TimeoutHelper",
            throwOnError: true)!;
        var timeout = (TimeSpan)timeoutType.GetProperty("DefaultHangTimeSpanTimeout")!.GetValue(null)!;
        double timeoutSeconds = (double)timeoutType.GetProperty("DefaultHangTimeoutSeconds")!.GetValue(null)!;

        Assert.IsGreaterThan(TimeSpan.Zero, timeout);
        Assert.AreEqual(timeout.TotalSeconds, timeoutSeconds);
    }

    [DataRow("2", "Seconds", 2d)]
    [DataRow("2m", "Seconds", 120d)]
    [TestMethod]
    public void TimeSpanParser_TryParse_UsesProvidedDefaultUnitOrExplicitSuffix(
        string input,
        string defaultUnitName,
        double expectedSeconds)
    {
        Assembly extensionAssembly = typeof(MSBuildCommandLineProvider).Assembly;
        Type parserType = extensionAssembly.GetType(
            "Microsoft.Testing.Platform.Helpers.TimeSpanParser",
            throwOnError: true)!;
        Type defaultUnitType = extensionAssembly.GetType(
            "Microsoft.Testing.Platform.Helpers.TimeSpanDefaultUnit",
            throwOnError: true)!;
        MethodInfo tryParse = parserType
            .GetMethods(BindingFlags.Static | BindingFlags.Public)
            .Single(method => method.Name == "TryParse" && method.GetParameters().Length == 3);
        object defaultUnit = Enum.Parse(defaultUnitType, defaultUnitName);
        object?[] arguments = [input, defaultUnit, TimeSpan.Zero];

        bool success = (bool)tryParse.Invoke(null, arguments)!;
        var result = (TimeSpan)arguments[2]!;

        Assert.IsTrue(success);
        Assert.AreEqual(TimeSpan.FromSeconds(expectedSeconds), result);
    }

    [TestMethod]
    public async Task TestApplicationLifecycle_BeforeRunAsync_Throws_WhenPipeOptionIsMissing()
    {
        MSBuildTestApplicationLifecycleCallbacks sut = new(CreateConfiguration(), CreateOptionsMissingPipeName());

        InvalidOperationException exception = await ThrowingAssert.ThrowsInvalidOperationAsync(() => sut.BeforeRunAsync(CancellationToken.None));

        Assert.Contains($"missing {MSBuildNodeOptionKey}", exception.Message);
    }

    [TestMethod]
    public async Task TestApplicationLifecycle_BeforeRunAsync_Throws_WhenPipeOptionArgumentIsInvalid()
    {
        MSBuildTestApplicationLifecycleCallbacks sut = new(CreateConfiguration(), CreateOptionsWithInvalidPipeName());

        InvalidOperationException exception = await ThrowingAssert.ThrowsInvalidOperationAsync(() => sut.BeforeRunAsync(CancellationToken.None));

        Assert.Contains($"missing argument for {MSBuildNodeOptionKey}", exception.Message);
    }

    [TestMethod]
    public async Task OrchestratorLifecycle_BeforeRunAsync_Throws_WhenPipeOptionIsMissing()
    {
        MSBuildOrchestratorLifetime sut = new(CreateConfiguration(), CreateOptionsMissingPipeName());

        InvalidOperationException exception = await ThrowingAssert.ThrowsInvalidOperationAsync(() => sut.BeforeRunAsync(CancellationToken.None));

        Assert.Contains($"missing {MSBuildNodeOptionKey}", exception.Message);
    }

    [TestMethod]
    public async Task OrchestratorLifecycle_BeforeRunAsync_Throws_WhenPipeOptionArgumentIsInvalid()
    {
        MSBuildOrchestratorLifetime sut = new(CreateConfiguration(), CreateOptionsWithInvalidPipeName());

        InvalidOperationException exception = await ThrowingAssert.ThrowsInvalidOperationAsync(() => sut.BeforeRunAsync(CancellationToken.None));

        Assert.Contains($"missing argument for {MSBuildNodeOptionKey}", exception.Message);
    }

    [TestMethod]
    public async Task PipeFixture_UsesUniqueNamesWithinMacOSSocketPathLimit()
    {
        await using MSBuildPipeFixture first = new();
        await using MSBuildPipeFixture second = new();
        const string macOSTemporaryDirectory = "/var/folders/xx/0123456789012345678901234567890/T/";
        const int maximumSocketPathLength = 103;

        Assert.AreNotEqual(first.PipeName, second.PipeName);

        // .NET adds CoreFxPipe_ beneath the temporary directory for relative pipe names on Unix.
        Assert.IsLessThanOrEqualTo(
            maximumSocketPathLength,
            Encoding.UTF8.GetByteCount($"{macOSTemporaryDirectory}CoreFxPipe_{first.PipeName}"));
        Assert.IsLessThanOrEqualTo(
            maximumSocketPathLength,
            Encoding.UTF8.GetByteCount($"{macOSTemporaryDirectory}CoreFxPipe_{second.PipeName}"));
    }

    [TestMethod]
    [DataRow(true, true)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(false, false)]
    public async Task Lifecycle_IsEnabledAndAfterRun_DependOnlyOnOptionAndDoNotOpenPipe(bool testApplication, bool optionSet)
    {
        Mock<ICommandLineOptions> options = new(MockBehavior.Strict);
        options.Setup(x => x.IsOptionSet(MSBuildNodeOptionKey)).Returns(optionSet);
        using MSBuildTestApplicationLifecycleCallbacks host = new(CreateConfiguration(), options.Object);
        MSBuildLifecycleCallbacksBase lifecycle = testApplication
            ? host
            : new MSBuildOrchestratorLifetime(CreateConfiguration(), options.Object);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.AreEqual(optionSet, await lifecycle.IsEnabledAsync());
        await lifecycle.AfterRunAsync(exitCode: 1, cancellation.Token);
        await lifecycle.AfterRunAsync(exitCode: 0, CancellationToken.None);

        Assert.IsNull(host.PipeClient);
        options.VerifyAll();
        options.VerifyNoOtherCalls();
    }

    [TestMethod]
    [DataRow(true, "null")]
    [DataRow(true, "empty")]
    [DataRow(true, "null-element")]
    [DataRow(true, "multiple")]
    [DataRow(false, "null")]
    [DataRow(false, "empty")]
    [DataRow(false, "null-element")]
    [DataRow(false, "multiple")]
    public async Task Lifecycle_BeforeRunAsync_InvalidArgumentCardinality_RejectsBeforeCreatingPipe(bool testApplication, string argumentShape)
    {
        string[]? arguments = argumentShape switch
        {
            "null" => null,
            "empty" => [],
            "null-element" => [null!],
            "multiple" => ["first-pipe", "second-pipe"],
            _ => throw new ArgumentOutOfRangeException(nameof(argumentShape)),
        };
        ICommandLineOptions options = CreateOptions(arguments);
        using MSBuildTestApplicationLifecycleCallbacks host = new(CreateConfiguration(), options);
        Task beforeRun = testApplication
            ? host.BeforeRunAsync(CancellationToken.None)
            : new MSBuildOrchestratorLifetime(CreateConfiguration(), options).BeforeRunAsync(CancellationToken.None);

        InvalidOperationException exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => beforeRun);

        Assert.AreEqual($"MSBuild pipe name not found in the command line, missing argument for {MSBuildNodeOptionKey}", exception.Message);
        Assert.IsNull(host.PipeClient);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Lifecycle_CreatePipeClient_RegistersExactlyTheSerializersNeededByItsRole(bool testApplication)
    {
        string pipeName = $"testfx-msbuild-unit-{Guid.NewGuid():N}";
        using MSBuildTestApplicationLifecycleCallbacks host = new(CreateConfiguration(), CreateOptions([pipeName]));
        MSBuildLifecycleCallbacksBase lifecycle = testApplication
            ? host
            : new MSBuildOrchestratorLifetime(CreateConfiguration(), CreateOptions([pipeName]));
        MethodInfo createPipe = typeof(MSBuildLifecycleCallbacksBase).GetMethod("CreatePipeClient", BindingFlags.Instance | BindingFlags.NonPublic)!;

        // The IPC implementation is source-linked into multiple assemblies; inspect this extension's copy.
        using var client = (IDisposable)createPipe.Invoke(lifecycle, null)!;

        Assert.AreEqual(pipeName, client.GetType().GetProperty("PipeName")!.GetValue(client));
        Assert.IsFalse((bool)client.GetType().GetProperty("IsConnected")!.GetValue(client)!);
        Type registryType = typeof(MSBuildCommandLineProvider).Assembly.GetType("Microsoft.Testing.Platform.IPC.NamedPipeBase", throwOnError: true)!;
        var serializers = (IDictionary)registryType.GetField("_typeSerializer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(client)!;
        string[] registeredTypes = serializers.Keys.Cast<Type>().Select(type => type.Name).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        string[] expectedTypes = testApplication
            ? ["FailedTestInfoRequest", "ModuleInfoRequest", "RunSummaryInfoRequest", "VoidResponse"]
            : ["ModuleInfoRequest", "VoidResponse"];

        Assert.AreSequenceEqual(expectedTypes, registeredTypes);
        foreach (DictionaryEntry entry in serializers)
        {
            string serializerName = entry.Value!.GetType().Name;
            string expectedSerializerName = $"{((Type)entry.Key).Name}Serializer";
            Assert.AreEqual(expectedSerializerName, serializerName);
        }

        Assert.IsNull(host.PipeClient, "Creating a client alone must not publish it as an initialized lifecycle connection.");
    }

    [TestMethod]
    public void TestApplicationLifecycle_DisposeBeforeInitialization_IsIdempotent()
    {
        using MSBuildTestApplicationLifecycleCallbacks lifecycle = new(CreateConfiguration(), CreateOptionsMissingPipeName());

        lifecycle.Dispose();
        lifecycle.Dispose();

        Assert.IsNull(lifecycle.PipeClient);
    }

    [TestMethod]
    public async Task OrchestratorLifecycle_BeforeRunAsync_SendsModuleInfoAndClosesItsConnection()
    {
        await using MSBuildPipeFixture peer = new();
        using CancellationTokenSource operation = new(MSBuildPipeFixture.OperationLimit);
        Mock<IConfiguration> configuration = new(MockBehavior.Strict);
        configuration.Setup(x => x["platformOptions:resultDirectory"]).Returns("orchestrator-results");
        MSBuildOrchestratorLifetime lifecycle = new(configuration.Object, CreateOptions([peer.PipeName]));

        await lifecycle.BeforeRunAsync(operation.Token);
        await peer.WaitForDisconnectAsync();

        MSBuildModuleInfo module = Assert.ContainsSingle(peer.Received<MSBuildModuleInfo>());
        Assert.AreEqual(RuntimeInformation.FrameworkDescription, module.FrameworkDescription);
        Assert.AreEqual(RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(), module.ProcessArchitecture);
        Assert.AreEqual("orchestrator-results", module.TestResultFolder);
        Assert.IsEmpty(peer.Received<MSBuildFailureInfo>());
        Assert.IsEmpty(peer.Received<MSBuildSummaryInfo>());
        configuration.VerifyAll();
    }

    [TestMethod]
    public async Task TestApplicationLifecycle_BeforeRunAsync_SendsModuleInfoAndRetainsConnectionUntilDisposed()
    {
        await using MSBuildPipeFixture peer = new();
        using CancellationTokenSource operation = new(MSBuildPipeFixture.OperationLimit);
        Mock<IConfiguration> configuration = new(MockBehavior.Strict);
        configuration.Setup(x => x["platformOptions:resultDirectory"]).Returns("application-results");
        using MSBuildTestApplicationLifecycleCallbacks lifecycle = new(configuration.Object, CreateOptions([peer.PipeName]));

        await lifecycle.BeforeRunAsync(operation.Token);

        MSBuildModuleInfo module = Assert.ContainsSingle(peer.Received<MSBuildModuleInfo>());
        Assert.AreEqual(RuntimeInformation.FrameworkDescription, module.FrameworkDescription);
        Assert.AreEqual(RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(), module.ProcessArchitecture);
        Assert.AreEqual("application-results", module.TestResultFolder);
        object client = typeof(MSBuildTestApplicationLifecycleCallbacks).GetProperty(nameof(lifecycle.PipeClient))!.GetValue(lifecycle)!;
        Assert.IsTrue((bool)client.GetType().GetProperty("IsConnected")!.GetValue(client)!);

        lifecycle.Dispose();
        lifecycle.Dispose();
        await peer.WaitForDisconnectAsync();
        configuration.VerifyAll();
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task BeforeRunAsync_WhenConnectionIsPending_DoesNotPostToCallingContext(bool testApplication)
    {
        string pipeName = Guid.NewGuid().ToString("N");
        using CancellationTokenSource operation = new(MSBuildPipeFixture.OperationLimit);
        IConfiguration configuration = Mock.Of<IConfiguration>(x => x["platformOptions:resultDirectory"] == "results");
        using MSBuildTestApplicationLifecycleCallbacks host = new(configuration, CreateOptions([pipeName]));
        RecordingSynchronizationContext context = new();

        Task beforeRun = context.Start(() => testApplication
            ? host.BeforeRunAsync(operation.Token)
            : new MSBuildOrchestratorLifetime(configuration, CreateOptions([pipeName])).BeforeRunAsync(operation.Token));
        bool wasPendingBeforeConnection = !beforeRun.IsCompleted;
        MSBuildPipeFixture peer;
        try
        {
            peer = new(pipeName);
        }
        catch
        {
            await operation.CancelAsync();
            try
            {
                await beforeRun;
            }
            catch (OperationCanceledException) when (beforeRun.IsCanceled)
            {
                // The connection was canceled during setup cleanup; report the original setup failure.
            }

            throw;
        }

        await using (peer)
        {
            await beforeRun;
            Assert.IsTrue(wasPendingBeforeConnection);
            Assert.ContainsSingle(peer.Received<MSBuildModuleInfo>());
            Assert.AreEqual(0, context.PostCount);
        }
    }

    [TestMethod]
    [DataRow(true, DisplayName = "Canceled application connection")]
    [DataRow(false, DisplayName = "Canceled orchestrator connection")]
    public async Task Lifecycle_BeforeRunAsync_CanceledConnection_DoesNotSendModuleInfo(bool testApplication)
    {
        await using MSBuildPipeFixture peer = new();
        using CancellationTokenSource operation = new();
        operation.Cancel();
        Mock<IConfiguration> configuration = new(MockBehavior.Strict);
        using MSBuildTestApplicationLifecycleCallbacks host = new(configuration.Object, CreateOptions([peer.PipeName]));
        Task beforeRun = testApplication
            ? host.BeforeRunAsync(operation.Token)
            : new MSBuildOrchestratorLifetime(configuration.Object, CreateOptions([peer.PipeName])).BeforeRunAsync(operation.Token);

        await Assert.ThrowsAsync<OperationCanceledException>(() => beforeRun);

        Assert.IsEmpty(peer.Received<MSBuildModuleInfo>());
        configuration.VerifyNoOtherCalls();
    }

    private static IConfiguration CreateConfiguration() => Mock.Of<IConfiguration>();

    private static ICommandLineOptions CreateOptions(string[]? arguments)
    {
        Mock<ICommandLineOptions> options = new(MockBehavior.Strict);
        options.Setup(x => x.TryGetOptionArgumentList(MSBuildNodeOptionKey, out arguments)).Returns(true);
        return options.Object;
    }

    private static ICommandLineOptions CreateOptionsMissingPipeName()
    {
        Mock<ICommandLineOptions> commandLineOptions = new();
        string[]? msbuildInfo = null;
        commandLineOptions.Setup(x => x.TryGetOptionArgumentList(MSBuildNodeOptionKey, out msbuildInfo))
            .Returns(false);

        return commandLineOptions.Object;
    }

    private static ICommandLineOptions CreateOptionsWithInvalidPipeName()
    {
        Mock<ICommandLineOptions> commandLineOptions = new();
        string[]? msbuildInfo = [string.Empty];
        commandLineOptions.Setup(x => x.TryGetOptionArgumentList(MSBuildNodeOptionKey, out msbuildInfo))
            .Returns(true);

        return commandLineOptions.Object;
    }

    private static class ThrowingAssert
    {
        public static async Task<InvalidOperationException> ThrowsInvalidOperationAsync(Func<Task> action)
        {
            try
            {
                await action();
            }
            catch (InvalidOperationException ex)
            {
                return ex;
            }

            Assert.Fail("Expected InvalidOperationException to be thrown.");
            return null!;
        }
    }
}
