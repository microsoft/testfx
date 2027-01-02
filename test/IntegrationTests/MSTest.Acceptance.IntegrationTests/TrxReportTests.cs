// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Xml.Linq;

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;
using Microsoft.Testing.Platform.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

[TestClass]
public sealed class TrxReportTests : AcceptanceTestBase<TrxReportTests.TestAssetFixture>
{
    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task TrxReport_WorkItemAttributes_AreIncludedInTestDefinition(string tfm)
    {
        string fileName = Guid.NewGuid().ToString("N");
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.ProjectName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync($"--report-trx --report-trx-filename {fileName}.trx", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);

        string trxFile = Directory.GetFiles(testHost.DirectoryName, $"{fileName}.trx", SearchOption.AllDirectories).Single();
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var trxDocument = XDocument.Load(trxFile);
        XElement unitTest = trxDocument
            .Descendants(ns + "UnitTest")
            .Single(element => element.Attribute("name")?.Value == "WorkItemTest");
        string[] workItemIds = [.. unitTest.Element(ns + "Workitems")!.Elements(ns + "WorkItem").Select(element => element.Attribute("id")!.Value)];

        Assert.AreSequenceEqual(["1234", "5678"], workItemIds);
    }

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task TrxReport_CategoryWithInvalidXmlCharacter_IsEscapedInTestDefinition(string tfm)
    {
        string fileName = Guid.NewGuid().ToString("N");
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.ProjectName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync(
            $"--filter \"FullyQualifiedName~InvalidXmlCharacterInCategory\" --report-trx --report-trx-filename {fileName}.trx",
            cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string trxFile = Directory.GetFiles(testHost.DirectoryName, $"{fileName}.trx", SearchOption.AllDirectories).Single();
        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        XElement unitTest = XDocument.Load(trxFile).Descendants(ns + "UnitTest").Single();

        // MSTest reports a category both as a TRX category and as a custom metadata key.
        Assert.AreEqual(@"category\u0001", unitTest.Descendants(ns + "TestCategoryItem").Single().Attribute("TestCategory")!.Value);
        Assert.AreEqual(@"category\u0001", unitTest.Descendants(ns + "Property").Single().Element(ns + "Key")!.Value);
    }

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task TrxReport_WhenTestFails_ContainsExceptionInfoInOutput(string tfm)
    {
        string fileName = Guid.NewGuid().ToString("N");
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.ProjectName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync($"--report-trx --report-trx-filename {fileName}.trx", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.AtLeastOneTestFailed);

        string trxFile = Directory.GetFiles(testHost.DirectoryName, $"{fileName}.trx", SearchOption.AllDirectories).Single();
        string trxContent = File.ReadAllText(trxFile);

        // Verify that the TRX contains the UnitTestResult with outcome="Failed"
        Assert.Contains(@"<UnitTestResult", trxContent, trxContent);
        Assert.Contains(@"outcome=""Failed""", trxContent, trxContent);

        // Verify that the TRX contains the Output element with error info
        Assert.Contains(@"<Output>", trxContent, trxContent);
        Assert.Contains(@"<ErrorInfo>", trxContent, trxContent);

        // Verify that exception message is present
        Assert.Contains(@"<Message>", trxContent, trxContent);
        Assert.Contains("Assertion failed. Expected values to be equal.", trxContent, trxContent);
        Assert.Contains("expected: 1", trxContent, trxContent);
        Assert.Contains("actual:   2", trxContent, trxContent);
        Assert.Contains("Assert.AreEqual(1, 2)", trxContent, trxContent);

        // Verify that stack trace is present
        Assert.Contains(@"<StackTrace>", trxContent, trxContent);
        Assert.Contains("at MSTestTrxReport.UnitTest1.FailingTest()", trxContent, trxContent);
    }

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task TrxReport_ResultFilesUnderTestResultsDirectory_SurviveDeploymentCleanup(string tfm)
    {
        string fileName = Guid.NewGuid().ToString("N");
        string testResultsPath = Path.Combine(Path.GetTempPath(), $"mstest-trx-{Guid.NewGuid():N}");
        string sourcePathsRecord = Path.Combine(AssetFixture.TargetAssetPath, $"{Guid.NewGuid():N}.txt");
        string[] sourcePaths = [];
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.ProjectName, tfm);

        try
        {
            TestHostResult testHostResult = await testHost.ExecuteAsync(
                $"--filter \"FullyQualifiedName~ResultFilesUnderTestResultsDirectory\" --report-trx --report-trx-filename {fileName}.trx --results-directory \"{testResultsPath}\"",
                new() { ["MSTEST_RESULT_FILE_PATHS_RECORD"] = sourcePathsRecord },
                cancellationToken: TestContext.CancellationToken);

            testHostResult.AssertExitCodeIs(ExitCode.Success);
            testHostResult.AssertOutputDoesNotContain("The attachment will be skipped.");

            sourcePaths = File.ReadAllLines(sourcePathsRecord);
            Assert.HasCount(2, sourcePaths);
            foreach (string sourcePath in sourcePaths)
            {
                AssertPathIsWithinDirectory(testResultsPath, sourcePath);
                Assert.IsFalse(File.Exists(sourcePath), $"MSTest deployment cleanup should remove the original result file '{sourcePath}'.");
            }

            string trxFile = Assert.ContainsSingle(Directory.GetFiles(testResultsPath, $"{fileName}.trx", SearchOption.AllDirectories));
            var trxDocument = XDocument.Load(trxFile);
            XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
            XElement unitTestResult = trxDocument.Descendants(ns + "UnitTestResult").Single();
            string relativeResultsDirectory = unitTestResult.Attribute("relativeResultsDirectory")!.Value;
            string runDeploymentRoot = trxDocument.Descendants(ns + "Deployment").Single().Attribute("runDeploymentRoot")!.Value;
            string[] copiedResultFiles = [
                .. unitTestResult
                .Descendants(ns + "ResultFile")
                .Select(resultFile => resultFile.Attribute("path")!.Value)
                .Select(path => Path.Combine(
                    testResultsPath,
                    runDeploymentRoot,
                    "In",
                    relativeResultsDirectory,
                    path.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar))),
            ];

            Assert.HasCount(2, copiedResultFiles);
            Assert.AreSequenceEqual(["first attachment", "second attachment"], copiedResultFiles.Select(File.ReadAllText).Order(StringComparer.Ordinal).ToArray());
            Assert.AreSequenceEqual(["attachment.txt", "attachment_1.txt"], copiedResultFiles.Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
            string publishedResultDirectory = Assert.ContainsSingle(Directory.GetDirectories(testResultsPath, "MSTest-*", SearchOption.TopDirectoryOnly));
            string[] publishedResultFiles = Directory.GetFiles(publishedResultDirectory, "*", SearchOption.AllDirectories);
            Assert.HasCount(2, publishedResultFiles);
            Assert.AreSequenceEqual(["first attachment", "second attachment"], publishedResultFiles.Select(File.ReadAllText).Order(StringComparer.Ordinal).ToArray());
        }
        finally
        {
            File.Delete(sourcePathsRecord);
            foreach (string sourcePath in sourcePaths)
            {
                if (File.Exists(sourcePath))
                {
                    File.Delete(sourcePath);
                }
            }

            if (Directory.Exists(testResultsPath))
            {
                Directory.Delete(testResultsPath, recursive: true);
            }
        }
    }

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task TrxReport_TestContextDirectories_DefaultAndCompatibilitySetting(string tfm)
    {
        string defaultResultsRoot = Path.Combine(Path.GetTempPath(), $"mstest-context-{Guid.NewGuid():N}");
        string[] defaultPaths = await ExecuteDirectoryRecordingTest(
            tfm,
            useCompatibilitySetting: false,
            resultsDirectory: defaultResultsRoot);
        AssertRunDirectoryLayout(defaultPaths, defaultResultsRoot);

        string compatibilityResultsRoot = Path.Combine(Path.GetTempPath(), $"mstest-context-{Guid.NewGuid():N}");
        string[] compatibilityPaths = await ExecuteDirectoryRecordingTest(
            tfm,
            useCompatibilitySetting: true,
            resultsDirectory: compatibilityResultsRoot);
        if (TargetFrameworks.NetFramework.Contains(tfm))
        {
            AssertRunDirectoryLayout(compatibilityPaths, compatibilityResultsRoot);
        }
        else
        {
            Assert.HasCount(9, compatibilityPaths);
            string assemblyDirectory = compatibilityPaths[5];
            for (int i = 0; i < 5; i++)
            {
                AssertPathsEqual(assemblyDirectory, compatibilityPaths[i]);
            }

            Assert.AreEqual(bool.TrueString, compatibilityPaths[6]);
            Assert.AreEqual(bool.TrueString, compatibilityPaths[7]);
            Assert.AreEqual(bool.TrueString, compatibilityPaths[8]);
        }
    }

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task TrxReport_MissingResultFile_PreservesWarningAndSkipsResultFile(string tfm)
    {
        string fileName = Guid.NewGuid().ToString("N");
        string testResultsPath = Path.Combine(Path.GetTempPath(), $"mstest-trx-{Guid.NewGuid():N}");
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.ProjectName, tfm);

