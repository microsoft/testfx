// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class ParallelAsyncCodeFixMutationTests
{
    private const string ResourceLockSource = """
        using Microsoft.VisualStudio.TestTools.UnitTesting;
        [TestClass]
        public class Tests
        {
            [TestMethod]
            public void Check() { System.Environment.SetEnvironmentVariable("KEY", "VALUE"); }
        }
        """;

    [TestMethod]
    public async Task AddResourceLock_NullResourceMember_OffersNoAction()
    {
        ImmutableDictionary<string, string?> properties = CodeFixResidualCoverageTests.Properties(("ResourceMember", null));
        await VerifyNoActionAsync(ResourceLockSource, new AddResourceLockFixer(), FirstInvocation, properties);
    }

    [TestMethod]
    public async Task AddResourceLock_ClassScopeWithoutEnclosingType_OffersNoAction()
    {
        const string source = """
            System.Environment.SetEnvironmentVariable("KEY", "VALUE");
            """;
        ImmutableDictionary<string, string?> properties = CodeFixResidualCoverageTests.Properties(("ResourceMember", "EnvironmentVariables"), ("FixScope", "class"));
        await VerifyNoActionAsync(source, new AddResourceLockFixer(), FirstInvocation, properties, new CSharpCompilationOptions(OutputKind.ConsoleApplication));
    }

    [TestMethod]
    [DataRow("EnvironmentVariables")]
    [DataRow("CurrentDirectory")]
    public async Task AddResourceLock_EquivalenceKey_IdentifiesFixerAndResourceMember(string resourceMember)
    {
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, ResourceLockSource);
        SyntaxNode root = (await document.GetSyntaxRootAsync())!;
        var fixer = new AddResourceLockFixer();
        Diagnostic diagnostic = CodeFixResidualCoverageTests.DiagnosticAt(fixer, FirstInvocation(root), CodeFixResidualCoverageTests.Properties(("ResourceMember", resourceMember)));
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostic, fixer));
        Assert.AreEqual($"AddResourceLockFixer_{resourceMember}", action.EquivalenceKey);
    }

    [TestMethod]
    public async Task AsyncVoid_NonAsyncVoidMethod_OffersNoAction()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public void Check() { Assert.IsTrue(true, "context"); }
            }
            """;
        await VerifyNoActionAsync(source, new AvoidUsingAssertsInAsyncVoidContextFixer(), AssertInvocation);
    }

    [TestMethod]
    public async Task AsyncVoid_NonAsyncLocalFunctionInsideAsyncVoidMethod_StopsAtLocalFunction()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public async void Check()
                {
                    void Local() { Assert.IsTrue(true, "context"); }
                    Local();
                }
            }
            """;
        await VerifyNoActionAsync(source, new AvoidUsingAssertsInAsyncVoidContextFixer(), AssertInvocation);
    }

    [TestMethod]
    public async Task AsyncVoid_AssertInsideAsyncLambdaOfAsyncVoidMethod_StopsAtLambda()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public async void Check()
                {
                    Func<Task> callback = async () => { await Task.Yield(); Assert.IsTrue(true, "context"); };
                    await callback();
                }
            }
            """;
        await VerifyNoActionAsync(source, new AvoidUsingAssertsInAsyncVoidContextFixer(), AssertInvocation);
    }

    [TestMethod]
    public async Task AsyncVoid_DiagnosticSpanTiedToAsyncLambdaArgument_ResolvesInnermostLambda()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public async void Check()
                {
                    Run(async () => { await Task.Yield(); Assert.IsTrue(true, "context"); });
                    await Task.Yield();
                }
                private static void Run(Func<Task> callback) { }
            }
            """;
        await VerifyNoActionAsync(source, new AvoidUsingAssertsInAsyncVoidContextFixer(),
            root => root.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>().Single());
    }

    [TestMethod]
    public async Task AsyncVoid_AliasOfTasksNamespace_InsertsImportAfterTheAlias()
    {
        const string source = """
            using System;
            using Tasks = System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public async void Check() { Assert.IsTrue(true, "context"); }
            }
            """;
        const string expected = """
            using System;
            using Tasks = System.Threading.Tasks;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public async Task Check() { Assert.IsTrue(true, "context"); }
            }
            """;
        await VerifyFixAsync(source, expected, new AvoidUsingAssertsInAsyncVoidContextFixer(), AssertInvocation);
    }

    [TestMethod]
    public async Task AsyncVoid_FileLineEnding_IsReusedForInsertedImport()
    {
        string lineEnding = Environment.NewLine == "\n" ? "\r\n" : "\n";
        string source = string.Join(
            lineEnding,
            "using Microsoft.VisualStudio.TestTools.UnitTesting;",
            "public class Tests",
            "{",
            "    public async void Check() { Assert.IsTrue(true, \"context\"); }",
            "}");
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        SyntaxNode root = (await document.GetSyntaxRootAsync())!;
        var fixer = new AvoidUsingAssertsInAsyncVoidContextFixer();
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(document, CodeFixResidualCoverageTests.DiagnosticAt(fixer, AssertInvocation(root)), fixer));
        ImmutableArray<CodeActionOperation> operations = await action.GetOperationsAsync(CancellationToken.None);
        ApplyChangesOperation change = Assert.ContainsSingle(operations.OfType<ApplyChangesOperation>());
        var changedRoot = (CompilationUnitSyntax)(await change.ChangedSolution.GetDocument(document.Id)!.GetSyntaxRootAsync())!;
        UsingDirectiveSyntax taskImport = changedRoot.Usings.Single(node => node.Name?.ToString() == "System.Threading.Tasks");
        Assert.AreEqual(lineEnding, taskImport.GetTrailingTrivia().Single(trivia => trivia.IsKind(SyntaxKind.EndOfLineTrivia)).ToFullString());
    }

    [TestMethod]
    public async Task AsyncAssertion_LockWithoutReturnBeforeAssertion_StillConvertsTaskMethod()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                private readonly object gate = new object();
                public Task Check()
                {
                    lock (gate) { Keep(); }
                    Assert.ThrowsExactly<Exception>(() => Task.CompletedTask.GetAwaiter().GetResult());
                    return Task.CompletedTask;
                }
                private void Keep() { }
            }
            """;
        const string expected = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                private readonly object gate = new object();
                public async Task Check()
                {
                    lock (gate) { Keep(); }
                    await Assert.ThrowsExactlyAsync<Exception>(() => Task.CompletedTask);
                    await Task.CompletedTask;
                }
                private void Keep() { }
            }
            """;
        await VerifyFixAsync(source, expected, new PreferAsyncAssertionFixer(), AssertInvocation);
    }

    [TestMethod]
    public async Task AsyncAssertion_NestedEarlyReturnWithValue_IsAwaitedBeforeReturning()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public Task Check(bool early)
                {
                    if (early) { return Task.CompletedTask; }
                    Assert.ThrowsExactly<Exception>(() => Task.CompletedTask.GetAwaiter().GetResult());
                    return Task.CompletedTask;
                }
            }
            """;
        const string expected = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public async Task Check(bool early)
                {
                    if (early) { await Task.CompletedTask; return; }
                    await Assert.ThrowsExactlyAsync<Exception>(() => Task.CompletedTask);
                    await Task.CompletedTask;
                }
            }
            """;
        await VerifyFixAsync(source, expected, new PreferAsyncAssertionFixer(), AssertInvocation);
    }

    [TestMethod]
    public async Task AsyncAssertion_NonTaskReturningMethod_KeepsValueReturns()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public int Check()
                {
                    Assert.ThrowsExactly<Exception>(() => Task.CompletedTask.GetAwaiter().GetResult());
                    return 17;
                }
            }
            """;
        const string expected = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public async int Check()
                {
                    await Assert.ThrowsExactlyAsync<Exception>(() => Task.CompletedTask);
                    return 17;
                }
            }
            """;
        await VerifyFixAsync(source, expected, new PreferAsyncAssertionFixer(), AssertInvocation, fixedCompilerErrors: ["CS1983"]);
    }

    [TestMethod]
    public async Task AsyncAssertion_ExpressionBodiedVoidMethod_KeepsSemicolonTrailingComment()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public void Check() => Assert.ThrowsExactly<Exception>(() => Task.CompletedTask.GetAwaiter().GetResult()); // keep
            }
            """;
        const string expected = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public async Task Check()
                {
                    await Assert.ThrowsExactlyAsync<Exception>(() => Task.CompletedTask);
                } // keep
            }
            """;
        await VerifyFixAsync(source, expected, new PreferAsyncAssertionFixer(), AssertInvocation);
    }

    private static SyntaxNode FirstInvocation(SyntaxNode root)
        => root.DescendantNodes().OfType<InvocationExpressionSyntax>().First();

    private static SyntaxNode AssertInvocation(SyntaxNode root)
        => root.DescendantNodes().OfType<InvocationExpressionSyntax>().Single(node => node.Expression.ToString().StartsWith("Assert.", StringComparison.Ordinal));

    private static async Task VerifyFixAsync(
        string source,
        string expected,
        CodeFixProvider fixer,
        Func<SyntaxNode, SyntaxNode> selectNode,
        string[]? fixedCompilerErrors = null)
    {
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        AnalyzerContinuationTestHelpers.AssertCompilerErrors((await document.Project.GetCompilationAsync())!);
        SyntaxNode root = (await document.GetSyntaxRootAsync())!;
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(document, CodeFixResidualCoverageTests.DiagnosticAt(fixer, selectNode(root)), fixer));
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, action);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, expected, fixedCompilerErrors ?? []);
    }

    private static async Task VerifyNoActionAsync(
        string source,
        CodeFixProvider fixer,
        Func<SyntaxNode, SyntaxNode> selectNode,
        ImmutableDictionary<string, string?>? properties = null,
        CSharpCompilationOptions? options = null)
    {
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source, options: options);
        AnalyzerContinuationTestHelpers.AssertCompilerErrors((await document.Project.GetCompilationAsync())!);
        SyntaxNode root = (await document.GetSyntaxRootAsync())!;
        Assert.IsEmpty(await AnalyzerContinuationTestHelpers.GetActionsAsync(document, CodeFixResidualCoverageTests.DiagnosticAt(fixer, selectNode(root), properties), fixer));
    }
}
