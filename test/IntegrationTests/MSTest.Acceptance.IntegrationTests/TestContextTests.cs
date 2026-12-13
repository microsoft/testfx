// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

[TestClass]
public sealed class TestContextTests : AcceptanceTestBase<TestContextTests.TestAssetFixture>
{
    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task TestContextsAreCorrectlySet(string tfm)
    {
        var testHost = TestHost.LocateFrom(AssetFixture.ProjectPath, TestAssetFixture.ProjectName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--filter ClassName~TestContextCtor", cancellationToken: TestContext.CancellationToken);

        // Assert
        testHostResult.AssertExitCodeIs(0);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 5, skipped: 0);
    }

    [TestMethod]
    public async Task TestContext_TestData_PropertyContainsExpectedValue()
    {
        var testHost = TestHost.LocateFrom(AssetFixture.ProjectPath, TestAssetFixture.ProjectName, TargetFrameworks.NetCurrent);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--filter ClassName~TestContextData", cancellationToken: TestContext.CancellationToken);

        // Assert
        testHostResult.AssertExitCodeIs(0);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 3, skipped: 0);
    }

    [TestMethod]
    public async Task TestContext_TestException_PropertyContainsExpectedValue()
    {
        var testHost = TestHost.LocateFrom(AssetFixture.ProjectPath, TestAssetFixture.ProjectName, TargetFrameworks.NetCurrent);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--filter ClassName~TestContextException", cancellationToken: TestContext.CancellationToken);

        // Assert
        testHostResult.AssertExitCodeIs(2);
        testHostResult.AssertOutputContainsSummary(failed: 2, passed: 1, skipped: 0);
        testHostResult.AssertOutputContains("Initialization method TestContextExceptionFailingInTestInit.TInit threw exception. System.InvalidOperationException");
        testHostResult.AssertOutputContains("Test method TestContextExceptionFailingInTestMethod.TestFailingInTestMethod threw exception:");
    }

    [TestMethod]
    public async Task TestContext_TestDisplayName_PropertyContainsExpectedValue()
    {
        var testHost = TestHost.LocateFrom(AssetFixture.ProjectPath, TestAssetFixture.ProjectName, TargetFrameworks.NetCurrent);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--filter ClassName~TestContextDisplayName", cancellationToken: TestContext.CancellationToken);

        // Assert
        testHostResult.AssertExitCodeIs(0);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 4, skipped: 0);
    }

    [TestMethod]
    public async Task TestContext_Properties_ConsidersClassTypeCorrectly()
    {
        var testHost = TestHost.LocateFrom(AssetFixture.ProjectPath, TestAssetFixture.ProjectName, TargetFrameworks.NetCurrent);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--filter ClassName~TestContextTestPropertyImpl", cancellationToken: TestContext.CancellationToken);

        // Assert
        testHostResult.AssertExitCodeIs(0);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
    }

    [TestMethod]
    [DynamicData(nameof(TargetFrameworks.AllForDynamicData), typeof(TargetFrameworks))]
    public async Task TestContext_Current_ReturnsCorrectInstance(string tfm)
    {
        var testHost = TestHost.LocateFrom(AssetFixture.ProjectPath, TestAssetFixture.ProjectName, tfm);
        TestHostResult testHostResult = await testHost.ExecuteAsync("--filter ClassName~TestContextCurrent", cancellationToken: TestContext.CancellationToken);

        // Assert
        testHostResult.AssertExitCodeIs(0);
        testHostResult.AssertOutputContainsSummary(failed: 0, passed: 1, skipped: 0);
    }

    public static IEnumerable<object[]> AttemptIdentityCases()
        => AllTfmsAndMetadataModes().Where(data => (MetadataMode)data[1] != MetadataMode.AotSourceGeneration);

    [TestMethod]
    [DynamicData(nameof(AttemptIdentityCases))]
    public async Task TestContext_AttemptIdentity_DistinguishesRowsAndRetries(string tfm, MetadataMode metadataMode)
    {
        var testHost = TestHost.LocateFrom(AssetFixture.ProjectPath, TestAssetFixture.ProjectName, tfm, metadataMode: metadataMode);
        TestHostResult result = await testHost.ExecuteAsync(
            "--filter ClassName~TestContextAttemptIdentity --settings attempts.runsettings",
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(0);
        result.AssertOutputContainsSummary(failed: 0, passed: 5, skipped: 0);
    }

    public sealed class TestAssetFixture() : TestAssetFixtureBase()
    {
        public const string ProjectName = "TestTestContext";

        public string ProjectPath => GetAssetPath(ProjectName);

        public override (string ID, string Name, string Code) GetAssetsToGenerate() => (ProjectName, ProjectName,
                SourceCode
                .PatchTargetFrameworks(TargetFrameworks.All)
                .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion));

        private const string SourceCode = """"
#file TestTestContext.csproj
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <EnableMSTestRunner>true</EnableMSTestRunner>
    <TargetFrameworks>$TargetFrameworks$</TargetFrameworks>
    <LangVersion>preview</LangVersion>

    <!--
        This property is not required by users and is only set to simplify our testing infrastructure. When testing out in local or ci,
        we end up with a -dev or -ci version which will lose resolution over -preview dependency of code coverage. Because we want to
        ensure we are testing with locally built version, we force adding the platform dependency.
    -->
    <EnableMicrosoftTestingPlatform>true</EnableMicrosoftTestingPlatform>
  </PropertyGroup>

  <ItemGroup>
    <PackageReference Include="MSTest" Version="$MSTestVersion$" />
    <None Update="attempts.runsettings" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>

</Project>

#file attempts.runsettings
<RunSettings>
  <MSTest>
    <Parallelize>
      <Workers>2</Workers>
      <Scope>MethodLevel</Scope>
    </Parallelize>
  </MSTest>
</RunSettings>

#file UnitTest1.cs
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
#if NETFRAMEWORK
using System.Runtime.Remoting.Messaging;
#endif
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public class TestContextCtorWithReadOnlyProperty
{
    public TestContextCtorWithReadOnlyProperty(TestContext testContext)
    {
        TestContext = testContext;
    }

    public TestContext TestContext { get; }

    [TestMethod]
    public void TestMethod()
    {
        TestContext.WriteLine("Method TestContextCtorWithReadOnlyProperty.TestMethod() was called");
        Assert.IsNotNull(TestContext);
    }
}

[TestClass]
public class TestContextCtor
{
    protected TestContext _testContext;

    public TestContextCtor(TestContext testContext)
    {
        _testContext = testContext;
    }

    [TestMethod]
    public void TestMethod()
    {
        _testContext.WriteLine("Method TestContextCtor.TestMethod() was called");
        Assert.IsNotNull(_testContext);
    }
}

[TestClass]
public class TestContextCtorAndProperty
{
    private TestContext _testContext;
    private static AsyncLocal<string> s_asyncLocal = new();

    public TestContextCtorAndProperty(TestContext testContext)
    {
        _testContext = testContext;
    }

    public TestContext TestContext
    {
        get => field;
        set
        {
            field = value;
            s_asyncLocal.Value = "TestContext is set";
        }
    }

    [TestMethod]
    public void TestMethod()
    {
        _testContext.WriteLine("Method TestContextCtorAndProperty.TestMethod() was called");
        TestContext.WriteLine("Method TestContextCtorAndProperty.TestMethod() was called");
        Assert.IsNotNull(_testContext);
        Assert.IsNotNull(TestContext);
        Assert.AreEqual("TestContext is set", s_asyncLocal.Value);
#if NETFRAMEWORK
        Assert.AreEqual("Value from TestInitialize", CallContext.HostContext);
#endif
    }

#if NETFRAMEWORK
    [TestInitialize]
    public void TestInitialize()
    {
        CallContext.HostContext = "Value from TestInitialize";
    }
#endif
}

[TestClass]
public class TestContextCtorDerived : TestContextCtor
{
    public TestContextCtorDerived(TestContext testContext)
        : base(testContext)
    {
    }

    [TestMethod]
    public void DerivedTestMethod()
    {
        _testContext.WriteLine("Method TestContextCtorDerived.DerivedTestMethod() was called");
        Assert.IsNotNull(_testContext);
    }
}

[TestClass]
public class TestContextDataFromNonParameterizedMethod
{
    public TestContext TestContext { get; set; }

    [TestInitialize]
    public void TInit()
    {
        AssertTestContextData();
    }

    [TestMethod]
    public void Test()
    {
        AssertTestContextData();
    }

    [TestCleanup]
    public void TCleanup()
    {
        AssertTestContextData();
    }

    private void AssertTestContextData()
    {
        Assert.IsNull(TestContext.TestData);
    }
}

[TestClass]
public class TestContextDataFromDataRow
{
    public TestContext TestContext { get; set; }

    [TestInitialize]
    public void TInit()
    {
        AssertTestContextData();
    }

    [TestMethod]
    [DataRow(1, "ok")]
    public void Test(int i, string s)
    {
        AssertTestContextData();
    }

    [TestCleanup]
    public void TCleanup()
    {
        AssertTestContextData();
    }

    private void AssertTestContextData()
    {
        Assert.IsNotNull(TestContext.TestData);
        Assert.AreEqual(2, TestContext.TestData.Length);
        Assert.AreEqual(1, TestContext.TestData[0]);
        Assert.AreEqual("ok", TestContext.TestData[1]);
    }
}

[TestClass]
public class TestContextDataFromDynamicData
{
    public TestContext TestContext { get; set; }

    [TestInitialize]
    public void TInit()
    {
        AssertTestContextData();
    }

    [TestMethod]
    [DynamicData(nameof(GetData), DynamicDataSourceType.Method)]
    public void Test(int i, string s)
    {
        AssertTestContextData();
    }

    [TestCleanup]
    public void TCleanup()
    {
        AssertTestContextData();
    }

    private void AssertTestContextData()
    {
        Assert.IsNotNull(TestContext.TestData);
        Assert.AreEqual(2, TestContext.TestData.Length);
        Assert.AreEqual(1, TestContext.TestData[0]);
        Assert.AreEqual("ok", TestContext.TestData[1]);
    }

    private static IEnumerable<object[]> GetData()
    {
        yield return new object[] { 1, "ok" };
    }
}

[TestClass]
public class TestContextExceptionFailingInTestInit
{
    public TestContext TestContext { get; set; }

    [TestInitialize]
    public void TInit()
    {
        Assert.IsNull(TestContext.TestException);
        throw new InvalidOperationException();
    }

    [TestMethod]
    public void TestFailingInTestInit()
    {
    }

    [TestCleanup]
    public void TCleanup()
    {
        Assert.IsNotNull(TestContext.TestException);
        Assert.IsInstanceOfType<InvalidOperationException>(TestContext.TestException);
    }
}

[TestClass]
public class TestContextExceptionFailingInTestMethod
{
    public TestContext TestContext { get; set; }

    [TestInitialize]
    public void TInit()
    {
        Assert.IsNull(TestContext.TestException);
    }

    [TestMethod]
    public void TestFailingInTestMethod()
    {
        Assert.IsNull(TestContext.TestException);
        throw new NotSupportedException();
    }

    [TestCleanup]
    public void TCleanup()
    {
        Assert.IsNotNull(TestContext.TestException);
        Assert.IsInstanceOfType<NotSupportedException>(TestContext.TestException);
    }
}

[TestClass]
public class TestContextExceptionNotFailing
{
    public TestContext TestContext { get; set; }

    [TestInitialize]
    public void TInit()
    {
        Assert.IsNull(TestContext.TestException);
    }

    [TestMethod]
    public void TestNotFailing()
    {
        Assert.IsNull(TestContext.TestException);
    }

    [TestCleanup]
    public void TCleanup()
    {
        Assert.IsNull(TestContext.TestException);
    }
}

// NOTE: We are not testing all possible combinations of display name as it's covered by some other tests.
// We just want to ensure that the main paths of getting the computed display name are covered.
[TestClass]
public class TestContextDisplayName
{
    public TestContext TestContext { get; set; }

    [TestMethod(DisplayName = "Custom name")]
    public void TestCustomName()
    {
        Assert.AreEqual("Custom name", TestContext.TestDisplayName);
    }

    [TestMethod]
    public void TestMethod()
    {
        Assert.AreEqual("TestMethod", TestContext.TestDisplayName);
    }

    [TestMethod(DisplayName = "Custom name")]
    [DataRow(42)]
    public void TestCustomNameDataRow(int i)
    {
        Assert.AreEqual("Custom name (42)", TestContext.TestDisplayName);
    }

    [TestMethod(DisplayName = "Custom name")]
    [DynamicData(nameof(Data))]
    public void TestCustomNameDynamicData(bool b)
    {
        Assert.AreEqual("Custom name (True)", TestContext.TestDisplayName);
    }

    public static IEnumerable<object[]> Data
    {
        get
        {
            yield return new object[] { true };
        }
    }
}

[TestClass]
public abstract class TestContextTestPropertyBase
{
    private readonly TestContext _testContext;

    protected TestContextTestPropertyBase(TestContext testContext)
        => _testContext = testContext;

    [TestMethod]
    public void TestMethod()
    {
        var value = (string)_testContext.Properties["MyProp"];
        Assert.AreEqual("MyValue", value);
    }
}

[TestClass]
[TestProperty("MyProp", "MyValue")]
public class TestContextTestPropertyImpl : TestContextTestPropertyBase
{
    public TestContextTestPropertyImpl(TestContext testContext) : base(testContext)
    {
    }
}

#pragma warning disable MSTESTEXP // TestContext.Current is experimental
[TestClass]
public class TestContextCurrentAllLifecycle
    : IDisposable
#if NET
    , IAsyncDisposable
#endif
{
    public TestContext TestContext { get; set; }

    [AssemblyInitialize]
    public static async Task AssemblyInit(TestContext context)
    {
        await Task.Yield();
        Assert.AreSame(context, TestContext.Current);
        Assert.IsNull(context.TestAttemptId);
    }

    [ClassInitialize]
    public static async Task ClassInit(TestContext context)
    {
        await Task.Yield();
        Assert.AreSame(context, TestContext.Current);
    }

    public TestContextCurrentAllLifecycle(TestContext testContext)
    {
        Assert.AreSame(testContext, TestContext.Current);
    }

    [TestInitialize]
    public async Task TestInit()
    {
        await Task.Yield();
        Assert.AreSame(TestContext, TestContext.Current);
    }

    [TestMethod]
    public async Task TestMethod()
    {
        await Task.Yield();
        Assert.AreSame(TestContext, TestContext.Current);
    }

    [TestCleanup]
    public async Task TestCleanup()
    {
        await Task.Yield();
        Assert.AreSame(TestContext, TestContext.Current);
    }

    public void Dispose()
    {
        Assert.AreSame(TestContext, TestContext.Current);
    }

#if NET
    public async ValueTask DisposeAsync()
    {
        await Task.Yield();
        Assert.AreSame(TestContext, TestContext.Current);
    }
#endif

    [ClassCleanup]
    public static async Task ClassCleanup(TestContext context)
    {
        await Task.Yield();
        Assert.AreSame(context, TestContext.Current);
    }

    [AssemblyCleanup]
    public static async Task AssemblyCleanup(TestContext context)
    {
        await Task.Yield();
        Assert.AreSame(context, TestContext.Current);
        Assert.IsNull(context.TestAttemptId);
    }
}

[TestClass]
public sealed class TestContextAttemptIdentity : IDisposable
{
    private static readonly ConcurrentDictionary<Guid, string> s_attempts = new();
    private readonly TestContext _context;
    private readonly Guid _id;

    [ClassInitialize]
    public static void InitializeClass(TestContext context)
        => Assert.IsNull(context.TestAttemptId);

    [GlobalTestInitialize]
    public static async Task InitializeAttempt(TestContext context)
    {
        if (context.FullyQualifiedTestClassName != nameof(TestContextAttemptIdentity))
            return;

        await Task.Yield();
        Assert.IsNotNull(context.TestAttemptId);
        Guid id = context.TestAttemptId.Value;
        Assert.AreNotEqual(Guid.Empty, id);
        Assert.IsTrue(s_attempts.TryAdd(id, $"{context.TestName}|{context.TestRunCount}|{context.TestData?.FirstOrDefault()}"),
            "Each row and retry must have a distinct attempt ID.");
        context.Properties["attempt-id"] = id;
    }

    public TestContextAttemptIdentity(TestContext context)
    {
        _context = context;
        _id = (Guid)context.Properties["attempt-id"];
        CheckIdentity();
    }

    private void CheckIdentity()
        => Assert.AreEqual((Guid?)_id, _context.TestAttemptId);

    [TestInitialize]
    public async Task Initialize()
    {
        await Task.Yield();
        CheckIdentity();
    }

    [TestMethod]
    public void Normal()
    {
        CheckIdentity();
        Assert.AreEqual(1, _context.TestRunCount);
    }

    [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Fold)]
    [DataRow(11, DisplayName = "same name")]
    [DataRow(29, DisplayName = "same name")]
    [Retry(1)]
    public async Task Folded(int row)
    {
        await Task.Yield();
        CheckIdentity();
        Assert.AreEqual(row, _context.TestData[0]);
        Assert.AreEqual(2, _context.TestRunCount);
    }

    [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Unfold)]
    [DataRow(11, DisplayName = "same name")]
    [DataRow(29, DisplayName = "same name")]
    [Retry(1)]
    public async Task Unfolded(int row)
    {
        await Task.Yield();
        CheckIdentity();
        Assert.AreEqual(row, _context.TestData[0]);
        Assert.AreEqual(2, _context.TestRunCount);
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        await Task.Yield();
        CheckIdentity();
    }

    public void Dispose() => CheckIdentity();

    [GlobalTestCleanup]
    public static async Task CleanupAttempt(TestContext context)
    {
        if (context.FullyQualifiedTestClassName != nameof(TestContextAttemptIdentity))
            return;

        await Task.Yield();
        Assert.AreEqual((Guid?)context.Properties["attempt-id"], context.TestAttemptId);
    }

    [ClassCleanup]
    public static void CleanupClass(TestContext context)
    {
        Assert.IsNull(context.TestAttemptId);
        Assert.AreEqual(
            """
            Folded|1|11
            Folded|1|29
            Folded|2|11
            Folded|2|29
            Normal|1|
            Unfolded|1|11
            Unfolded|1|29
            Unfolded|2|11
            Unfolded|2|29
            """.Replace("\r", string.Empty),
            string.Join(Environment.NewLine, s_attempts.Values.OrderBy(value => value, StringComparer.Ordinal)).Replace("\r", string.Empty));
    }
}
#pragma warning restore MSTESTEXP // TestContext.Current is experimental
"""";
    }

    public TestContext TestContext { get; set; }
}
