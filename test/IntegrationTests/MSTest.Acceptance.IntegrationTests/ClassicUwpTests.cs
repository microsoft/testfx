// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;

using SL = Microsoft.Build.Logging.StructuredLogger;

namespace MSTest.Acceptance.IntegrationTests;

/// <summary>
/// Exercises the locally packed MSTest packages from a real classic UWP application.
/// </summary>
[TestClass]
[TestCategory("WindowsApplicationModel")]
[MemberCondition(
    typeof(AcceptanceTestBase),
    nameof(AcceptanceTestBase.IsWindowsApplicationModelTestEnvironment),
    IgnoreMessage = "Requires the dedicated preflight-gated Windows application-model test environment.")]
// Registers and activates UWP apps machine-wide; [ResourceLock] is process-local and cannot protect that.
[DoNotParallelize]
public sealed class ClassicUwpTests : AcceptanceTestBase
{
    [TestMethod]
    [DataRow("MSTest.Sdk")]
    [DataRow("MSTest")]
    [DataRow("MSTest.TestAdapter")]
    [OSCondition(OperatingSystems.Windows, IgnoreMessage = "Classic UWP execution is supported only on Windows.")]
    public async Task ClassicUwp_ConsumesUapAssets_AndRunsPlainAndUiTestsThroughMtp(string package)
    {
        string uniqueSuffix = Guid.NewGuid().ToString("N");
        const string assetName = "CUwp";
        string packageIdentityName = $"MSTestClassicUwp{uniqueSuffix}";
        TestAsset testAsset = await GenerateClassicUwpAssetAsync(assetName, packageIdentityName, package);
        using WindowsSubstDrive substDrive = await WindowsApplicationModelTestTools.CreateSubstDriveAsync(
            Path.GetDirectoryName(testAsset.TargetAssetPath)!,
            TestContext.CancellationToken);
        string shortAssetPath = Path.Combine(substDrive.DriveRoot, assetName);
        await WindowsApplicationModelTestTools.ExecuteWithPackageCleanupAsync(
            testAsset,
            packageIdentityName,
            async () =>
            {
                WindowsApplicationModelTestTools.CopySampleAssets(testAsset.TargetAssetPath);
                await EnsureGeneratedCSharpFilesHaveUtf8BomAsync(testAsset.TargetAssetPath, TestContext.CancellationToken);

                VisualStudioTestTools tools = await WindowsApplicationModelTestTools.LocateClassicUwpVisualStudioToolsAsync(TestContext.CancellationToken);
                UwpBuildResult build = await WindowsApplicationModelTestTools.BuildUwpAssetAsync(
                    tools,
                    testAsset,
                    $"{assetName}.csproj",
                    TestContext.CancellationToken,
                    shortAssetPath);

                string resolvedAssetsReport = Path.Combine(shortAssetPath, "resolved-mstest-assets.txt");
                WindowsApplicationModelTestTools.AssertResolvedMSTestAssets(
                    resolvedAssetsReport,
                    WindowsApplicationModelAssetKind.ClassicUwp);
                AssertClassicUwpPackageLayout(build, packageIdentityName);

                string resultsDirectory = Path.Combine(shortAssetPath, "TestResults");
                UwpRunResult run = await WindowsApplicationModelTestTools.RunMtpUwpProjectAsync(
                    tools,
                    build.ProjectPath,
                    resultsDirectory,
                    TestContext.CancellationToken,
                    $"--retry-failed-tests 1 --internal-appmodel-activation-payload {new string('x', 3_000)}");
                string? packageDirectory = Directory.GetDirectories(
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"),
                        $"{packageIdentityName}_*",
                        SearchOption.TopDirectoryOnly)
                    .SingleOrDefault();
                string startupErrorPath = packageDirectory is null
                    ? string.Empty
                    : Path.Combine(packageDirectory, "LocalState", "mtp-startup-error.txt");
                string startupMarkerPath = packageDirectory is null
                    ? string.Empty
                    : Path.Combine(packageDirectory, "LocalState", "mtp-startup-marker.txt");
                string[] diagnosticPaths = packageDirectory is null
                    ? []
                    :
                    [
                        startupErrorPath,
                        Path.Combine(packageDirectory, "LocalState", "mtp-constructor-error.txt"),
                        Path.Combine(packageDirectory, "LocalState", "mtp-unhandled-error.txt"),
                    ];
                string startupError = string.Join(
                    Environment.NewLine,
                    await Task.WhenAll(diagnosticPaths
                        .Where(File.Exists)
                        .Select(async path =>
                            $"{Path.GetFileName(path)}:{Environment.NewLine}{await File.ReadAllTextAsync(path, TestContext.CancellationToken)}")));
                if (startupError.Length == 0)
                {
                    startupError = "<no startup error>";
                }

                string startupMarker = File.Exists(startupMarkerPath)
                    ? await File.ReadAllTextAsync(startupMarkerPath, TestContext.CancellationToken)
                    : "<no startup marker>";

                Assert.AreEqual(
                    0,
                    run.ExitCode,
                    $"MTP failed to execute the real classic UWP project '{build.ProjectPath}'. TRX: '{run.TrxPath}'. " +
                    $"Binlog: '{build.BinlogPath}'.{Environment.NewLine}Standard output:{Environment.NewLine}{run.StandardOutput}" +
                    $"{Environment.NewLine}Standard error:{Environment.NewLine}{run.ErrorOutput}" +
                    $"{Environment.NewLine}UWP startup marker:{Environment.NewLine}{startupMarker}" +
                    $"{Environment.NewLine}UWP startup error:{Environment.NewLine}{startupError}");

                AssertClassicUwpTrx(run.TrxPath, build);
                if (packageDirectory is not null)
                {
                    string localStateDirectory = Path.Combine(packageDirectory, "LocalState");
                    Assert.IsEmpty(
                        Directory.GetFiles(localStateDirectory, "mtp-activation-*.payload", SearchOption.TopDirectoryOnly),
                        "The classic UWP host must consume and delete its encrypted activation payload.");
                }
            });
    }