        try
        {
            TestHostResult testHostResult = await testHost.ExecuteAsync(
                $"--filter \"FullyQualifiedName~MissingResultFile\" --report-trx --report-trx-filename {fileName}.trx --results-directory \"{testResultsPath}\"",
                cancellationToken: TestContext.CancellationToken);

            testHostResult.AssertExitCodeIs(ExitCode.Success);
            testHostResult.AssertOutputContains("missing-result-file.txt");
            testHostResult.AssertOutputContains("The attachment will be skipped.");

            string trxFile = Assert.ContainsSingle(Directory.GetFiles(testResultsPath, $"{fileName}.trx", SearchOption.AllDirectories));
            var trxDocument = XDocument.Load(trxFile);
            XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
            Assert.IsEmpty(trxDocument.Descendants(ns + "ResultFile"));

            XElement warningRunInfo = trxDocument.Descendants(ns + "RunInfo").Single(runInfo => runInfo.Attribute("outcome")?.Value == "Warning");
            Assert.Contains("missing-result-file.txt", warningRunInfo.Value);
            Assert.IsEmpty(Directory.GetDirectories(testResultsPath, "MSTest-*", SearchOption.TopDirectoryOnly));
        }
        finally
        {
            if (Directory.Exists(testResultsPath))
            {
                Directory.Delete(testResultsPath, recursive: true);
            }
        }
    }

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        public const string ProjectName = "MSTestTrxReport";

        public string TargetAssetPath => GetAssetPath(ProjectName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (ProjectName, ProjectName,
                SourceCode
                .PatchTargetFrameworks(TargetFrameworks.All)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion));

        private const string SourceCode = """
#file MSTestTrxReport.csproj
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
    <LangVersion>latest</LangVersion>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="MSTest" Version="$MSTestVersion$" />
  </ItemGroup>

</Project>

#file UnitTest1.cs
using System;
using System.IO;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MSTestTrxReport;

[TestClass]
public class UnitTest1
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [WorkItem(1234)]
    [GitHubWorkItem("https://github.com/microsoft/testfx/issues/5678")]
    public void WorkItemTest()
    {
    }

    [TestMethod]
    [TestCategory("category\u0001")]
    public void InvalidXmlCharacterInCategory()
    {
    }

    [TestMethod]
    public void FailingTest()
    {
        Assert.AreEqual(1, 2);
    }

    [TestMethod]
    public void ResultFilesUnderTestResultsDirectory()
    {
        string firstDirectory = Path.Combine(TestContext.TestResultsDirectory!, "first");
        string secondDirectory = Path.Combine(TestContext.TestResultsDirectory!, "second");
        Directory.CreateDirectory(firstDirectory);
        Directory.CreateDirectory(secondDirectory);

        string firstAttachment = Path.Combine(firstDirectory, "attachment.txt");
        string secondAttachment = Path.Combine(secondDirectory, "attachment.txt");
        File.WriteAllText(firstAttachment, "first attachment");
        File.WriteAllText(secondAttachment, "second attachment");
        TestContext.AddResultFile(firstAttachment);
        TestContext.AddResultFile(secondAttachment);

        string sourcePathsRecord = Environment.GetEnvironmentVariable("MSTEST_RESULT_FILE_PATHS_RECORD")
            ?? throw new InvalidOperationException("MSTEST_RESULT_FILE_PATHS_RECORD is not set.");
        File.WriteAllLines(sourcePathsRecord, [firstAttachment, secondAttachment]);
    }

    [TestMethod]
    public void RecordTestContextDirectories()
    {
        string recordPath = Environment.GetEnvironmentVariable("MSTEST_TEST_CONTEXT_DIRECTORIES_RECORD")
            ?? throw new InvalidOperationException("MSTEST_TEST_CONTEXT_DIRECTORIES_RECORD is not set.");
        File.WriteAllLines(recordPath,
        [
            TestContext.TestRunDirectory!,
            TestContext.DeploymentDirectory!,
            TestContext.ResultsDirectory!,
            TestContext.TestRunResultsDirectory!,
            TestContext.TestResultsDirectory!,
            Path.GetDirectoryName(typeof(UnitTest1).Assembly.Location)!,
            Directory.Exists(TestContext.TestRunDirectory!).ToString(),
            Directory.Exists(TestContext.ResultsDirectory!).ToString(),
            Directory.Exists(TestContext.TestRunResultsDirectory!).ToString(),
        ]);
    }

    [TestMethod]
    public void MissingResultFile()
    {
        string missingAttachment = Path.Combine(TestContext.TestResultsDirectory!, "missing-result-file.txt");
        TestContext.AddResultFile(missingAttachment);
    }
}

#file NoDeploymentDirectoriesCompatibility.runsettings
<RunSettings>
  <MSTest>
    <CreateDeploymentDirectoriesWithoutDeploymentItems>false</CreateDeploymentDirectoriesWithoutDeploymentItems>
  </MSTest>
</RunSettings>
""";
    }

    public TestContext TestContext { get; set; } = null!;

    private async Task<string[]> ExecuteDirectoryRecordingTest(string tfm, bool useCompatibilitySetting, string resultsDirectory)
    {
        string recordPath = Path.Combine(AssetFixture.TargetAssetPath, $"{Guid.NewGuid():N}.txt");
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.ProjectName, tfm);
        string settingsArgument = useCompatibilitySetting
            ? $"--settings \"{Path.Combine(AssetFixture.TargetAssetPath, "NoDeploymentDirectoriesCompatibility.runsettings")}\""
            : string.Empty;

        try
        {
            TestHostResult result = await testHost.ExecuteAsync(
                $"--filter \"FullyQualifiedName~RecordTestContextDirectories\" {settingsArgument} --results-directory \"{resultsDirectory}\"",
                new() { ["MSTEST_TEST_CONTEXT_DIRECTORIES_RECORD"] = recordPath },
                cancellationToken: TestContext.CancellationToken);

            result.AssertExitCodeIs(ExitCode.Success);
            return File.ReadAllLines(recordPath);
        }
        finally
        {
            File.Delete(recordPath);
            if (Directory.Exists(resultsDirectory))
            {
                Directory.Delete(resultsDirectory, recursive: true);
            }
        }
    }

    private static void AssertRunDirectoryLayout(string[] paths, string expectedResultsRoot)
    {
        Assert.HasCount(9, paths);
        AssertPathIsWithinDirectory(expectedResultsRoot, paths[0]);
        AssertPathsEqual(Path.Combine(paths[0], "In"), paths[2]);
        AssertPathsEqual(paths[2], paths[4]);
        AssertPathsEqual(Path.Combine(paths[2], Environment.MachineName), paths[3]);

        AssertPathsEqual(paths[5], paths[1]);

        Assert.AreEqual(bool.TrueString, paths[6]);
        Assert.AreEqual(bool.TrueString, paths[7]);
        Assert.AreEqual(bool.TrueString, paths[8]);
    }

    private static void AssertPathIsWithinDirectory(string directory, string path)
    {
        string relativePath = Path.GetRelativePath(Path.GetFullPath(directory), Path.GetFullPath(path));
        Assert.IsFalse(Path.IsPathRooted(relativePath));
        Assert.IsFalse(
            relativePath.Equals("..", StringComparison.Ordinal)
            || relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal),
            $"Expected '{path}' to be within '{directory}'.");
    }

    private static void AssertPathsEqual(string expected, string actual) =>
        Assert.AreEqual(Path.GetFullPath(expected), Path.GetFullPath(actual));
}

