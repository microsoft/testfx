// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.TestWithTimeoutShouldObserveCancellationTokenAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class TestWithTimeoutShouldObserveCancellationTokenAnalyzerTests
{
    [TestMethod]
    [DataRow("[Timeout(1000)]", DisplayName = "NonCooperativeTimeout")]
    [DataRow("[Timeout(1000, CooperativeCancellation = true)]", DisplayName = "CooperativeTimeout")]
    [DataRow("[Timeout(1000, CooperativeCancellation = false)]", DisplayName = "ExplicitlyNonCooperativeTimeout")]
    public async Task Timeout_TokenNotObserved_Reports(string timeout)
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
                {{timeout}}
                public async Task {|#0:WaitsWithoutToken|}()
                {
                    TestContext.WriteLine("start");
                    Thread.Sleep(5000);
                    await Task.Delay(5000, CancellationToken.None);
                    await Task.Delay(5000, default(CancellationToken));
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code, Diagnostic("WaitsWithoutToken"));
    }

    [TestMethod]
    [DataRow("var token = CancellationToken.None; await Task.Delay(5000, token);", DisplayName = "LocalFromNone")]
    [DataRow("CancellationToken token = default; token = CancellationToken.None; await Task.Delay(5000, token);", DisplayName = "LocalAssignedNone")]
    [DataRow("using var cts = new CancellationTokenSource(); await Task.Delay(5000, cts.Token);", DisplayName = "UnrelatedTokenSource")]
    [DataRow("await Task.Delay(5000, new CancellationTokenSource(100).Token);", DisplayName = "InlineUnrelatedTokenSource")]
    [DataRow("using var cts = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken.None); await Task.Delay(5000, cts.Token);", DisplayName = "LinkedToNone")]
    public async Task Timeout_OnlyUnrelatedTokensObserved_Reports(string body)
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
                [Timeout(1000)]
                public async Task {|#0:UsesUnrelatedToken|}()
                {
                    {{body}}
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code, Diagnostic("UsesUnrelatedToken"));
    }

    [TestMethod]
    [DataRow("await Task.Delay(5000, TestContext.CancellationToken);", DisplayName = "TestContextToken")]
    [DataRow("await Task.Yield(); while (true) { TestContext.CancellationTokenSource.Token.ThrowIfCancellationRequested(); }", DisplayName = "TestContextTokenSource")]
    [DataRow("var token = TestContext.CancellationToken; await Task.Delay(5000, token);", DisplayName = "LocalCopy")]
    [DataRow("var token = CancellationToken.None; token = TestContext.CancellationToken; await Task.Delay(5000, token);", DisplayName = "LocalReassignedToTestToken")]
    [DataRow("var source = TestContext.CancellationTokenSource; var token = source.Token; await Task.Delay(5000, token);", DisplayName = "LocalChain")]
    [DataRow("using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken); await Task.Delay(5000, cts.Token);", DisplayName = "LinkedTokenSource")]
    [DataRow("await Task.Delay(5000, _linked.Token);", DisplayName = "TestClassField")]
    [DataRow("await Task.Run(() => TestContext.CancellationToken.ThrowIfCancellationRequested());", DisplayName = "Lambda")]
    [DataRow("await Helper(TestContext);", DisplayName = "TestContextPassedToHelper")]
    public async Task Timeout_TokenObserved_DoesNotReport(string body)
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
                [Timeout(1000)]
                public async Task ObservesToken()
                {
                    {{body}}
                }

                private static Task Helper(TestContext context) => Task.Delay(5000, context.CancellationToken);

                private CancellationTokenSource _linked;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task Timeout_CancellationTokenParameterObserved_DoesNotReport()
    {
        string code = """
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public async Task ObservesToken(CancellationToken cancellationToken)
                    => await Task.Delay(5000, cancellationToken);
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("await Task.Delay(5000);", DisplayName = "OverloadWithToken")]
    [DataRow("Thread.Sleep(10); await Task.Delay(5000);", DisplayName = "UnobservableCallAlongsideOverloadWithToken")]
    [DataRow("await WaitAsync();", DisplayName = "OptionalTokenParameter")]
    public async Task Timeout_CallReportedByFlowTestContextCancellationToken_DoesNotReport(string body)
    {
        // MSTEST0049 reports these calls and offers a fix that passes the test token.
        string code = $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public async Task Waits()
                {
                    {{body}}
                }

                private static Task WaitAsync(CancellationToken cancellationToken = default) => Task.Delay(5000, cancellationToken);
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("", DisplayName = "NoTimeout")]
    [DataRow("[Timeout(0)]", DisplayName = "ZeroTimeout")]
    [DataRow("[Timeout(-1)]", DisplayName = "NegativeTimeout")]
    public async Task NoValidTimeout_DoesNotReport(string timeout)
    {
        string code = $$"""
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                {{timeout}}
                public void Waits() => Thread.Sleep(5000);
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task TimeoutOnNonTestMethod_DoesNotReport()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestInitialize]
                [Timeout(1000)]
                public void Initialize() => Thread.Sleep(5000);
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("mstest_test_timeout = 1000", DisplayName = "AnalyzerConfig")]
    [DataRow("build_property.mstest_test_timeout = 1000", DisplayName = "MSBuildProperty")]
    public async Task GlobalTestTimeout_TestWithoutTimeoutAttribute_Reports(string config)
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void {|#0:NoTimeoutAttribute|}() => Thread.Sleep(5000);

                [TestMethod]
                [Timeout(0)]
                public void InvalidTimeoutAttribute() => Thread.Sleep(5000);

                [TestInitialize]
                public void Initialize() => Thread.Sleep(5000);
            }
            """;

        await VerifyWithConfigAsync(code, config, Diagnostic("NoTimeoutAttribute"));
    }

    [TestMethod]
    [DataRow("mstest_test_timeout = 0", DisplayName = "ZeroTimeout")]
    [DataRow("mstest_test_timeout = invalid", DisplayName = "InvalidTimeout")]
    [DataRow("mstest_cooperative_cancellation_timeout = true", DisplayName = "CooperativeCancellationWithoutTimeout")]
    public async Task NoGlobalTestTimeout_TestWithoutTimeoutAttribute_DoesNotReport(string config)
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NoTimeoutAttribute() => Thread.Sleep(5000);
            }
            """;

        await VerifyWithConfigAsync(code, config);
    }

    private static async Task VerifyWithConfigAsync(string code, string config, params DiagnosticResult[] expected)
    {
        var test = new VerifyCS.Test { TestCode = code };
        test.TestState.AnalyzerConfigFiles.Add((
            "/.globalconfig",
            $"""
            is_global = true
            {config}
            """));
        test.ExpectedDiagnostics.AddRange(expected);
        await test.RunAsync();
    }

    private static DiagnosticResult Diagnostic(string methodName)
        => new DiagnosticResult("MSTEST0094", DiagnosticSeverity.Info)
            .WithLocation(0)
            .WithMessage($"Test method '{methodName}' has a timeout but never observes the test cancellation token");
}
