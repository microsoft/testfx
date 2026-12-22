// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;

using FlowVerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.FlowTestContextCancellationTokenAnalyzer,
    MSTest.Analyzers.FlowTestContextCancellationTokenFixer>;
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
    [DataRow(false, DisplayName = "NestedLinkedSourcesUnrelatedToken")]
    [DataRow(true, DisplayName = "NestedLinkedSourcesTestToken")]
    public async Task Timeout_NestedLinkedTokenSources_RespectTokenOrigin(bool usesTestToken)
    {
        string methodName = usesTestToken ? "ObservesNestedToken" : "{|#0:UsesUnrelatedNestedToken|}";
        string parameter = usesTestToken ? "CancellationToken root" : string.Empty;
        string rootDeclaration = usesTestToken ? string.Empty : "CancellationToken root = CancellationToken.None;";
        string nestedToken = CreateNestedLinkedTokenExpression("root", 8);
        string code = $$"""
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public void {{methodName}}({{parameter}})
                {
                    {{rootDeclaration}}
                    CancellationToken token = {{nestedToken}};
                    _ = token.IsCancellationRequested;
                }
            }
            """;

        if (usesTestToken)
        {
            await VerifyCS.VerifyAnalyzerAsync(code);
        }
        else
        {
            await VerifyCS.VerifyAnalyzerAsync(code, Diagnostic("UsesUnrelatedNestedToken"));
        }
    }

    [TestMethod]
    [DataRow("await Task.Delay(5000, TestContext.CancellationToken);", DisplayName = "TestContextToken")]
    [DataRow("await Task.Yield(); while (true) { TestContext.CancellationTokenSource.Token.ThrowIfCancellationRequested(); }", DisplayName = "TestContextTokenSource")]
    [DataRow("var token = TestContext.CancellationToken; await Task.Delay(5000, token);", DisplayName = "LocalCopy")]
    [DataRow("var token = await GetTestTokenAsync(); await Task.Delay(5000, token);", DisplayName = "AsyncLocalCopy")]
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
                private Task<CancellationToken> GetTestTokenAsync() => Task.FromResult(TestContext.CancellationToken);

                private CancellationTokenSource _linked;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("await Task.Delay(5000, cancellationToken);", DisplayName = "Argument")]
    [DataRow("_ = cancellationToken.IsCancellationRequested; await Task.Yield();", DisplayName = "PropertyRead")]
    [DataRow("if (cancellationToken.IsCancellationRequested) { await Task.Yield(); }", DisplayName = "ConditionRead")]
    [DataRow("Observe(ref cancellationToken); await Task.Yield();", DisplayName = "RefArgument")]
    public async Task Timeout_CancellationTokenParameterObserved_DoesNotReport(string body)
    {
        string code = $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public async Task ObservesToken(CancellationToken cancellationToken)
                {
                    {{body}}
                }

                private static void Observe(ref CancellationToken token) => _ = token.IsCancellationRequested;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("token = default;", DisplayName = "AssignmentTarget")]
    [DataRow("SetToken(out token);", DisplayName = "OutArgument")]
    public async Task Timeout_TokenParameterOnlyWritten_Reports(string body)
    {
        string code = $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public void {|#0:WritesToken|}(CancellationToken token)
                {
                    {{body}}
                    Thread.Sleep(5000);
                }

                private static void SetToken(out CancellationToken token) => token = default;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code, Diagnostic("WritesToken"));
    }

    [TestMethod]
    [DataRow("GetToken(out var token); await Task.Delay(5000, token);", DisplayName = "OutDeclaration")]
    [DataRow("CancellationToken token; GetToken(out token); await Task.Delay(5000, token);", DisplayName = "OutLocal")]
    [DataRow("CancellationToken token = default; ReplaceToken(ref token); await Task.Delay(5000, token);", DisplayName = "RefLocal")]
    [DataRow("GetToken(out var token); var copy = token; await Task.Delay(5000, copy);", DisplayName = "CopiedOutToken")]
    [DataRow("GetToken(out var token); Observe(ref token); await Task.Yield();", DisplayName = "OutTokenPassedByRef")]
    [DataRow("CancellationToken token = default; if (Environment.TickCount > 0) { GetToken(out token); } await Task.Delay(5000, token);", DisplayName = "ConditionalOut")]
    [DataRow("CancellationToken token = default; while (Environment.TickCount > 0) { ReplaceToken(ref token); } await Task.Yield();", DisplayName = "RefInLoop")]
    [DataRow("CancellationToken token; try { GetToken(out token); } finally { } await Task.Delay(5000, token);", DisplayName = "OutInTry")]
    [DataRow("CancellationToken token = default; while (Environment.TickCount > 0) { _ = token.IsCancellationRequested; GetToken(out token); try { } finally { } } await Task.Yield();", DisplayName = "EarlierReadOnNextIteration")]
    [DataRow("CancellationToken token = default; start: _ = token.IsCancellationRequested; if (Environment.TickCount > 0) { GetToken(out token); goto start; } try { } finally { } await Task.Yield();", DisplayName = "EarlierReadAfterGoto")]
    [DataRow("CancellationToken token = default; try { try { throw new Exception(); } finally { _ = token.IsCancellationRequested; } } catch (Exception) when (SupplyToken(out token)) { } await Task.Yield();", DisplayName = "CatchFilterBeforeFinally")]
    [DataRow("GetSource(out var source); await Task.Delay(5000, source.Token);", DisplayName = "OutTokenSource")]
    [DataRow("CancellationToken token = default; Action assign = () => GetToken(out token); assign(); await Task.Delay(5000, token);", DisplayName = "OutInLambda")]
    public async Task Timeout_ConsumedRefOrOutToken_DoesNotReport(string body)
    {
        string code = $$"""
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public async Task ConsumesToken()
                {
                    {{body}}
                }

                private void GetToken(out CancellationToken token) => token = TestContext.CancellationToken;
                private void GetSource(out CancellationTokenSource source) => source = TestContext.CancellationTokenSource;
                private void ReplaceToken(ref CancellationToken token) => token = TestContext.CancellationToken;
                private bool SupplyToken(out CancellationToken token) { token = TestContext.CancellationToken; return true; }
                private static void Observe(ref CancellationToken token) => _ = token.IsCancellationRequested;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("GetToken(out var token);", DisplayName = "OutDeclarationOnly")]
    [DataRow("CancellationToken token; GetToken(out token);", DisplayName = "OutLocalOnly")]
    [DataRow("CancellationToken token = default; ReplaceToken(ref token);", DisplayName = "RefUnrelatedTokenOnly")]
    [DataRow("CancellationToken token = default; _ = token.IsCancellationRequested; GetToken(out token);", DisplayName = "ReadBeforeOut")]
    [DataRow("GetToken(out var token); token = default; _ = token.IsCancellationRequested;", DisplayName = "OutTokenOverwritten")]
    [DataRow("CancellationToken token = default; ReplaceToken(ref token); token = CancellationToken.None; _ = token.IsCancellationRequested;", DisplayName = "RefTokenOverwritten")]
    [DataRow("CancellationToken token = default; AssignAndObserve(out token, token);", DisplayName = "OtherArgumentReadBeforeOut")]
    [DataRow("CancellationToken token = default; try { Thread.Sleep(0); } finally { } ReplaceToken(ref token);", DisplayName = "RefUnrelatedTokenAfterTry")]
    [DataRow("CancellationToken token = default; _ = token.IsCancellationRequested; try { Thread.Sleep(0); } finally { } GetToken(out token);", DisplayName = "ReadBeforeOutAfterTry")]
    [DataRow("CancellationToken token = default; try { Thread.Sleep(0); } finally { } AssignAndObserve(out token, token);", DisplayName = "OtherArgumentReadBeforeOutAfterTry")]
    public async Task Timeout_RefOrOutTokenNotObserved_Reports(string body)
    {
        string code = $$"""
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public void {|#0:DoesNotConsumeToken|}()
                {
                    {{body}}
                    Thread.Sleep(5000);
                }

                private void GetToken(out CancellationToken token) => token = TestContext.CancellationToken;
                private void ReplaceToken(ref CancellationToken token) => token = TestContext.CancellationToken;
                private void AssignAndObserve(out CancellationToken token, CancellationToken previous)
                {
                    _ = previous.IsCancellationRequested;
                    token = TestContext.CancellationToken;
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code, Diagnostic("DoesNotConsumeToken"));
    }

    [TestMethod]
    [DataRow("await Task.Delay(5000, _tokens[0]);", DisplayName = "ArrayElement")]
    [DataRow("var token = _tokens[0]; await Task.Delay(5000, token);", DisplayName = "CopiedArrayElement")]
    [DataRow("await Task.Delay(5000, _sources[0].Token);", DisplayName = "TokenSourceArrayElement")]
    public async Task Timeout_TokenReadFromArray_DoesNotReport(string body)
    {
        string code = $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private CancellationToken[] _tokens;
                private CancellationTokenSource[] _sources;

                [TestMethod]
                [Timeout(1000)]
                public async Task ConsumesToken()
                {
                    {{body}}
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("_tokens[0] = default;", DisplayName = "ArrayElementAssignment")]
    [DataRow("GetToken(out _tokens[0]);", DisplayName = "ArrayElementOutArgument")]
    public async Task Timeout_ArrayElementOnlyWritten_Reports(string body)
    {
        string code = $$"""
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private CancellationToken[] _tokens;

                [TestMethod]
                [Timeout(1000)]
                public void {|#0:WritesToken|}()
                {
                    {{body}}
                    Thread.Sleep(5000);
                }

                private static void GetToken(out CancellationToken token) => token = default;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code, Diagnostic("WritesToken"));
    }

    [TestMethod]
    [DataRow("token = CancellationToken.None; await Task.Delay(5000, token);", DisplayName = "None")]
    [DataRow("token = default; await Task.Delay(5000, token);", DisplayName = "Default")]
    [DataRow("token = new CancellationTokenSource().Token; await Task.Delay(5000, token);", DisplayName = "UnrelatedSource")]
    [DataRow("token = default; var copy = token; await Task.Delay(5000, copy);", DisplayName = "CopiedAfterOverwrite")]
    [DataRow("token = default; (CancellationToken copy, int number) = (token, 1); _ = number; await Task.Delay(5000, copy);", DisplayName = "DeconstructedAfterOverwrite")]
    [DataRow("if (Environment.TickCount > 0) { token = default; } else { token = CancellationToken.None; } await Task.Delay(5000, token);", DisplayName = "BothBranches")]
    [DataRow("while (Environment.TickCount > 0) { token = default; await Task.Delay(5000, token); }", DisplayName = "OverwriteInsideLoop")]
    [DataRow("token = default; token = new CancellationToken(token.IsCancellationRequested); await Task.Yield();", DisplayName = "ReadInReassignmentAfterOverwrite")]
    public async Task Timeout_OverwrittenTokenParameter_Reports(string body)
    {
        string code = $$"""
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public async Task {|#0:UsesOverwrittenToken|}(CancellationToken token)
                {
                    {{body}}
                }
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(Diagnostic("UsesOverwrittenToken"));
        await test.RunAsync();
    }

    [TestMethod]
    [DataRow("await Task.Delay(10, token); token = CancellationToken.None;", DisplayName = "ReadBeforeOverwrite")]
    [DataRow("if (Environment.TickCount > 0) { token = default; } await Task.Delay(5000, token);", DisplayName = "OneBranch")]
    [DataRow("if (Environment.TickCount > 0) goto UseToken; token = default; UseToken: await Task.Delay(5000, token);", DisplayName = "GotoSkipsOverwrite")]
    [DataRow("token = default; if (Environment.TickCount > 0) { token = GetToken(); } await Task.Delay(5000, token);", DisplayName = "PossibleReplacement")]
    [DataRow("token = default; void Reset() => token = GetToken(); Reset(); await Task.Delay(5000, token);", DisplayName = "CapturedReplacement")]
    [DataRow("token = default; GetToken(out var replacement); while (Environment.TickCount > 0) { await Task.Delay(10, token); token = replacement; }", DisplayName = "LoopPossibleReplacement")]
    [DataRow("token = default; (token, _) = GetTokenPair(); await Task.Delay(5000, token);", DisplayName = "TupleReplacement")]
    [DataRow("token = default; token = new DerivedTokenSource().Token; await Task.Delay(5000, token);", DisplayName = "TokenFromDerivedSource")]
    public async Task Timeout_TokenParameterMayStillBeObserved_DoesNotReport(string body)
    {
        string code = $$"""
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public async Task MayObserveToken(CancellationToken token)
                {
                    {{body}}
                }

                private static CancellationToken GetToken() => default;
                private void GetToken(out CancellationToken token) => token = TestContext.CancellationToken;
                private (CancellationToken, int) GetTokenPair() => (TestContext.CancellationToken, 0);

                private sealed class DerivedTokenSource : CancellationTokenSource
                {
                }
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        await test.RunAsync();
    }

    [TestMethod]
    [DataRow("TestContext context; GetContext(out context);", DisplayName = "DeclaredLocal")]
    [DataRow("GetContext(out TestContext context);", DisplayName = "OutDeclaration")]
    public async Task Timeout_OutTestContextDoesNotObserveCancellation_Reports(string body)
    {
        string code = $$"""
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public void {|#0:WritesContext|}()
                {
                    {{body}}
                    Thread.Sleep(5000);
                }

                private static void GetContext(out TestContext context) => context = null!;
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(Diagnostic("WritesContext"));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Timeout_RefTestContextPassedToHelper_DoesNotReport()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public void DelegatesToHelper()
                {
                    TestContext context = TestContext;
                    Observe(ref context);
                    Thread.Sleep(5000);
                }

                private static void Observe(ref TestContext context)
                    => context.CancellationToken.ThrowIfCancellationRequested();
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Timeout_NonTrailingDataToken_Reports()
    {
        string code = """
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DynamicData(nameof(Rows))]
                [Timeout(1000)]
                public async Task {|#0:UsesDataToken|}(CancellationToken dataToken, int value)
                    => await Task.Delay(5000, dataToken);

                public static IEnumerable<object[]> Rows => new[] { new object[] { CancellationToken.None, 1 } };
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(Diagnostic("UsesDataToken"));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Timeout_TokenSourceParameter_Reports()
    {
        string code = """
            using System.Collections.Generic;
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [DynamicData(nameof(Rows))]
                [Timeout(1000)]
                public async Task {|#0:UsesDataSource|}(CancellationTokenSource source)
                    => await Task.Delay(5000, source.Token);

                public static IEnumerable<object[]> Rows => new[] { new object[] { new CancellationTokenSource() } };
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(Diagnostic("UsesDataSource"));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Timeout_NullTestContextPassedToHelper_Reports()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public void {|#0:PassesNullContext|}() => Helper(null!);

                private static void Helper(TestContext context) => Thread.Sleep(5000);
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(Diagnostic("PassesNullContext"));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Timeout_TokenOnlyMentionedInNameof_Reports()
    {
        string code = """
            using System;
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public void {|#0:LogsTokenName|}()
                {
                    Console.WriteLine(nameof(TestContext.CancellationToken));
                    Thread.Sleep(5000);
                }
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(Diagnostic("LogsTokenName"));
        await test.RunAsync();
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
    [DataRow("[Timeout(1000)]", DisplayName = "NonCooperativeTimeout")]
    [DataRow("[Timeout(1000, CooperativeCancellation = true)]", DisplayName = "CooperativeTimeout")]
    [DataRow("[Timeout(1000, CooperativeCancellation = false)]", DisplayName = "ExplicitlyNonCooperativeTimeout")]
    public async Task Interaction_UnflowedOverload_OnlyFlowRuleReportsAndFixClearsBoth(string timeout)
    {
        string code = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                {{timeout}}
                public async Task Waits() => await {|#0:Task.Delay(5000)|};
            }
            """;

        string fixedCode = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                {{timeout}}
                public async Task Waits() => await Task.Delay(5000, TestContext.CancellationToken);
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code, FixedCode = fixedCode };
        test.ExpectedDiagnostics.Add(FlowDiagnostic(0));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Interaction_GlobalTimeout_ReportsApplicableRulePerMethod()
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
                public async Task HasOptionalToken() => await {|#0:WaitAsync()|};

                [TestMethod]
                public void {|#1:Blocks|}() => Thread.Sleep(5000);

                [TestMethod]
                public async Task ObservesToken() => await Task.Delay(5000, TestContext.CancellationToken);

                private static Task WaitAsync(CancellationToken token = default) => Task.Delay(5000, token);
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.TestState.AnalyzerConfigFiles.Add(("/.globalconfig", """
            is_global = true
            mstest_test_timeout = 1000
            """));
        test.ExpectedDiagnostics.Add(FlowDiagnostic(0));
        test.ExpectedDiagnostics.Add(Diagnostic("Blocks", 1));
        await test.RunAsync();
    }

    [TestMethod]
    [DataRow("CancellationToken.None", DisplayName = "None")]
    [DataRow("default(CancellationToken)", DisplayName = "Default")]
    [DataRow("new CancellationTokenSource(100).Token", DisplayName = "UnrelatedSource")]
    public async Task Interaction_ExplicitUnrelatedToken_OnlyTimeoutRuleReports(string token)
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
                public async Task {|#0:IgnoresTestToken|}() => await Task.Delay(5000, {{token}});
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(Diagnostic("IgnoresTestToken"));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Interaction_ObservedTokenAndUnflowedCalls_OnlyFlowRuleReportsEachCall()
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
                [Timeout(1000)]
                public async Task Waits()
                {
                    await Task.Delay(5000, TestContext.CancellationToken);
                    await {|#0:Task.Delay(5000)|};
                    await {|#1:WaitAsync()|};
                }

                private static Task WaitAsync(CancellationToken token = default) => Task.Delay(5000, token);
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(FlowDiagnostic(0));
        test.ExpectedDiagnostics.Add(FlowDiagnostic(1));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Interaction_NoTimeout_OnlyFlowRuleReports()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task Waits() => await {|#0:Task.Delay(5000)|};
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(FlowDiagnostic(0));
        await test.RunAsync();
    }

    [TestMethod]
    [DataRow("Func<Task> wait = () => {|#0:Task.Delay(5000)|}; await wait();", DisplayName = "Lambda")]
    [DataRow("Task Wait() => {|#0:Task.Delay(5000)|}; await Wait();", DisplayName = "LocalFunction")]
    [DataRow("Func<Task> wait = static () => {|#0:Task.Delay(5000)|}; await wait();", DisplayName = "StaticLambda")]
    [DataRow("static Task Wait() => {|#0:Task.Delay(5000)|}; await Wait();", DisplayName = "StaticLocalFunction")]
    public async Task Interaction_NestedUnflowedCall_OnlyFlowRuleReports(string body)
    {
        string code = $$"""
            using System;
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
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(FlowDiagnostic(0));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Interaction_TimeoutRuleDisabled_FlowRuleStillReports()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public async Task Waits() => await {|#0:Task.Delay(5000)|};
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.TestState.AnalyzerConfigFiles.Add(("/.globalconfig", """
            is_global = true
            dotnet_diagnostic.MSTEST0094.severity = none
            """));
        test.ExpectedDiagnostics.Add(FlowDiagnostic(0));
        await test.RunAsync();
    }

    [TestMethod]
    [DataRow("/.globalconfig", "is_global = true", "dotnet_diagnostic.MSTEST0049.severity = none", "", "", DisplayName = "GlobalAnalyzerConfig")]
    [DataRow("/.editorconfig", "[*.cs]", "dotnet_diagnostic.MSTEST0049.severity = none", "", "", DisplayName = "FileAnalyzerConfig")]
    [DataRow("/.globalconfig", "is_global = true", "", "#pragma warning disable MSTEST0049", "#pragma warning restore MSTEST0049", DisplayName = "Pragma")]
    public async Task Interaction_FlowRuleSuppressed_TimeoutRuleReports(string path, string header, string config, string disable, string restore)
    {
        string code = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public async Task {|#0:Waits|}()
                {
            {{disable}}
                    await Task.Delay(5000);
            {{restore}}
                }
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.TestState.AnalyzerConfigFiles.Add((path, $"""
            {header}
            {config}
            """));
        test.ExpectedDiagnostics.Add(Diagnostic("Waits"));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Interaction_OneSuppressedAndOneUnflowedCall_OnlyFlowRuleReports()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public async Task Waits()
                {
            #pragma warning disable MSTEST0049
                    await Task.Delay(5000);
            #pragma warning restore MSTEST0049
                    await {|#0:Task.Delay(5000)|};
                }
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(FlowDiagnostic(0));
        await test.RunAsync();
    }

    [TestMethod]
    public async Task Interaction_FlowRuleSuppressedByAttribute_TimeoutRuleReports()
    {
        string code = """
            #define CODE_ANALYSIS
            using System.Diagnostics.CodeAnalysis;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                [SuppressMessage("Usage", "MSTEST0049")]
                public async Task {|#0:Waits|}() => await Task.Delay(5000);
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.ExpectedDiagnostics.Add(Diagnostic("Waits"));
        await test.RunAsync();
    }

    [TestMethod]
    [DataRow("dotnet_analyzer_diagnostic.category-Usage.severity = none", DisplayName = "CategoryBulkSeverity")]
    [DataRow("dotnet_analyzer_diagnostic.severity = none", DisplayName = "GlobalBulkSeverity")]
    public async Task Interaction_BulkFlowRuleSeverityNone_ExplicitTimeoutWarningReports(string bulkSeverity)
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

        var test = new VerifyCS.Test { TestCode = code };
        test.TestState.AnalyzerConfigFiles.Add(("/.globalconfig", $"""
            is_global = true
            {bulkSeverity}
            dotnet_diagnostic.MSTEST0094.severity = warning
            """));
        test.ExpectedDiagnostics.Add(Diagnostic("Waits", severity: DiagnosticSeverity.Warning));
        await test.RunAsync();
    }

    [TestMethod]
    [DataRow("dotnet_analyzer_diagnostic.category-Usage.severity = none", "warning", DiagnosticSeverity.Warning, DisplayName = "CategoryBulkWarning")]
    [DataRow("dotnet_analyzer_diagnostic.severity = none", "warning", DiagnosticSeverity.Warning, DisplayName = "GlobalBulkWarning")]
    public async Task Interaction_FlowRuleSeverityOverridesBulkNone_OnlyFlowRuleReports(string bulkSeverity, string flowSeverity, DiagnosticSeverity expectedSeverity)
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public async Task {|#1:Waits|}() => await {|#0:Task.Delay(5000)|};
            }
            """;

        var test = new TestWithBothAnalyzers { TestCode = code };
        test.TestState.AnalyzerConfigFiles.Add(("/.globalconfig", $"""
            is_global = true
            {bulkSeverity}
            dotnet_diagnostic.MSTEST0049.severity = {flowSeverity}
            dotnet_diagnostic.MSTEST0094.severity = warning
            """));
        test.ExpectedDiagnostics.Add(FlowDiagnostic(0, expectedSeverity));
        await test.RunAsync();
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

    [TestMethod]
    [DataRow("token = default; token = other; _ = token.IsCancellationRequested;", DisplayName = "ReassignedFromOtherParameter")]
    [DataRow("token = default; while (Environment.TickCount > 0) { _ = token.IsCancellationRequested; token = other; }", DisplayName = "ReassignedLaterInLoop")]
    [DataRow("token = default; try { _ = token.IsCancellationRequested; } finally { }", DisplayName = "ReadInTry")]
    [DataRow("token = default; Action assign = () => token = other; assign(); _ = token.IsCancellationRequested;", DisplayName = "AssignedInLambda")]
    [DataRow("token = default; Replace(ref token); _ = token.IsCancellationRequested;", DisplayName = "PassedByRef")]
    public async Task Timeout_TokenParameterMayCarryTestTokenAgain_DoesNotReport(string body)
    {
        string code = $$"""
            using System;
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public void ReadsToken(CancellationToken other, CancellationToken token)
                {
                    {{body}}
                    Thread.Sleep(5000);
                }

                private void Replace(ref CancellationToken token) => token = TestContext.CancellationToken;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task Timeout_TokenParameterReadOnlyWhileUnrelated_Reports()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public void {|#0:ReadsToken|}(CancellationToken other, CancellationToken token)
                {
                    token = default;
                    token = token.IsCancellationRequested ? other : other;
                    Thread.Sleep(5000);
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code, Diagnostic("ReadsToken"));
    }

    [TestMethod]
    [DataRow("_ = default(CancellationTokenSource).Token;", DisplayName = "TokenOfDefaultSource")]
    [DataRow("for (int i = 0; i < 2; i++) { SetToken(out CancellationToken token); }", DisplayName = "OutDeclarationInLoop")]
    public async Task Timeout_UnrelatedTokenValue_Reports(string body)
    {
        string code = $$"""
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Timeout(1000)]
                public void {|#0:UsesToken|}()
                {
                    {{body}}
                    Thread.Sleep(5000);
                }

                private static void SetToken(out CancellationToken token) => token = default;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code, Diagnostic("UsesToken"));
    }

    [TestMethod]
    public async Task Timeout_TokenFromStaticHelperOfTestClass_DoesNotReport()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private static CancellationToken s_token;

                [TestMethod]
                [Timeout(1000)]
                public void UsesToken()
                {
                    _ = GetToken();
                    Thread.Sleep(5000);
                }

                private static CancellationToken GetToken() => s_token;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task Timeout_RefAliasOfOutToken_DoesNotReport()
    {
        string code = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                [Timeout(1000)]
                public void UsesToken()
                {
                    CancellationToken token = default;
                    ref CancellationToken alias = ref token;
                    GetToken(out token);
                    Thread.Sleep(5000);
                    _ = alias.IsCancellationRequested;
                }

                private void GetToken(out CancellationToken token) => token = TestContext.CancellationToken;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("dotnet_analyzer_diagnostic.category-Usage.severity = none", DisplayName = "CategoryBulkSeverity")]
    [DataRow("dotnet_analyzer_diagnostic.severity = none", DisplayName = "GlobalBulkSeverity")]
    public async Task Interaction_EditorConfigBulkFlowRuleSeverityNone_ExplicitTimeoutWarningReports(string bulkSeverity)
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

        var test = new VerifyCS.Test { TestCode = code };
        test.TestState.AnalyzerConfigFiles.Add(("/.editorconfig", $"""
            root = true

            [*.cs]
            {bulkSeverity}
            """));
        test.TestState.AnalyzerConfigFiles.Add(("/.globalconfig", """
            is_global = true
            dotnet_diagnostic.MSTEST0094.severity = warning
            """));
        test.ExpectedDiagnostics.Add(Diagnostic("Waits", severity: DiagnosticSeverity.Warning));
        await test.RunAsync();
    }

    private static string CreateNestedLinkedTokenExpression(string root, int depth)
    {
        for (int i = 0; i < depth; i++)
        {
            root = $"CancellationTokenSource.CreateLinkedTokenSource({root}).Token";
        }

        return root;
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

    [TestMethod]
    public void Rule_IsEnabledByDefault()
        => Assert.IsTrue(new TestWithTimeoutShouldObserveCancellationTokenAnalyzer().SupportedDiagnostics.Single().IsEnabledByDefault);

    private static DiagnosticResult Diagnostic(string methodName, int location = 0, DiagnosticSeverity severity = DiagnosticSeverity.Info)
        => new DiagnosticResult("MSTEST0094", severity)
            .WithLocation(location)
            .WithMessage($"Test method '{methodName}' has a timeout but never observes the test cancellation token");

    private static DiagnosticResult FlowDiagnostic(int location, DiagnosticSeverity severity = DiagnosticSeverity.Info)
        => new DiagnosticResult("MSTEST0049", severity)
            .WithLocation(location);

    private sealed class TestWithBothAnalyzers : FlowVerifyCS.Test
    {
        public TestWithBothAnalyzers()
        {
            // Suppressing MSTEST0049 can intentionally cause MSTEST0094 to appear instead.
            TestBehaviors |= TestBehaviors.SkipSuppressionCheck;
        }

        protected override IEnumerable<DiagnosticAnalyzer> GetDiagnosticAnalyzers()
        {
            foreach (DiagnosticAnalyzer analyzer in base.GetDiagnosticAnalyzers())
            {
                yield return analyzer;
            }

            yield return new TestWithTimeoutShouldObserveCancellationTokenAnalyzer();
        }
    }
}