[TestClass]
public sealed class TrxReportDataDrivenOutputTests : AcceptanceTestBase<TrxReportDataDrivenOutputTests.TestAssetFixture>
{
    /// <summary>
    /// Regression test for https://github.com/microsoft/testfx/issues/7908.
    /// Verifies that data-driven test output does not accumulate across data rows in the TRX file.
    /// Each data row's StdOut in the TRX should contain only that row's output, not output from previous rows.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task TrxReport_DataDrivenTestOutput_DoesNotAccumulateAcrossRows(string tfm)
    {
        string fileName = Guid.NewGuid().ToString("N");
        var testHost = TestHost.LocateFrom(AssetFixture.TargetAssetPath, TestAssetFixture.ProjectName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync($"--report-trx --report-trx-filename {fileName}.trx", cancellationToken: TestContext.CancellationToken);

        testHostResult.AssertExitCodeIs(ExitCode.Success);

        string trxFile = Directory.GetFiles(testHost.DirectoryName, $"{fileName}.trx", SearchOption.AllDirectories).Single();
        string trxContent = File.ReadAllText(trxFile);

        XNamespace ns = "http://microsoft.com/schemas/VisualStudio/TeamTest/2010";
        var trxDoc = XDocument.Parse(trxContent);
        var results = trxDoc.Descendants(ns + "UnitTestResult").ToList();

        // We have 3 data rows, each writing a unique marker like "UNIQUE_ROW_0_MARKER", "UNIQUE_ROW_1_MARKER", "UNIQUE_ROW_2_MARKER"
        Assert.IsGreaterThanOrEqualTo(3, results.Count, $"Expected at least 3 test results but found {results.Count}. TRX content:\n{trxContent}");

        int resultsWithOutput = 0;
        foreach (XElement result in results)
        {
            string? stdOut = result.Descendants(ns + "StdOut").FirstOrDefault()?.Value;
            if (stdOut is null)
            {
                continue;
            }

            resultsWithOutput++;

            // Count how many unique row markers appear in this single result's StdOut.
            // Each result should contain exactly ONE marker (its own row's output).
            int markerCount = 0;
            for (int i = 0; i < 3; i++)
            {
                if (stdOut.Contains($"UNIQUE_ROW_{i}_MARKER"))
                {
                    markerCount++;
                }
            }

            Assert.AreEqual(
                1,
                markerCount,
                $"Test result '{result.Attribute("testName")?.Value}' contains output from {markerCount} data rows. " +
                $"Each row should only contain its own output. StdOut:\n{stdOut}");
        }

        Assert.IsGreaterThanOrEqualTo(3, resultsWithOutput, $"Expected at least 3 test results to have StdOut output but only {resultsWithOutput} did. TRX content:\n{trxContent}");
    }

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        public const string ProjectName = "MSTestTrxDataDriven";

        public string TargetAssetPath => GetAssetPath(ProjectName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (ProjectName, ProjectName,
                SourceCode
                .PatchTargetFrameworks(TargetFrameworks.All)
                .PatchCodeWithReplace("$MicrosoftTestingPlatformVersion$", MicrosoftTestingPlatformVersion)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion));

        private const string SourceCode = """
#file MSTestTrxDataDriven.csproj
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
    <LangVersion>latest</LangVersion>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="Microsoft.Testing.Platform" Version="$MicrosoftTestingPlatformVersion$" />
    <PackageReference Include="MSTest" Version="$MSTestVersion$" />
  </ItemGroup>

</Project>

#file UnitTest1.cs
using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MSTestTrxDataDriven;

[TestClass]
public class UnitTest1
{
    [TestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void DataDrivenTestWithOutput(int row)
    {
        Console.WriteLine($"UNIQUE_ROW_{row}_MARKER");
    }
}
""";
    }

    public TestContext TestContext { get; set; } = null!;
}