    [TestMethod]
    [OSCondition(OperatingSystems.Windows, IgnoreMessage = "Classic UWP builds are supported only on Windows.")]
    public async Task ClassicUwp_BuildReportsCodeStyleErrorsOnlyInAppOwnedSource()
    {
        const string assetName = "CUwp";
        const string sourceFileName = "AppCodeStyleViolations.cs";
        const string binlogFileName = assetName + "-app-code-style.binlog";
        string packageIdentityName = $"MSTestClassicUwp{Guid.NewGuid():N}";
        CancellationToken cancellationToken = TestContext.CancellationToken;
        using TestAsset testAsset = await GenerateClassicUwpAssetAsync(assetName, packageIdentityName, "MSTest.Sdk");
        WindowsApplicationModelTestTools.CopySampleAssets(testAsset.TargetAssetPath);
        await File.WriteAllTextAsync(
            Path.Combine(testAsset.TargetAssetPath, sourceFileName),
            """
            internal static class AppCodeStyleViolations
            {
                internal static int[] CreateValues()
                {
                    var value = 42;
                    return new int[] { value };
                }
            }
            """,
            cancellationToken);
        await EnsureGeneratedCSharpFilesHaveUtf8BomAsync(testAsset.TargetAssetPath, cancellationToken);

        using WindowsSubstDrive substDrive = await WindowsApplicationModelTestTools.CreateSubstDriveAsync(
            Path.GetDirectoryName(testAsset.TargetAssetPath)!,
            cancellationToken);
        string projectDirectory = Path.Combine(substDrive.DriveRoot, assetName);
        string projectPath = Path.Combine(projectDirectory, $"{assetName}.csproj");
        string binlogPath = Path.Combine(projectDirectory, binlogFileName);
        VisualStudioTestTools tools = await WindowsApplicationModelTestTools.LocateClassicUwpVisualStudioToolsAsync(cancellationToken);
        BoundedCommandLineResult result = await RunWindowsApplicationModelCommandAsync(
            $"\"{tools.MSBuildPath}\" \"{projectPath}\" /restore /t:Build /p:Configuration=Release /p:Platform=x64 /warnaserror /bl:\"{binlogPath}\"",
            projectDirectory,
            cancellationToken);

        string? attachedBinlogPath = null;
        if (File.Exists(binlogPath))
        {
            attachedBinlogPath = Path.Combine(TestContext.TestTempDirectory!, binlogFileName);
            File.Copy(binlogPath, attachedBinlogPath);
            TestContext.AddResultFile(attachedBinlogPath);
        }

        string buildDetails = $"Binlog: {attachedBinlogPath ?? "<not produced>"}.{Environment.NewLine}Standard output:{Environment.NewLine}{result.StandardOutput}" +
            $"{Environment.NewLine}Standard error:{Environment.NewLine}{result.ErrorOutput}";
        Assert.AreNotEqual(0, result.ExitCode, $"The app-owned style violations should fail the build. {buildDetails}");
        Assert.IsNotNull(attachedBinlogPath, $"The build should produce a binlog. {buildDetails}");

        string[] actualErrors = BinlogReader.Read(attachedBinlogPath)
            .FindChildrenRecursive<SL.Error>()
            .Select(error => $"{Path.GetFileName(error.File)}: {error.Code}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.AreSequenceEqual(
            [$"{sourceFileName}: IDE0008", $"{sourceFileName}: IDE0300"],
            actualErrors,
            $"Only the app-owned file should produce build errors. {buildDetails}");
    }

