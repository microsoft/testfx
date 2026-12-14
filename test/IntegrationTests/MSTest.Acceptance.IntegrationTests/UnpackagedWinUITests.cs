// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;
using Microsoft.Testing.Platform.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

/// <summary>
/// End-to-end coverage for testing an <b>unpackaged</b> WinUI 3 app
/// (<c>&lt;WindowsPackageType&gt;None&lt;/WindowsPackageType&gt;</c>) on Microsoft.Testing.Platform — the
/// scenario tracked by <see href="https://github.com/microsoft/testfx/issues/2784"/>. Unlike
/// <see cref="WinUITests"/>, which only checks that the WinUI-flavored MSTest assemblies load, these
/// assets reference the real <c>Microsoft.WindowsAppSDK</c>, so the produced apps are actual WinUI apps
/// with no package identity.
/// </summary>
/// <remarks>
/// <para>
/// The two hosting shapes are covered separately because they take different code paths:
/// </para>
/// <list type="bullet">
///   <item>
///     <description>
///     <b>Self-hosted</b> — the WinUI app is itself the test host and has already called
///     <c>Application.Start</c>, so it publishes its dispatcher through
///     <c>UITestMethodAttribute.DispatcherQueue</c>. <c>WinUITestTarget</c> must not be used here: it
///     would make the attribute call <c>Application.Start</c> a second time in the same process.
///     </description>
///   </item>
///   <item>
///     <description>
///     <b>WinUITestTarget</b> — the test host is an ordinary executable and the attribute starts the
///     application itself. This is the path that owns application startup, and hence the one that can
///     fail while bringing it up.
///     </description>
///   </item>
/// </list>
/// <para>
/// Both assets are built with the dotnet muxer like every other acceptance asset, so these tests run on
/// any Windows leg. (Older Windows App SDK releases needed the MrtCore PRI MSBuild tasks that ship with
/// Visual Studio; the version pinned below builds fine without them.)
/// </para>
/// <para>
/// Every run is bounded by an explicit timeout, because the failure mode
/// <see cref="WinUITestTarget_WhenApplicationConstructorThrows_FailsInsteadOfHanging"/> guards against is
/// a <em>hang</em>, which would otherwise stall the job instead of failing it.
/// </para>
/// </remarks>
[TestClass]
[OSCondition(OperatingSystems.Windows, IgnoreMessage = "WinUI is Windows-only.")]
public sealed class UnpackagedWinUITests : AcceptanceTestBase<NopAssetFixture>
{
    private const string TargetFramework = "net10.0-windows10.0.19041.0";

    // Self-contained deployment of the Windows App SDK needs an explicit RID; it also puts the build
    // output under a RID-specific folder, which BuildAssetAsync accounts for.
    private const string RuntimeIdentifier = "win-x64";

    // The Windows App SDK version the assets build against, kept in one place so both assets stay in sync.
    // Must stay at or above the release that builds without the Visual Studio MrtCore PRI tasks.
    private const string WindowsAppSdkVersion = "1.8.251106002";
    private const string WindowsSdkBuildToolsVersion = "10.0.26100.7175";

    private const string ThrowingConstructorMessage = "Application constructor failed on purpose";

