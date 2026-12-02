// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.CooperativeCancellationTestShouldObserveCancellationTokenAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class CooperativeCancellationTestShouldObserveCancellationTokenAnalyzerTests
{
    [TestMethod]
    public async Task CooperativeTimeout_TokenNotObserved_Reports()
    {
        string code = """
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000, CooperativeCancellation = true)]
                public async Task {|#0:WaitsWithoutToken|}()
                {
                    TestContext.WriteLine("start");
                    await Task.Delay(5000, CancellationToken.None);
                    await Task.Delay(5000, default(CancellationToken));
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code, Diagnostic("WaitsWithoutToken"));
    }

    [TestMethod]
    [DataRow("await Task.Delay(5000, TestContext.CancellationToken);", DisplayName = "TestContextToken")]
    [DataRow("await Task.Yield(); while (true) { TestContext.CancellationTokenSource.Token.ThrowIfCancellationRequested(); }", DisplayName = "TestContextTokenSource")]
    [DataRow("var token = TestContext.CancellationToken; await Task.Delay(5000, token);", DisplayName = "LocalCopy")]
    [DataRow("await Task.Run(() => TestContext.CancellationToken.ThrowIfCancellationRequested());", DisplayName = "Lambda")]
    [DataRow("await Helper(TestContext);", DisplayName = "TestContextPassedToHelper")]
    public async Task CooperativeTimeout_TokenObserved_DoesNotReport(string body)
    {
        string code = $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000, CooperativeCancellation = true)]
                public async Task ObservesToken()
                {
                    {{body}}
                }

                private static Task Helper(TestContext context) => Task.Delay(5000, context.CancellationToken);
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task CooperativeTimeout_CancellationTokenParameterObserved_DoesNotReport()
    {
        string code = """
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000, CooperativeCancellation = true)]
                public async Task ObservesToken(CancellationToken cancellationToken)
                    => await Task.Delay(5000, cancellationToken);
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("[Timeout(1000)]", DisplayName = "NonCooperativeTimeout")]
    [DataRow("[Timeout(1000, CooperativeCancellation = false)]", DisplayName = "ExplicitlyNonCooperative")]
    [DataRow("", DisplayName = "NoTimeout")]
    public async Task NotCooperative_DoesNotReport(string timeout)
    {
        string code = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                {{timeout}}
                public async Task Waits() => await Task.Delay(5000);
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task CooperativeTimeoutOnNonTestMethod_DoesNotReport()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestInitialize]
                [Timeout(1000, CooperativeCancellation = true)]
                public async Task Initialize() => await Task.Delay(5000);
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task GlobalCooperativeCancellation_TimeoutAttributeWithoutSetting_Reports()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public async Task {|#0:Waits|}() => await Task.Delay(5000);

                [TestMethod]
                [Timeout(1000, CooperativeCancellation = false)]
                public async Task ExplicitlyNonCooperative() => await Task.Delay(5000);

                [TestMethod]
                public async Task NoTimeout() => await Task.Delay(5000);
            }
            """;

        await VerifyWithConfigAsync(code, ["mstest_cooperative_cancellation_timeout = true"], Diagnostic("Waits"));
    }

    [TestMethod]
    public async Task GlobalCooperativeCancellationAndTestTimeout_TestWithoutTimeoutAttribute_Reports()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public async Task {|#0:NoTimeout|}() => await Task.Delay(5000);

                [TestMethod]
                [Timeout(1000, CooperativeCancellation = false)]
                public async Task ExplicitlyNonCooperative() => await Task.Delay(5000);
            }
            """;

        await VerifyWithConfigAsync(
            code,
            ["mstest_cooperative_cancellation_timeout = true", "mstest_test_timeout = 1000"],
            Diagnostic("NoTimeout"));
    }

    [TestMethod]
    [DataRow("mstest_test_timeout = 1000", DisplayName = "TimeoutWithoutCooperativeCancellation")]
    [DataRow("mstest_cooperative_cancellation_timeout = true", DisplayName = "CooperativeCancellationWithoutTimeout")]
    [DataRow("mstest_cooperative_cancellation_timeout = false\nmstest_test_timeout = 1000", DisplayName = "CooperativeCancellationDisabled")]
    [DataRow("mstest_cooperative_cancellation_timeout = true\nmstest_test_timeout = 0", DisplayName = "ZeroTimeout")]
    public async Task IncompleteGlobalConfiguration_TestWithoutTimeoutAttribute_DoesNotReport(string config)
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public async Task NoTimeout() => await Task.Delay(5000);
            }
            """;

        await VerifyWithConfigAsync(code, config.Split('\n'));
    }

    [TestMethod]
    public async Task GlobalCooperativeCancellationFromMSBuildProperty_Reports()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public async Task {|#0:Waits|}() => await Task.Delay(5000);
            }
            """;

        await VerifyWithConfigAsync(code, ["build_property.mstest_cooperative_cancellation_timeout = true"], Diagnostic("Waits"));
    }

    private static async Task VerifyWithConfigAsync(string code, string[] configLines, params DiagnosticResult[] expected)
    {
        var test = new VerifyCS.Test { TestCode = code };
        test.TestState.AnalyzerConfigFiles.Add((
            "/.globalconfig",
            $"""
            is_global = true
            {string.Join(Environment.NewLine, configLines)}
            """));
        test.ExpectedDiagnostics.AddRange(expected);
        await test.RunAsync();
    }

    private static DiagnosticResult Diagnostic(string methodName)
        => new DiagnosticResult("MSTEST0094", DiagnosticSeverity.Info)
            .WithLocation(0)
            .WithMessage($"Test method '{methodName}' uses cooperative cancellation but never observes the test cancellation token");
}