    public TestContext TestContext { get; set; } = default!;

    private static Task<TestAsset> GenerateClassicUwpAssetAsync(string assetName, string packageIdentityName, string package)
    {
        string source = ClassicUwpSourceCode;
        if (package != "MSTest.Sdk")
        {
            string references = package == "MSTest"
                ? $"<PackageReference Include=\"MSTest\" Version=\"{MSTestVersion}\" />"
                : $"<PackageReference Include=\"MSTest.TestFramework\" Version=\"{MSTestVersion}\" /><PackageReference Include=\"MSTest.TestAdapter\" Version=\"{MSTestVersion}\" />";
            source = source
                .Replace("  <Import Project=\"Sdk.props\" Sdk=\"MSTest.Sdk\" Version=\"$MSTestVersion$\" />", string.Empty, StringComparison.Ordinal)
                .Replace("  <Import Project=\"Sdk.targets\" Sdk=\"MSTest.Sdk\" Version=\"$MSTestVersion$\" />", string.Empty, StringComparison.Ordinal)
                .Replace(
                    "<PackageReference Include=\"Microsoft.NETCore.UniversalWindowsPlatform\"",
                    $"{references}<PackageReference Include=\"Microsoft.Testing.Extensions.PackagedApp.MSBuild\" Version=\"{MicrosoftTestingPlatformVersion}\" /><PackageReference Include=\"Microsoft.NETCore.UniversalWindowsPlatform\"",
                    StringComparison.Ordinal);
        }

        string sourceCode = source
            .PatchCodeWithReplace("$AssetName$", assetName)
            .PatchCodeWithReplace("$PackageIdentityName$", packageIdentityName)
            .PatchCodeWithReplace("$MSBuildSdkExtrasVersion$", MSBuildSdkExtrasVersion)
            .PatchCodeWithReplace("$MicrosoftNETCoreUniversalWindowsPlatformVersion$", MicrosoftNETCoreUniversalWindowsPlatformVersion)
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion);