    // Bounds every child process so a regression of the deadlock fix in UITestMethodAttribute surfaces as
    // a test failure instead of stalling the whole job.
    private static readonly TimeSpan ExecutionTimeout = TimeSpan.FromMinutes(5);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [TestCategory("WindowsApplicationModel")]
    public async Task SelfHostedUnpackagedWinUI_RunsTests_AndProcessExits()
    {
        const string AssetName = "SelfHostedWinUITests";

        using TestAsset testAsset = await GenerateAssetAsync(AssetName, SelfHostedSourceCode);
        string testHostDirectory = await BuildAssetAsync(AssetName, testAsset);

        string[] cultures = ["cs", "de", "es", "fr", "it", "ja", "ko", "pl", "pt-BR", "ru", "tr", "zh-Hans", "zh-Hant"];
        string[] resourceAssemblies = ["MSTest.TestAdapter.resources.dll", "MSTestAdapter.PlatformServices.resources.dll"];
        foreach (string culture in cultures)
        {
            foreach (string assembly in resourceAssemblies)
            {
                string satellitePath = Path.Combine(testHostDirectory, culture, assembly);
                Assert.IsTrue(File.Exists(satellitePath), $"Expected the localized adapter assembly '{satellitePath}'.");
            }
        }

        TestHostResult testHostResult = await ExecuteBoundedAsync(
            TestHost.LocateFrom(testHostDirectory, AssetName),
            "--filter FullyQualifiedName~TestClass1");

        // The unpackaged host runs assembly initialization and ordinary async tests off the dispatcher,
        // while [UITestMethod] resumes on it after an await.
        // The self-hosted app owns the UI loop and must call Exit after the platform run completes.
        testHostResult.AssertExitCodeIs(ExitCode.Success);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 3, skipped: 0);
    }

    [TestMethod]
    [DataRow("Rooting")]
    [DataRow("ReflectionFree")]
    public async Task SelfHostedUnpackagedWinUI_NativeAot_RunsWithoutTestAssemblyFile(string sourceGenMode)
    {
        const string AssetName = "NativeAotWinUITests";
        using TestAsset testAsset = await GenerateAssetAsync(AssetName, SelfHostedSourceCode, sourceGenMode);
        DotnetMuxerResult publish = await DotnetCli.RunAsync(
            // The SDK's optimized Native AOT publish skips Build, so Windows App SDK never generates the app's PRI.
            "publish -c Release -p:UseOptimizedPublish=false -bl:{}",
            workingDirectory: testAsset.TargetAssetPath,
            // WinUI currently emits trim warnings; this regression checks runtime discovery, not warning-free publishing.
            warnAsError: false,
            cancellationToken: TestContext.CancellationToken);
        publish.AssertExitCodeIs(0);
        publish.AssertOutputContains("Generating native code");

        string buildDirectory = Path.Combine(testAsset.TargetAssetPath, "bin", "Release", TargetFramework, RuntimeIdentifier);
        string publishDirectory = Path.Combine(buildDirectory, "publish");
        Assert.IsFalse(File.Exists(Path.Combine(publishDirectory, AssetName + ".dll")));

        // Windows App SDK does not copy the app's PRI into the Native AOT publish layout.
        // Supply the XAML resources, but deliberately leave the IL test assembly absent.
        File.Copy(Path.Combine(buildDirectory, AssetName + ".pri"), Path.Combine(publishDirectory, AssetName + ".pri"), overwrite: true);

        TestHostResult result = await ExecuteBoundedAsync(
            TestHost.LocateFrom(publishDirectory, AssetName),
            "--filter FullyQualifiedName~TestClass1 --report-trx --report-trx-filename native-aot.trx");
        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContainsSummary(failed: 0, passed: 3, skipped: 0);

        string reportPath = Assert.ContainsSingle(Directory.GetFiles(testAsset.TargetAssetPath, "native-aot.trx", SearchOption.AllDirectories));
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var report = XDocument.Load(reportPath);
        Assert.AreSequenceEqual(
            [
                "PlainTestMethod_CanCallWindowsAppSdkWinRT:Passed",
                "PlainTestMethod_Runs:Passed",
                "UITestMethod_RunsOnUIThread:Passed",
            ],
            report.Descendants(ns + "UnitTestResult")
                .Select(test => $"{test.Attribute("testName")!.Value}:{test.Attribute("outcome")!.Value}")
                .Order(StringComparer.Ordinal));
    }

    [TestMethod]
    [TestCategory("WindowsApplicationModel")]
    [MemberCondition(
        typeof(AcceptanceTestBase),
        nameof(AcceptanceTestBase.IsWindowsApplicationModelTestEnvironment),
        IgnoreMessage = "Requires an interactive Windows application-model test environment.")]
    public async Task SelfHostedUnpackagedWinUI_WithTimeout_PreservesUIThread()
    {
        const string AssetName = "WinUITimeoutTests";
        using TestAsset testAsset = await GenerateAssetAsync(AssetName, SelfHostedSourceCode);
        string testHostDirectory = await BuildAssetAsync(AssetName, testAsset);

        TestHostResult result = await ExecuteBoundedAsync(
            TestHost.LocateFrom(testHostDirectory, AssetName),
            "--filter FullyQualifiedName~UITimeoutTestClass&Name!=UITestMethodWithTimeout_ReportsTimeout");

        result.AssertExitCodeIs(ExitCode.Success);
        result.AssertOutputContainsSummary(failed: 0, passed: 4, skipped: 0);
    }

    [TestMethod]
    [TestCategory("WindowsApplicationModel")]
    [MemberCondition(
        typeof(AcceptanceTestBase),
        nameof(AcceptanceTestBase.IsWindowsApplicationModelTestEnvironment),
        IgnoreMessage = "Requires an interactive Windows application-model test environment.")]
    public async Task SelfHostedUnpackagedWinUI_WithTimeout_ReportsTimeoutAndCompletesCleanup()
    {
        const string AssetName = "WinUITimeoutCleanupTests";
        using TestAsset testAsset = await GenerateAssetAsync(AssetName, SelfHostedSourceCode);
        string testHostDirectory = await BuildAssetAsync(AssetName, testAsset);

        TestHostResult result = await ExecuteBoundedAsync(
            TestHost.LocateFrom(testHostDirectory, AssetName),
            "--filter Name=UITestMethodWithTimeout_ReportsTimeout");

        result.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        result.AssertOutputContainsSummary(failed: 1, passed: 0, skipped: 0);
        result.AssertOutputContains("Test 'UITestMethodWithTimeout_ReportsTimeout' timed out after 1000ms");
        result.AssertOutputContains("Timed out UI work completed.");
        result.AssertOutputContains("UI test cleanup completed.");
    }

    [TestMethod]
    public async Task WinUITestTarget_WhenApplicationConstructorThrows_FailsInsteadOfHanging()
    {
        const string AssetName = "WinUITestTargetFailureTests";

        // Regression test for the deadlock in UITestMethodAttribute.InitializeApplication: a failure while
        // bringing the application up used to be swallowed, leaving the TaskCompletionSource incomplete so
        // the blocking wait never returned and the run hung with no diagnostic at all. The same swallow hid
        // a failed Windows App SDK bootstrap in an unpackaged app; a throwing constructor is the
        // deterministic way to reach that catch block.
        using TestAsset testAsset = await GenerateAssetAsync(AssetName, WinUITestTargetSourceCode);
        string testHostDirectory = await BuildAssetAsync(AssetName, testAsset);
        TestHostResult testHostResult = await ExecuteBoundedAsync(TestHost.LocateFrom(testHostDirectory, AssetName));

        // The run has to finish and report a failed test rather than block forever, and the original
        // exception message has to reach the output so the cause is diagnosable. Asserting the message
        // (not just the exit code) is what proves the reflection wrapper is unwrapped: without that the
        // user would only see "Exception has been thrown by the target of an invocation".
        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);
        testHostResult.AssertOutputContains(ThrowingConstructorMessage);
    }

    /// <summary>
    /// Runs the test host under <see cref="ExecutionTimeout"/>. The failure these tests guard against is
    /// a <em>hang</em>, and a bare cancellation surfaces only as <c>TaskCanceledException</c> from
    /// <c>WaitForExitAsync</c> with no indication of what the app was doing, so the timeout is turned
    /// into a message that names the likely cause instead.
    /// </summary>
    private async Task<TestHostResult> ExecuteBoundedAsync(TestHost testHost, string arguments = "")
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        cancellation.CancelAfter(ExecutionTimeout);
        try
        {
            return await testHost.ExecuteAsync(arguments, cancellationToken: cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested && !TestContext.CancellationToken.IsCancellationRequested)
        {
            Assert.Fail(
                $"The WinUI test host did not exit within {ExecutionTimeout}. Check Windows App SDK startup, " +
                "whether the platform blocked the UI dispatcher during execution, and whether the app exited after the run.");
            throw; // Unreachable: Assert.Fail always throws.
        }
    }

    private static Task<TestAsset> GenerateAssetAsync(string assetName, string sourceCode, string sourceGenMode = "")
        => TestAsset.GenerateAssetAsync(
            assetName,
            sourceCode
                .PatchCodeWithReplace("$AssetName$", assetName)
                .PatchCodeWithReplace("$TargetFramework$", TargetFramework)
                .PatchCodeWithReplace("$RuntimeIdentifier$", RuntimeIdentifier)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion)
                .PatchCodeWithReplace("$WindowsAppSdkVersion$", WindowsAppSdkVersion)
                .PatchCodeWithReplace("$WindowsSdkBuildToolsVersion$", WindowsSdkBuildToolsVersion)
                .PatchCodeWithReplace("$NativeAotProperties$", sourceGenMode.Length == 0 ? string.Empty : $"""
                    <PublishAot>true</PublishAot>
                    <MSTestSourceGenMode>{sourceGenMode}</MSTestSourceGenMode>
                    """)
                .PatchCodeWithReplace("$NativeAotReferences$", sourceGenMode.Length == 0 ? string.Empty : $"""
                    <PackageReference Include="MSTest.SourceGeneration" Version="{MSTestSourceGenerationVersion}" />
                    <PackageReference Include="Microsoft.Testing.Extensions.TrxReport" Version="{MicrosoftTestingPlatformVersion}" />
                    """)
                .PatchCodeWithReplace("$ThrowingConstructorMessage$", ThrowingConstructorMessage));

    /// <summary>
    /// Builds the asset and returns the directory holding the produced executable.
    /// </summary>
    private async Task<string> BuildAssetAsync(string assetName, TestAsset testAsset)
    {
        CancellationToken cancellationToken = TestContext.CancellationToken;

        string project = Path.Combine(testAsset.TargetAssetPath, $"{assetName}.csproj");
        DotnetMuxerResult buildResult = await DotnetCli.RunAsync(
            $"build \"{project}\" -c Release -bl:{{}}",
            workingDirectory: testAsset.TargetAssetPath,
            failIfReturnValueIsNotZero: false,
            cancellationToken: cancellationToken);
        Assert.AreEqual(0, buildResult.ExitCode, $"Building the unpackaged WinUI asset failed.{Environment.NewLine}{buildResult}");

        string testHostDirectory = Path.Combine(testAsset.TargetAssetPath, "bin", "Release", TargetFramework, RuntimeIdentifier);
        Assert.IsTrue(
            Directory.Exists(testHostDirectory),
            $"Expected the built unpackaged WinUI app under '{testHostDirectory}'.");

        return testHostDirectory;
    }

    /// <summary>
    /// The self-hosted shape: the WinUI app owns the entry point, starts the platform from
    /// <c>OnLaunched</c>, and publishes its own dispatcher queue for <c>[UITestMethod]</c>.
    /// </summary>
    private const string SelfHostedSourceCode = """
#file $AssetName$.csproj
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$TargetFramework$</TargetFramework>
    <TargetPlatformMinVersion>10.0.17763.0</TargetPlatformMinVersion>
    <UseWinUI>true</UseWinUI>
    <Nullable>enable</Nullable>

    <!-- The setting under test: run without MSIX package identity. -->
    <WindowsPackageType>None</WindowsPackageType>
    <EnableMsixTooling>false</EnableMsixTooling>

    <!--
      Carry the Windows App SDK with the app. A framework-dependent unpackaged app resolves the runtime
      through the bootstrapper, which needs that runtime installed on the machine and blocks on a dialog
      when it is missing, so on an agent without it the app hangs before it can report anything. Self-
      contained removes both the machine dependency and the bootstrapper, letting these tests run
      anywhere. What is under test here (no package identity, WinUI hosting MTP, [UITestMethod] on the UI
      thread, process exit) does not depend on how the runtime is deployed.
    -->
    <RuntimeIdentifier>$RuntimeIdentifier$</RuntimeIdentifier>
    <WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>

    <EnableMSTestRunner>true</EnableMSTestRunner>

    <!-- The WinUI app owns its entry point (generated from the ApplicationDefinition below). -->
    <GenerateTestingPlatformEntryPoint>false</GenerateTestingPlatformEntryPoint>
    <!-- This asset references the individual packages rather than MSTest.Sdk, so opt into its reusable helper explicitly. -->
    <GenerateTestingPlatformApplicationHelper>true</GenerateTestingPlatformApplicationHelper>
    $NativeAotProperties$
  </PropertyGroup>

  <ItemGroup>
    <Page Remove="UnitTestApp.xaml" />
    <ApplicationDefinition Include="UnitTestApp.xaml" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Windows.SDK.BuildTools" Version="$WindowsSdkBuildToolsVersion$" />
    <PackageReference Include="Microsoft.WindowsAppSDK" Version="$WindowsAppSdkVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
    $NativeAotReferences$
  </ItemGroup>

</Project>

#file UnitTestApp.xaml
<?xml version="1.0" encoding="utf-8"?>
<Application
    x:Class="$AssetName$.UnitTestApp"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:local="using:$AssetName$">
    <Application.Resources>
        <ResourceDictionary>
            <ResourceDictionary.MergedDictionaries>
                <XamlControlsResources xmlns="using:Microsoft.UI.Xaml.Controls" />
            </ResourceDictionary.MergedDictionaries>
        </ResourceDictionary>
    </Application.Resources>
</Application>

#file UnitTestApp.xaml.cs
using System;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;

namespace $AssetName$;

public partial class UnitTestApp : Application
{
    private static Window? s_window;

    public UnitTestApp() => InitializeComponent();

    public static Window GetWindow() => s_window ??= new Window();

    public static bool RunnerStartedOnUIThread { get; private set; }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // OnLaunched already runs on the UI thread, so take its dispatcher directly. No window is shown:
        // [UITestMethod] only needs a dispatcher, and not creating one keeps the test host from depending
        // on an interactive desktop. Using WinUITestTarget here instead would start a second application.
        UITestMethodAttribute.DispatcherQueue = DispatcherQueue.GetForCurrentThread();

        try
        {
            Environment.ExitCode = await Task.Run(RunTestsAsync);
        }
        finally
        {
            // The app is the test host, so it has to shut itself down once the run is over.
            s_window?.Close();
            Exit();
        }
    }

    private static Task<int> RunTestsAsync()
    {
        // Record the entry thread before any platform await can yield, making the bootstrap check
        // deterministic even when initialization happens to move execution to the thread pool.
        RunnerStartedOnUIThread = UITestMethodAttribute.DispatcherQueue!.HasThreadAccess;
        return MicrosoftTestingPlatformApplication.RunAsync(Environment.GetCommandLineArgs()[1..]);
    }
}

#file UnitTest1.cs
using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;

namespace $AssetName$;

[TestClass]
public class TestClass1
{
    [AssemblyInitialize]
    public static async Task InitializeAsync(TestContext context)
    {
        Assert.IsFalse(UnitTestApp.RunnerStartedOnUIThread, "The platform must start off the UI thread.");
        Assert.IsFalse(UITestMethodAttribute.DispatcherQueue!.HasThreadAccess);
        await Task.Yield();
        Assert.IsFalse(UITestMethodAttribute.DispatcherQueue!.HasThreadAccess);
    }

    [TestMethod]
    public async Task PlainTestMethod_Runs()
    {
        Assert.IsFalse(UITestMethodAttribute.DispatcherQueue!.HasThreadAccess);
        await Task.Yield();
        Assert.IsFalse(UITestMethodAttribute.DispatcherQueue!.HasThreadAccess);
    }

    [TestMethod]
    public void PlainTestMethod_CanCallWindowsAppSdkWinRT()
    {
        // A plain [TestMethod], not a [UITestMethod]: Windows App SDK WinRT has to be usable from an
        // ordinary test thread in a process with no package identity.
        string runtimeInfo = Microsoft.Windows.ApplicationModel.WindowsAppRuntime.RuntimeInfo.AsString;

        Assert.IsFalse(string.IsNullOrEmpty(runtimeInfo));
    }

    [UITestMethod]
    public async Task UITestMethod_RunsOnUIThread()
    {
        var grid = new Grid();

        Assert.AreEqual(0, grid.MinWidth);
        Assert.IsTrue(grid.DispatcherQueue.HasThreadAccess);
        await Task.Yield();
        Assert.IsTrue(grid.DispatcherQueue.HasThreadAccess);
    }
}

[TestClass]
[DoNotParallelize]
public class UITimeoutTestClass
{
    private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _timedOutWork;

    [UITestMethod]
    [Timeout(10000)]
    public void UITestMethodWithTimeout_CreatesGrid()
    {
        Assert.AreSame(TaskScheduler.Default, TaskScheduler.Current);
        var grid = new Grid();
        Assert.AreEqual(0, grid.MinWidth);
        Assert.IsTrue(grid.DispatcherQueue.HasThreadAccess);
    }

    [UITestMethod]
    [Timeout(10000)]
    public async Task UITestMethodWithTimeout_LoadsUI() => await LoadUIAsync();

    [UITestMethod]
    public async Task UITestMethodWithoutTimeout_LoadsUI() => await LoadUIAsync();

    [UITestMethod]
    [Timeout(10000, CooperativeCancellation = true)]
    public async Task UITestMethodWithCooperativeTimeout_LoadsUI() => await LoadUIAsync();

    [UITestMethod]
    [Timeout(1000)]
    public Task UITestMethodWithTimeout_ReportsTimeout()
    {
        Assert.AreSame(TaskScheduler.Default, TaskScheduler.Current);
        Assert.IsTrue(UITestMethodAttribute.DispatcherQueue!.HasThreadAccess);
        return _timedOutWork = WaitForReleaseAsync();
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        Assert.AreSame(TaskScheduler.Default, TaskScheduler.Current);
        Assert.IsTrue(UITestMethodAttribute.DispatcherQueue!.HasThreadAccess);
        _release.TrySetResult(true);
        if (_timedOutWork is not null)
        {
            await _timedOutWork.WaitAsync(TimeSpan.FromSeconds(30));
        }

        Console.WriteLine("UI test cleanup completed.");
    }

    private static async Task LoadUIAsync()
    {
        Assert.IsFalse(await Task.Factory.StartNew(() => UITestMethodAttribute.DispatcherQueue!.HasThreadAccess));
        var grid = new Grid { Background = new SolidColorBrush(Microsoft.UI.Colors.Red) };
        var loaded = new TaskCompletionSource<bool>();
        RoutedEventHandler onLoaded = (_, _) => loaded.TrySetResult(true);
        Window window = UnitTestApp.GetWindow();
        UIElement? previousContent = window.Content;
        grid.Loaded += onLoaded;
        try
        {
            window.Activate();
            window.Content = grid;
            await loaded.Task;
            Assert.IsTrue(grid.IsLoaded);
            Assert.IsTrue(grid.DispatcherQueue.HasThreadAccess);
            Assert.AreSame(grid, window.Content);
            await Task.Yield();
            Assert.IsTrue(grid.DispatcherQueue.HasThreadAccess);
        }
        finally
        {
            grid.Loaded -= onLoaded;
            window.Content = previousContent;
        }
    }

    private async Task WaitForReleaseAsync()
    {
        await _release.Task;
        Assert.IsTrue(UITestMethodAttribute.DispatcherQueue!.HasThreadAccess);
        Console.WriteLine("Timed out UI work completed.");
    }
}
""";

    /// <summary>
    /// The WinUITestTarget shape: an ordinary test executable (the platform generates its entry point)
    /// that points <c>[UITestMethod]</c> at an <c>Application</c> the attribute has to start itself. The
    /// application's constructor throws, which is the deterministic way to exercise the failure path in
    /// <c>UITestMethodAttribute.InitializeApplication</c>.
    /// </summary>
    private const string WinUITestTargetSourceCode = """
#file $AssetName$.csproj
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>$TargetFramework$</TargetFramework>
    <TargetPlatformMinVersion>10.0.17763.0</TargetPlatformMinVersion>
    <UseWinUI>true</UseWinUI>
    <Nullable>enable</Nullable>

    <!-- The setting under test: run without MSIX package identity. -->
    <WindowsPackageType>None</WindowsPackageType>
    <EnableMsixTooling>false</EnableMsixTooling>

    <!--
      Carry the Windows App SDK with the app. A framework-dependent unpackaged app resolves the runtime
      through the bootstrapper, which needs that runtime installed on the machine and blocks on a dialog
      when it is missing, so on an agent without it the app hangs before it can report anything. Self-
      contained removes both the machine dependency and the bootstrapper, letting these tests run
      anywhere. What is under test here (no package identity, WinUI hosting MTP, [UITestMethod] on the UI
      thread, process exit) does not depend on how the runtime is deployed.
    -->
    <RuntimeIdentifier>$RuntimeIdentifier$</RuntimeIdentifier>
    <WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>

    <!-- An ordinary test executable: the platform generates the entry point. -->
    <EnableMSTestRunner>true</EnableMSTestRunner>

  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Windows.SDK.BuildTools" Version="$WindowsSdkBuildToolsVersion$" />
    <PackageReference Include="Microsoft.WindowsAppSDK" Version="$WindowsAppSdkVersion$" />
    <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
    <PackageReference Include="MSTest.TestAdapter" Version="$MSTestVersion$" />
  </ItemGroup>

</Project>

#file UnitTest1.cs
using Microsoft.UI.Xaml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;

// UITestMethodAttribute.DispatcherQueue is deliberately left unset so the attribute goes through
// WinUITestTarget and starts the application itself.
[assembly: WinUITestTarget(typeof($AssetName$.ThrowingApp))]

namespace $AssetName$;

public class ThrowingApp : Application
{
    public ThrowingApp()
        => throw new System.InvalidOperationException("$ThrowingConstructorMessage$");
}

[TestClass]
public class TestClass1
{
    [UITestMethod]
    public void UITestMethod_CannotStartApplication()
    {
    }
}
""";
}