        return TestAsset.GenerateAssetAsync(assetName, sourceCode);
    }

    private static async Task EnsureGeneratedCSharpFilesHaveUtf8BomAsync(
        string targetAssetPath,
        CancellationToken cancellationToken)
    {
        byte[] utf8Preamble = Encoding.UTF8.GetPreamble();
        foreach (string path in Directory.GetFiles(targetAssetPath, "*.cs", SearchOption.AllDirectories))
        {
            string content = await File.ReadAllTextAsync(path, cancellationToken);
            await File.WriteAllTextAsync(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), cancellationToken);
            byte[] actualPreamble = new byte[utf8Preamble.Length];
            await using FileStream stream = File.OpenRead(path);
            int bytesRead = await stream.ReadAsync(actualPreamble, cancellationToken);
            Assert.AreEqual(utf8Preamble.Length, bytesRead, $"Generated C# file '{path}' is shorter than the UTF-8 BOM.");
            Assert.AreSequenceEqual(utf8Preamble, actualPreamble, $"Generated C# file '{path}' is not UTF-8 with BOM.");
        }
    }

    private static void AssertClassicUwpPackageLayout(UwpBuildResult build, string expectedPackageIdentityName)
    {
        Assert.IsTrue(
            Directory.Exists(build.PackageLayoutPath),
            $"The classic UWP package layout '{build.PackageLayoutPath}' does not exist. Binlog: '{build.BinlogPath}'.");

        string manifestPath = Path.Combine(build.PackageLayoutPath, "AppxManifest.xml");
        Assert.IsTrue(
            File.Exists(manifestPath),
            $"The classic UWP package layout does not contain the tooling-generated manifest '{manifestPath}'. " +
            $"Recipe: '{build.RecipePath}'. Binlog: '{build.BinlogPath}'.");

        XNamespace foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        var manifest = XDocument.Load(manifestPath);
        XElement identity = manifest.Root?.Element(foundation + "Identity")
            ?? throw new AssertFailedException($"The tooling-generated package manifest '{manifestPath}' has no Identity element.");
        Assert.AreEqual(
            expectedPackageIdentityName,
            (string?)identity.Attribute("Name"),
            $"Unexpected package identity in the tooling-generated manifest '{manifestPath}'.");

        string resourcesPriPath = Path.Join(build.PackageLayoutPath, "resources.pri");
        Assert.IsTrue(
            File.Exists(resourcesPriPath),
            $"The classic UWP layout must retain its application-owned resources '{resourcesPriPath}'. Binlog: '{build.BinlogPath}'.");

        string[] runtimeAssemblies =
        [
            "MSTest.TestAdapter.dll",
            "MSTestAdapter.PlatformServices.dll",
            "MSTest.TestFramework.dll",
            "MSTest.TestFramework.Extensions.dll",
            "MSTest.Uwp.dll",
            "Azure.Core.dll",
            "Azure.Monitor.OpenTelemetry.Exporter.dll",
            "Microsoft.Extensions.Configuration.Binder.dll",
            "Microsoft.Extensions.DependencyInjection.dll",
            "Microsoft.Extensions.Hosting.Abstractions.dll",
            "Microsoft.Extensions.Logging.dll",
            "Microsoft.Extensions.Logging.Abstractions.dll",
            "Microsoft.Extensions.Logging.Configuration.dll",
            "Microsoft.Testing.Extensions.MSBuild.dll",
            "Microsoft.Testing.Extensions.Retry.dll",
            "Microsoft.Testing.Extensions.Telemetry.dll",
            "Microsoft.Testing.Extensions.TrxReport.Abstractions.dll",
            "Microsoft.Testing.Extensions.TrxReport.dll",
            "Microsoft.Testing.Platform.dll",
            "Microsoft.TestPlatform.CoreUtilities.dll",
            "Microsoft.TestPlatform.PlatformAbstractions.dll",
            "Microsoft.VisualStudio.TestPlatform.ObjectModel.dll",
            "OpenTelemetry.dll",
            "OpenTelemetry.Api.dll",
            "OpenTelemetry.Api.ProviderBuilderExtensions.dll",
            "OpenTelemetry.Extensions.Hosting.dll",
            "OpenTelemetry.PersistentStorage.Abstractions.dll",
            "OpenTelemetry.PersistentStorage.FileSystem.dll",
            "System.ClientModel.dll",
        ];
        string[] missing = runtimeAssemblies
            .Where(assembly => !File.Exists(Path.Combine(build.PackageLayoutPath, assembly)))
            .ToArray();
        Assert.IsEmpty(
            missing,
            $"The classic UWP package layout is missing runtime dependencies: {string.Join(", ", missing)}. " +
            $"Recipe: '{build.RecipePath}'. Binlog: '{build.BinlogPath}'.");
    }

    private static void AssertClassicUwpTrx(string trxPath, UwpBuildResult build)
    {
        Assert.IsTrue(
            File.Exists(trxPath),
            $"MTP did not create the expected TRX '{trxPath}' for project '{build.ProjectPath}'. Binlog: '{build.BinlogPath}'.");

        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var trx = XDocument.Load(trxPath);
        XElement[] results = [.. trx.Descendants(ns + "UnitTestResult")];
        const int expectedTestCount = 6;
        Assert.HasCount(expectedTestCount, results, $"Expected the plain, UI and four localization cases in '{trxPath}'.");

        string[] actualTestNames = results
            .Select(result => (string?)result.Attribute("testName"))
            .Where(name => name is not null)
            .Cast<string>()
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] expectedTestNames =
        [
            "AdapterFailureMessages_AreLocalized_English",
            "AdapterFailureMessages_UseNeutralFallbackForFrench",
            "ApplicationResources_AreLocalized_English",
            "ApplicationResources_AreLocalized_French",
            "PlainTestMethod_RunsInClassicUwpPackage",
            "UITestMethod_RunsOnCoreWindowDispatcher",
        ];
        Assert.AreSequenceEqual(expectedTestNames, actualTestNames, $"Unexpected test results were written to '{trxPath}'.");
        foreach (XElement result in results)
        {
            Assert.AreEqual(
                "Passed",
                (string?)result.Attribute("outcome"),
                $"Classic UWP case '{(string?)result.Attribute("testName")}' must execute and pass. TRX: '{trxPath}'.");
        }

        XElement counters = trx.Descendants(ns + "Counters").Single();
        AssertCounter(counters, "total", expectedTestCount, trxPath);
        AssertCounter(counters, "executed", expectedTestCount, trxPath);
        AssertCounter(counters, "passed", expectedTestCount, trxPath);
        AssertCounter(counters, "failed", 0, trxPath);
        AssertCounter(counters, "error", 0, trxPath);
        AssertCounter(counters, "inconclusive", 0, trxPath);
        AssertCounter(counters, "notExecuted", 0, trxPath);
    }

    private static void AssertCounter(XElement counters, string name, int expected, string trxPath)
        => Assert.AreEqual(
            expected.ToString(CultureInfo.InvariantCulture),
            (string?)counters.Attribute(name),
            $"Unexpected '{name}' counter in '{trxPath}'.");

    private const string ClassicUwpSourceCode = """
#file $AssetName$.csproj
<Project>
  <Import Project="Sdk.props" Sdk="MSBuild.Sdk.Extras" Version="$MSBuildSdkExtrasVersion$" />
  <Import Project="Sdk.props" Sdk="MSTest.Sdk" Version="$MSTestVersion$" />
  <PropertyGroup>
    <TargetFramework>uap10.0.16299</TargetFramework>
    <TargetPlatformVersion>10.0.16299.0</TargetPlatformVersion>
    <TargetPlatformMinVersion>10.0.16299.0</TargetPlatformMinVersion>
    <OutputType>AppContainerExe</OutputType>
    <Platforms>x64</Platforms>
    <PlatformTarget>x64</PlatformTarget>
    <DefaultLanguage>en-US</DefaultLanguage>
    <UseDotNetNativeToolchain>false</UseDotNetNativeToolchain>
    <AppxPackageSigningEnabled>false</AppxPackageSigningEnabled>
    <GenerateAppxPackageOnBuild>false</GenerateAppxPackageOnBuild>
    <AppxGeneratePrisForPortableLibrariesEnabled>false</AppxGeneratePrisForPortableLibrariesEnabled>
    <DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences>
    <EnableMicrosoftTestingPlatform>true</EnableMicrosoftTestingPlatform>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <EnableMicrosoftTestingExtensionsRetry>true</EnableMicrosoftTestingExtensionsRetry>
    <GenerateTestingPlatformEntryPoint>false</GenerateTestingPlatformEntryPoint>
    <GenerateTestingPlatformApplicationHelper>false</GenerateTestingPlatformApplicationHelper>
    <GenerateSelfRegisteredExtensions>false</GenerateSelfRegisteredExtensions>
    <TestingExtensionsProfile>None</TestingExtensionsProfile>
    <NoWarn>$(NoWarn);TPEXP</NoWarn>
    <LangVersion>12.0</LangVersion>
    <RunAnalyzers>true</RunAnalyzers>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
    <!-- Keep the fixture's style rules independent of the checkout's .editorconfig. -->
    <DiscoverEditorConfigFiles>false</DiscoverEditorConfigFiles>
  </PropertyGroup>

  <ItemGroup>
    <ApplicationDefinition Include="App.xaml">
      <Generator>MSBuild:Compile</Generator>
      <SubType>Designer</SubType>
    </ApplicationDefinition>
    <Compile Update="App.xaml.cs">
      <DependentUpon>App.xaml</DependentUpon>
    </Compile>
    <AppxManifest Include="Package.appxmanifest" />
    <Content Include="Assets\**\*" />
    <None Remove="Strings\**\*.resw" />
    <PRIResource Include="Strings\**\*.resw" Exclude="@(PRIResource)" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.NETCore.UniversalWindowsPlatform" Version="$MicrosoftNETCoreUniversalWindowsPlatformVersion$" />
  </ItemGroup>

  <ItemGroup>
    <Content Include="$(NuGetPackageRoot)\mstest.testframework\$MSTestVersion$\lib\uap10.0.16299\MSTest.TestFramework.dll"
             Link="MSTest.TestFramework.dll"
             CopyToOutputDirectory="PreserveNewest" />
    <Content Include="$(NuGetPackageRoot)\mstest.testframework\$MSTestVersion$\lib\uap10.0.16299\MSTest.Uwp.dll"
             Link="MSTest.Uwp.dll"
             CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>

  <Target Name="WriteResolvedMSTestAssets" AfterTargets="ResolveReferences">
    <WriteLinesToFile
      File="$(MSBuildProjectDirectory)\resolved-mstest-assets.txt"
      Lines="TargetFramework=$(TargetFramework);TargetPlatformVersion=$(TargetPlatformVersion);UseUwpTools=$(UseUwpTools);UseWinUI=$(UseWinUI);MSBuildRuntimeType=$(MSBuildRuntimeType);NETCoreSdkVersion=$(NETCoreSdkVersion);NuGetPackageRoot=$(NuGetPackageRoot)"
      Overwrite="true" />
    <WriteLinesToFile
      File="$(MSBuildProjectDirectory)\resolved-mstest-assets.txt"
      Lines="@(ReferencePath->'%(FullPath)')"
      Overwrite="false" />
    <WriteLinesToFile
      File="$(MSBuildProjectDirectory)\resolved-mstest-runtime-assets.txt"
      Lines="@(ReferenceCopyLocalPaths->'%(DestinationSubDirectory)%(Filename)%(Extension)|%(FullPath)')"
      Overwrite="true" />
  </Target>
  <Import Project="Sdk.targets" Sdk="MSBuild.Sdk.Extras" Version="$MSBuildSdkExtrasVersion$" />
  <Import Project="Sdk.targets" Sdk="MSTest.Sdk" Version="$MSTestVersion$" />
</Project>

#file .globalconfig
is_global = true
# Apply the regression rules to package-cache sources outside the project directory.
csharp_style_var_for_built_in_types = false
csharp_style_var_when_type_is_apparent = false
csharp_style_var_elsewhere = false
dotnet_style_prefer_collection_expression = when_types_loosely_match
dotnet_diagnostic.IDE0008.severity = error
dotnet_diagnostic.IDE0300.severity = error

#file App.xaml
<?xml version="1.0" encoding="utf-8"?>
<Application
    x:Class="$AssetName$.App"
    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
    xmlns:local="using:$AssetName$" />

#file App.xaml.cs
using System;
using Windows.ApplicationModel.Activation;
using Windows.Storage;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace $AssetName$
{
    sealed partial class App : Application
    {
        public App()
        {
            UnhandledException += (sender, args) => WriteStartupDiagnostic(
                "mtp-unhandled-error.txt",
                args.Exception.ToString());
            try
            {
                WriteStartupDiagnostic("mtp-startup-marker.txt", "App constructor entered");
                InitializeComponent();
            }
            catch (Exception ex)
            {
                WriteStartupDiagnostic("mtp-constructor-error.txt", ex.ToString());
                throw;
            }
        }

        protected override async void OnLaunched(LaunchActivatedEventArgs args)
        {
            try
            {
                WriteStartupDiagnostic("mtp-startup-marker.txt", "OnLaunched entered");
                Frame rootFrame = Window.Current.Content as Frame;
                if (rootFrame == null)
                {
                    rootFrame = new Frame();
                    rootFrame.NavigationFailed += OnNavigationFailed;
                    Window.Current.Content = rootFrame;
                }

                Window.Current.Activate();
                WriteStartupDiagnostic("mtp-startup-marker.txt", "Starting MTP");
                Environment.ExitCode = await global::MicrosoftTestingPlatformApplication.RunAsync(args.Arguments);
                WriteStartupDiagnostic("mtp-startup-marker.txt", "MTP completed: " + Environment.ExitCode);
            }
            catch (Exception ex)
            {
                WriteStartupDiagnostic("mtp-startup-error.txt", ex.ToString());
                Environment.ExitCode = 1;
            }
            finally
            {
                Exit();
            }
        }

        private static void WriteStartupDiagnostic(string fileName, string content)
        {
            try
            {
                System.IO.File.WriteAllText(
                    System.IO.Path.Combine(ApplicationData.Current.LocalFolder.Path, fileName),
                    content);
            }
            catch
            {
            }
        }

        private static void OnNavigationFailed(object sender, NavigationFailedEventArgs args)
        {
            throw new InvalidOperationException("Failed to load page '" + args.SourcePageType.FullName + "'.");
        }
    }
}

#file Package.appxmanifest
<?xml version="1.0" encoding="utf-8"?>
<Package
  xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
  xmlns:mp="http://schemas.microsoft.com/appx/2014/phone/manifest"
  xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10"
  IgnorableNamespaces="uap mp">
  <Identity Name="$PackageIdentityName$" Publisher="CN=MSTest" Version="1.0.0.0" />
  <mp:PhoneIdentity PhoneProductId="8c009b7d-f28c-4f09-8e97-0669b8aac67d" PhonePublisherId="00000000-0000-0000-0000-000000000000" />
  <Properties>
    <DisplayName>$AssetName$</DisplayName>
    <PublisherDisplayName>MSTest</PublisherDisplayName>
    <Logo>Assets\StoreLogo.png</Logo>
  </Properties>
  <Dependencies>
    <TargetDeviceFamily Name="Windows.Universal" MinVersion="10.0.16299.0" MaxVersionTested="10.0.16299.0" />
  </Dependencies>
  <Resources>
    <Resource Language="x-generate" />
  </Resources>
  <Applications>
    <Application Id="App" Executable="$targetnametoken$.exe" EntryPoint="$AssetName$.App">
      <uap:VisualElements
        DisplayName="$AssetName$"
        Square150x150Logo="Assets\Square150x150Logo.png"
        Square44x44Logo="Assets\Square44x44Logo.png"
        Description="ms-resource:AppDescription"
        BackgroundColor="transparent">
        <uap:DefaultTile Wide310x150Logo="Assets\Wide310x150Logo.png" />
        <uap:SplashScreen Image="Assets\SplashScreen.png" />
      </uap:VisualElements>
    </Application>
  </Applications>
  <Capabilities>
    <Capability Name="internetClientServer" />
    <Capability Name="privateNetworkClientServer" />
  </Capabilities>
</Package>

#file UnitTests.cs
using System;
using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Resources.Core;
using Windows.UI.Core;
using Windows.UI.Xaml.Controls;

namespace $AssetName$
{
    [TestClass]
    public sealed class ClassicUwpPackageTests
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public void PlainTestMethod_RunsInClassicUwpPackage()
        {
            Assert.AreEqual("$PackageIdentityName$", Package.Current.Id.Name);
            Assert.IsFalse(string.IsNullOrWhiteSpace(Package.Current.Id.FamilyName));
            string[] directories = ["TestRunDirectory", "DeploymentDirectory", "ResultsDirectory", "TestRunResultsDirectory", "TestResultsDirectory", "TestTempDirectory"];
            foreach (string directory in directories)
            {
                TestContext.Properties[directory] = "not-a-ui-directory";
                Assert.IsNull(typeof(TestContext).GetProperty(directory).GetValue(TestContext), directory);
            }
        }

        [UITestMethod]
        public void UITestMethod_RunsOnCoreWindowDispatcher()
        {
            CoreWindow coreWindow = CoreWindow.GetForCurrentThread();
            Assert.IsNotNull(coreWindow);
            Assert.IsTrue(coreWindow.Dispatcher.HasThreadAccess);

            Grid grid = new Grid();
            Assert.IsNotNull(grid.Dispatcher);
            Assert.IsTrue(grid.Dispatcher.HasThreadAccess);
        }

        [TestMethod]
        [DataRow("en-US", "The parameter should not be null or empty.", DisplayName = "AdapterFailureMessages_AreLocalized_English")]
        [DataRow("fr-FR", "The parameter should not be null or empty.", DisplayName = "AdapterFailureMessages_UseNeutralFallbackForFrench")]
        public void AdapterFailureMessages_RespectSatellitePolicy(string cultureName, string expectedMessage)
        {
            CultureInfo originalUICulture = CultureInfo.CurrentUICulture;
            try
            {
                CultureInfo.CurrentUICulture = new CultureInfo(cultureName);

                // Native UWP MTP suppresses adapter satellite copying; preserve its neutral fallback.
                // This public API reads the adapter's real platform-services resources before any file I/O.
                ArgumentException exception = Assert.ThrowsExactly<ArgumentException>(() => TestContext.AddResultFile(string.Empty));
                Assert.AreEqual("fileName", exception.ParamName);
                Assert.StartsWith(expectedMessage, exception.Message);
            }
            finally
            {
                CultureInfo.CurrentUICulture = originalUICulture;
            }
        }

        [TestMethod]
        [DataRow("en-US", "MSTest classic UWP sample", DisplayName = "ApplicationResources_AreLocalized_English")]
        [DataRow("fr-FR", "Exemple UWP classique MSTest", DisplayName = "ApplicationResources_AreLocalized_French")]
        public void ApplicationResources_AreLocalized(string language, string expectedDescription)
        {
            ResourceContext context = new ResourceContext();
            context.QualifierValues["Language"] = language;

            string description = ResourceManager.Current.MainResourceMap
                .GetValue("Resources/AppDescription", context).ValueAsString;

            Assert.AreEqual(expectedDescription, description);
        }
    }
}

#file Strings/en-US/Resources.resw
<?xml version="1.0" encoding="utf-8"?>
<root>
  <resheader name="resmimetype">
    <value>text/microsoft-resx</value>
  </resheader>
  <resheader name="version">
    <value>2.0</value>
  </resheader>
  <resheader name="reader">
    <value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value>
  </resheader>
  <resheader name="writer">
    <value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value>
  </resheader>
  <data name="AppDescription" xml:space="preserve">
    <value>MSTest classic UWP sample</value>
  </data>
</root>

#file Strings/fr-FR/Resources.resw
<?xml version="1.0" encoding="utf-8"?>
<root>
  <resheader name="resmimetype">
    <value>text/microsoft-resx</value>
  </resheader>
  <resheader name="version">
    <value>2.0</value>
  </resheader>
  <resheader name="reader">
    <value>System.Resources.ResXResourceReader, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value>
  </resheader>
  <resheader name="writer">
    <value>System.Resources.ResXResourceWriter, System.Windows.Forms, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089</value>
  </resheader>
  <data name="AppDescription" xml:space="preserve">
    <value>Exemple UWP classique MSTest</value>
  </data>
</root>
""";
}
