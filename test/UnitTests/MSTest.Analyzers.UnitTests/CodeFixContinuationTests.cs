// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.Diagnostics;

using MSTest.Analyzers.CodeFixes;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class CodeFixContinuationTests
{
    [TestMethod]
    [DataRow("((!flag))", "IsFalse", "flag")]
    [DataRow("((!(!flag)))", "IsTrue", "flag")]
    [DataRow("((!(flag && other)))", "IsFalse", "flag && other")]
    public async Task NegatedBoolean_NestedParentheses_PreserveParityAndMessage(string condition, string expectedMethod, string expectedCondition)
    {
        string source = BooleanSource($"Assert.IsTrue(message: \"context\", condition: {condition})");
        string expected = BooleanSource($"Assert.{expectedMethod}(message: \"context\", condition: {expectedCondition})");
        await VerifyFixAsync(source, expected, new DoNotNegateBooleanAssertionAnalyzer(), new DoNotNegateBooleanAssertionFixer(),
            "MSTEST0023", DiagnosticSeverity.Info,
            $"Assert.IsTrue(message: \"context\", condition: {condition})",
            "Do not negate boolean assertions, instead use the opposite assertion");
    }

    [TestMethod]
    public async Task DuplicateDataRow_SharedAttributeList_PreservesDistinctRows()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            [TestClass]
            public class Tests
            {
                [TestMethod, DataRow(17), DataRow(29), DataRow(17)]
                public void Check(int number) { }
            }
            """;
        const string expected = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            [TestClass]
            public class Tests
            {
                [TestMethod, DataRow(17), DataRow(29)]
                public void Check(int number) { }
            }
            """;
        await VerifyFixAsync(source, expected, new DuplicateDataRowAnalyzer(), new DuplicateDataRowFixer(),
            "MSTEST0042", DiagnosticSeverity.Warning, "DataRow(17)",
            "Do not duplicate 'DataRow' attributes. This is usually a copy/paste error. The attribute indices are '1' and '3'.");
    }

    [TestMethod]
    [DataRow("((Action)(() => GetTask().GetAwaiter().GetResult()))")]
    [DataRow("((() => GetTask().GetAwaiter().GetResult()))")]
    [DataRow("delegate { GetTask().GetAwaiter().GetResult(); }")]
    [DataRow("new Action(() => GetTask().GetAwaiter().GetResult())")]
    [DataRow("(Action)new(() => GetTask().GetAwaiter().GetResult())")]
    [DataRow("() => (GetTask().GetAwaiter()).GetResult()", DisplayName = "ParenthesizedAwaiter")]
    [DataRow("() => ((GetTask())).GetAwaiter().GetResult()", DisplayName = "ParenthesizedTaskReceiver")]
    public async Task AsyncAssertion_ActionSyntaxVariants_PreservePayload(string action)
    {
        string source = $$"""
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                [TestMethod]
                public void Check()
                {
                    Assert.ThrowsExactly<Exception>({{action}}, "context");
                }
                private Task GetTask() => Task.CompletedTask;
            }
            """;
        const string expected = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                [TestMethod]
                public async Task Check()
                {
                    await Assert.ThrowsExactlyAsync<Exception>(() => GetTask(), "context");
                }
                private Task GetTask() => Task.CompletedTask;
            }
            """;
        await VerifyFixAsync(source, expected, new PreferAsyncAssertionAnalyzer(), new PreferAsyncAssertionFixer(),
            "MSTEST0064", DiagnosticSeverity.Info, $"Assert.ThrowsExactly<Exception>({action}, \"context\")",
            "Use 'Assert.ThrowsExactlyAsync' instead of blocking an async call in 'Assert.ThrowsExactly'");
    }

    [TestMethod]
    public async Task AsyncAssertion_NongenericCompatibleApi_AppendsAsyncSuffix()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            namespace Microsoft.VisualStudio.TestTools.UnitTesting
            {
                public class TestMethodAttribute : Attribute { }
                public static class Assert
                {
                    public static void Throws(Action action) { }
                    public static Task ThrowsAsync(Func<Task> action) => Task.CompletedTask;
                }
            }
            public class Tests
            {
                [TestMethod]
                public void Check()
                {
                    Assert.Throws(() => Task.CompletedTask.GetAwaiter().GetResult());
                }
            }
            """;
        const string expected = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            namespace Microsoft.VisualStudio.TestTools.UnitTesting
            {
                public class TestMethodAttribute : Attribute { }
                public static class Assert
                {
                    public static void Throws(Action action) { }
                    public static Task ThrowsAsync(Func<Task> action) => Task.CompletedTask;
                }
            }
            public class Tests
            {
                [TestMethod]
                public async Task Check()
                {
                    await Assert.ThrowsAsync(() => Task.CompletedTask);
                }
            }
            """;
        await VerifyFixAsync(source, expected, new PreferAsyncAssertionAnalyzer(), new PreferAsyncAssertionFixer(),
            "MSTEST0064", DiagnosticSeverity.Info, "Assert.Throws(() => Task.CompletedTask.GetAwaiter().GetResult())",
            "Use 'Assert.ThrowsAsync' instead of blocking an async call in 'Assert.Throws'", includeMSTest: false);
    }

    [TestMethod]
    [DataRow("value => Task.FromResult(value).GetAwaiter().GetResult()", DisplayName = "ExpressionLambda")]
    [DataRow("value => { return ((Task.FromResult(value).GetAwaiter()).GetResult()); }", DisplayName = "BlockReturnLambda")]
    public async Task AsyncAssertion_ValueReturningSimpleLambda_ProducesCompilableAwait(string action)
    {
        string source = $$"""
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            namespace Microsoft.VisualStudio.TestTools.UnitTesting
            {
                public class TestMethodAttribute : Attribute { }
                public static class Assert
                {
                    public static void Throws(Func<int, int> action) { }
                    public static Task ThrowsAsync(Func<int, Task<int>> action) => Task.CompletedTask;
                }
            }
            public class Tests
            {
                [TestMethod]
                public void Check()
                {
                    Assert.Throws({{action}});
                }
            }
            """;
        const string expected = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            namespace Microsoft.VisualStudio.TestTools.UnitTesting
            {
                public class TestMethodAttribute : Attribute { }
                public static class Assert
                {
                    public static void Throws(Func<int, int> action) { }
                    public static Task ThrowsAsync(Func<int, Task<int>> action) => Task.CompletedTask;
                }
            }
            public class Tests
            {
                [TestMethod]
                public async Task Check()
                {
                    await Assert.ThrowsAsync(value => Task.FromResult(value));
                }
            }
            """;
        await VerifyFixAsync(source, expected, new PreferAsyncAssertionAnalyzer(), new PreferAsyncAssertionFixer(),
            "MSTEST0064", DiagnosticSeverity.Info, $"Assert.Throws({action})",
            "Use 'Assert.ThrowsAsync' instead of blocking an async call in 'Assert.Throws'", includeMSTest: false);
    }

    [TestMethod]
    [DataRow("Task", "Task.CompletedTask")]
    [DataRow("ValueTask", "default(ValueTask)")]
    public async Task AsyncAssertion_EarlyReturns_PreserveControlFlowAndNestedScopes(string returnType, string returnExpression)
    {
        string source = $$"""
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                [TestMethod]
                public {{returnType}} Check(bool early)
                {
                    Func<bool, Task> simple = value => Task.CompletedTask;
                    Func<Task> nested = () => { return Task.CompletedTask; };
                    Func<Task> anonymous = delegate { return Task.CompletedTask; };
                    Task Local() { return Task.CompletedTask; }
                    if (early)
                        return {{returnExpression}};
                    Assert.ThrowsExactly<Exception>(() => Task.CompletedTask.GetAwaiter().GetResult());
                    return {{returnExpression}};
                }
            }
            """;
        string expected = $$"""
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                [TestMethod]
                public async {{returnType}} Check(bool early)
                {
                    Func<bool, Task> simple = value => Task.CompletedTask;
                    Func<Task> nested = () => { return Task.CompletedTask; };
                    Func<Task> anonymous = delegate { return Task.CompletedTask; };
                    Task Local() { return Task.CompletedTask; }
                    if (early)
                    {
                        await {{returnExpression}};
                        return;
                    }
                    await Assert.ThrowsExactlyAsync<Exception>(() => Task.CompletedTask);
                    await {{returnExpression}};
                }
            }
            """;
        await VerifyFixAsync(source, expected, new PreferAsyncAssertionAnalyzer(), new PreferAsyncAssertionFixer(),
            "MSTEST0064", DiagnosticSeverity.Info, "Assert.ThrowsExactly<Exception>(() => Task.CompletedTask.GetAwaiter().GetResult())",
            "Use 'Assert.ThrowsExactlyAsync' instead of blocking an async call in 'Assert.ThrowsExactly'");
    }

    [TestMethod]
    [DataRow("", "[CallerFilePath] string callerFilePath = \"\", [CallerLineNumber] int callerLineNumber = -1", "callerFilePath, callerLineNumber")]
    [DataRow("[CallerLineNumber] int callerLineNumber = -1", "[CallerFilePath] string callerFilePath = \"\", [CallerLineNumber] int callerLineNumber = -1", "callerFilePath")]
    public async Task CallerInfo_PartialParametersWithoutInitializer_AddsOnlyMissingContract(string parameters, string expectedParameters, string baseArguments)
    {
        string source = CallerInfoSource(parameters, string.Empty);
        string expected = CallerInfoSource(expectedParameters, $" : base({baseArguments})");
        await VerifyFixAsync(source, expected, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer(), new TestMethodAttributeShouldPropagateSourceInformationFixer(),
            "MSTEST0057", DiagnosticSeverity.Warning, "CustomTestMethodAttribute",
            "TestMethodAttribute derived class 'CustomTestMethodAttribute' should add CallerFilePath and CallerLineNumber parameters to its constructor");
    }

    [TestMethod]
    public async Task CallerInfo_InitializerWithoutCanonicalIdentifier_PassesMissingArgumentPositionally()
    {
        // The existing named argument keeps its non-canonical expression, and the new file path parameter
        // is passed at its own position before it.
        string source = CallerInfoSource("[CallerLineNumber] int line = -1", " : base(callerLineNumber: line)");
        string expected = CallerInfoSource("[CallerFilePath] string callerFilePath = \"\", [CallerLineNumber] int line = -1", " : base(callerFilePath, callerLineNumber: line)");
        await VerifyFixAsync(source, expected, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer(), new TestMethodAttributeShouldPropagateSourceInformationFixer(),
            "MSTEST0057", DiagnosticSeverity.Warning, "CustomTestMethodAttribute",
            "TestMethodAttribute derived class 'CustomTestMethodAttribute' should add CallerFilePath and CallerLineNumber parameters to its constructor");
    }

    [TestMethod]
    [DataRow(
        "[CallerFilePath] string file = \"\"", "file", "\"x\"",
        "[CallerFilePath] string file = \"\", [CallerLineNumber] int callerLineNumber = -1", "file, callerLineNumber",
        DisplayName = "InsertLineAfterFile")]
    [DataRow(
        "[CallerLineNumber] int line = -1", "callerLineNumber: line", "12",
        "[CallerFilePath] string callerFilePath = \"\", [CallerLineNumber] int line = -1", "callerFilePath, callerLineNumber: line",
        DisplayName = "InsertFileBeforeLine")]
    public async Task CallerInfo_FixAllPreservesTrailingPositionalArgument(
        string parameter, string baseArgument, string argument, string fixedParameters, string fixedBaseArguments)
    {
        string source = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute(int id, {{parameter}}, int tag = 0) : base({{baseArgument}}) { }
                public MyTestMethodAttribute() : this(7, {{argument}}, 42) { }
            }
            """;

        string expected = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute(int id, {{fixedParameters}}, int tag = 0) : base({{fixedBaseArguments}}) { }
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : this(7, callerFilePath, callerLineNumber, 42) { }
            }
            """;

        // Only Fix All sees the original argument bindings and both signatures in one operation.
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(document, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer());
        Assert.HasCount(2, diagnostics);
        var fixer = new TestMethodAttributeShouldPropagateSourceInformationFixer();
        var context = new FixAllContext(document, fixer, FixAllScope.Document, nameof(TestMethodAttributeShouldPropagateSourceInformationFixer),
            fixer.FixableDiagnosticIds, new SnapshotDiagnosticProvider(diagnostics), CancellationToken.None);
        CodeAction action = (await fixer.GetFixAllProvider().GetFixAsync(context))!;
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(await AnalyzerContinuationTestHelpers.ApplyAsync(document, action), expected);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "SingleFixAvoidsDuplicateChainSignatures")]
    [DataRow(true, DisplayName = "FixAllSkipsCollidingChainAndFixesIndependentConstructor")]
    public async Task CallerInfo_CollidingChainUpdates_PreservesDistinctSignatures(bool fixAll)
    {
        const string source = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute : TestMethodAttribute
            {
                public CustomAttribute([CallerFilePath] string file = "") : this(-1) { }
                public CustomAttribute([CallerLineNumber] int line = -1) : base(callerLineNumber: line) { }
                public CustomAttribute(bool flag) { }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(document, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer());
        Assert.HasCount(3, diagnostics);
        var fixer = new TestMethodAttributeShouldPropagateSourceInformationFixer();
        CodeAction action;
        if (fixAll)
        {
            var context = new FixAllContext(document, fixer, FixAllScope.Document, nameof(TestMethodAttributeShouldPropagateSourceInformationFixer),
                fixer.FixableDiagnosticIds, new SnapshotDiagnosticProvider(diagnostics), CancellationToken.None);
            action = (await fixer.GetFixAllProvider().GetFixAsync(context))!;
        }
        else
        {
            action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostics[0], fixer));
        }

        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, action);
        AnalyzerContinuationTestHelpers.AssertCompilerErrors((await changed.Project.GetCompilationAsync())!);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, fixAll ? """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute : TestMethodAttribute
            {
                public CustomAttribute([CallerFilePath] string file = "") : this(-1) { }
                public CustomAttribute([CallerLineNumber] int line = -1) : base(callerLineNumber: line) { }
                public CustomAttribute(bool flag, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }
            """ : """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute : TestMethodAttribute
            {
                public CustomAttribute([CallerFilePath] string file = "", [CallerLineNumber] int callerLineNumber = -1) : this(callerLineNumber) { }
                public CustomAttribute([CallerLineNumber] int line = -1) : base(callerLineNumber: line) { }
                public CustomAttribute(bool flag) { }
            }
            """);
    }

    [TestMethod]
    [DataRow(FixAllScope.Document, "42")]
    [DataRow(FixAllScope.Project, "42, callerFilePath, callerLineNumber")]
    [DataRow(FixAllScope.Solution, "42, callerFilePath, callerLineNumber")]
    public async Task CallerInfo_FixAllForwardsOnlyWhenBaseDocumentIsInScope(FixAllScope scope, string expectedArguments)
    {
        const string derivedSource = """
            using System.Runtime.CompilerServices;

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute() : base(42) { }
            }
            """;
        const string baseSource = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute(int id) : base() { }
            }
            """;

        using var workspace = new AdhocWorkspace();
        Document derived = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, derivedSource);
        Document baseDocument = derived.Project.AddDocument("Base.cs", baseSource);
        derived = baseDocument.Project.GetDocument(derived.Id)!;
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(derived, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer());
        Assert.HasCount(2, diagnostics);
        var fixer = new TestMethodAttributeShouldPropagateSourceInformationFixer();
        var context = new FixAllContext(derived, fixer, scope, nameof(TestMethodAttributeShouldPropagateSourceInformationFixer),
            fixer.FixableDiagnosticIds, new SnapshotDiagnosticProvider(diagnostics), CancellationToken.None);
        CodeAction action = (await fixer.GetFixAllProvider().GetFixAsync(context))!;
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(derived, action);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, $$"""
            using System.Runtime.CompilerServices;

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base({{expectedArguments}}) { }
            }
            """);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed.Project.GetDocument(baseDocument.Id)!, scope == FixAllScope.Document ? baseSource : """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute(int id, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }
            """);
    }

    [TestMethod]
    public async Task Timeout_IncompleteAttribute_ReportsDiagnosticWithoutUnsafeFix()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                [Timeout]
                public void Check() { }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            document, new UseCooperativeCancellationForTimeoutAnalyzer(), expectedCompilerErrors: ["CS7036"]);
        Assert.HasCount(1, diagnostics);
        AnalyzerContinuationTestHelpers.AssertDiagnostic(diagnostics[0], "MSTEST0045", DiagnosticSeverity.Info, source, "Timeout",
            "Use 'CooperativeCancellation = true' with '[Timeout]' to enable cooperative cancellation behavior");
        Assert.IsEmpty(await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostics[0], new UseCooperativeCancellationForTimeoutFixer()));
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(document, source, "CS7036");
    }

    [TestMethod]
    [DataRow("Timeout(37)")]
    [DataRow("Timeout(37, CooperativeCancellation = false)")]
    public async Task Timeout_ValidAttribute_EnablesCooperativeCancellationAndPreservesDuration(string attribute)
    {
        string source = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                [{{attribute}}]
                public void Check() { }
            }
            """;
        const string expected = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                [Timeout(37, CooperativeCancellation = true)]
                public void Check() { }
            }
            """;
        await VerifyFixAsync(source, expected, new UseCooperativeCancellationForTimeoutAnalyzer(), new UseCooperativeCancellationForTimeoutFixer(),
            "MSTEST0045", DiagnosticSeverity.Info, attribute,
            "Use 'CooperativeCancellation = true' with '[Timeout]' to enable cooperative cancellation behavior");
        using var workspace = new AdhocWorkspace();
        Document valid = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, expected);
        Assert.IsEmpty(await AnalyzerContinuationTestHelpers.AnalyzeAsync(valid, new UseCooperativeCancellationForTimeoutAnalyzer()));
    }

    [TestMethod]
    [DataRow("ConditionMode.Exclude, OperatingSystems.Linux", "OperatingSystem.IsWindows()")]
    [DataRow("ConditionMode.Include, OperatingSystems.OSX", "!OperatingSystem.IsLinux()")]
    [DataRow("OperatingSystems.Linux", "!OperatingSystem.IsFreeBSD()")]
    public async Task OSCondition_ExistingModes_DoNotSuggestReplacingTheGuard(string existingArguments, string check)
    {
        string source = OSSource($"OSCondition({existingArguments})", $"if ({check}) {{ return; }}");
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        Assert.IsEmpty(await AnalyzerContinuationTestHelpers.AnalyzeAsync(document, new UseOSConditionAttributeInsteadOfRuntimeCheckAnalyzer()));
    }

    [TestMethod]
    [DataRow("OSCondition")]
    [DataRow("OSCondition()")]
    public async Task OSCondition_IncompleteExistingAttribute_DoesNotSuggestReplacingTheGuard(string existingAttribute)
    {
        string source = OSSource(existingAttribute, "if (!OperatingSystem.IsLinux()) { return; }");
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        Assert.IsEmpty(await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            document, new UseOSConditionAttributeInsteadOfRuntimeCheckAnalyzer(), expectedCompilerErrors: ["CS1729"]));
    }

    [TestMethod]
    [DataRow("Contains", "17", false, "int", "System.Collections.Generic.KeyValuePair<string, object>")]
    [DataRow("Remove", "17", false, "int", "string")]
    [DataRow("Contains", "\"Key\"", true, "string", "System.Collections.Generic.KeyValuePair<string, object>")]
    public async Task ContainsKey_CompilerDiagnostic_RejectsNonStringAndUnrelatedCalls(string method, string argument, bool expectedFix, string argumentType, string expectedType)
    {
        string source = $$"""
            using System.Collections.Generic;
            public class Tests
            {
                public void Check(IDictionary<string, object> properties)
                {
                    properties.{{method}}({{argument}});
                }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        Compilation compilation = (await document.Project.GetCompilationAsync())!;
        AnalyzerContinuationTestHelpers.AssertCompilerErrors(compilation, "CS1503");
        Diagnostic diagnostic = compilation.GetDiagnostics().Single(diagnostic => diagnostic.Id == "CS1503");
        AnalyzerContinuationTestHelpers.AssertDiagnostic(diagnostic, "CS1503", DiagnosticSeverity.Error, source, argument,
            $"Argument 1: cannot convert from '{argumentType}' to '{expectedType}'");
        List<CodeAction> actions = await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostic, new TestContextPropertiesContainsKeyFixer());
        Assert.HasCount(expectedFix ? 1 : 0, actions);
        if (expectedFix)
        {
            Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, actions[0]);
            await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, source.Replace("properties.Contains(", "properties.ContainsKey("));
        }
    }

    [TestMethod]
    [DataRow("Assert.IsTrue(0 < values.Count, \"context\")", "Assert.IsNotEmpty(values, \"context\")", "CodeFixModeSimple", "IsNotEmpty", "IsTrue", DisplayName = "ReversedListCount")]
    [DataRow("Assert.IsTrue(0 < values.ToArray().Length, \"context\")", "Assert.IsNotEmpty(values.ToArray(), \"context\")", "CodeFixModeSimple", "IsNotEmpty", "IsTrue", DisplayName = "ReversedArrayLength")]
    [DataRow("Assert.IsTrue(item == null, \"context\")", "Assert.IsNull(item, \"context\")", "CodeFixModeSimple", "IsNull", "IsTrue")]
    [DataRow("Assert.IsTrue(values.Contains(\"needle\"), \"context\")", "Assert.Contains(\"needle\", values, \"context\")", "CodeFixModeAddArgument", "Contains", "IsTrue")]
    [DataRow("Assert.IsTrue(values.Contains(\"needle\", StringComparer.OrdinalIgnoreCase), \"context\")", "Assert.Contains(\"needle\", values, StringComparer.OrdinalIgnoreCase, \"context\")", "CodeFixModeAddTwoArguments", "Contains", "IsTrue")]
    [DataRow("Assert.AreEqual(false, flag, \"context\")", "Assert.IsFalse(flag, \"context\")", "CodeFixModeRemoveArgument", "IsFalse", "AreEqual")]
    [DataRow("Assert.AreEqual(0, values.Count, \"context\")", "Assert.IsEmpty(values, \"context\")", "CodeFixModeRemoveArgumentAndReplaceArgument", "IsEmpty", "AreEqual")]
    [DataRow("Assert.AreEqual(1, values.Count(value => value == \"needle\"), \"context\")", "Assert.ContainsSingle(value => value == \"needle\", values, \"context\")", "CodeFixModeRemoveArgumentReplaceArgumentAndAddArgument", "ContainsSingle", "AreEqual")]
    public async Task ProperAssert_AllRewriteModes_PreserveOperandOrderAndMessage(string invocation, string expectedInvocation, string expectedMode, string properMethod, string originalMethod)
    {
        string source = ProperAssertSource(invocation);
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(document, new UseProperAssertMethodsAnalyzer());
        Assert.HasCount(1, diagnostics);
        AnalyzerContinuationTestHelpers.AssertDiagnostic(diagnostics[0], "MSTEST0037", DiagnosticSeverity.Info, source, invocation,
            $"Use 'Assert.{properMethod}' instead of 'Assert.{originalMethod}'");
        Assert.AreEqual(expectedMode, diagnostics[0].Properties["CodeFixModeKey"]);
        List<CodeAction> actions = await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostics[0], new UseProperAssertMethodsFixer());
        Assert.HasCount(1, actions);
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, actions[0]);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, ProperAssertSource(expectedInvocation));
    }

    [TestMethod]
    [DataRow(FixAllScope.Document)]
    [DataRow(FixAllScope.Project)]
    [DataRow(FixAllScope.Solution)]
    public async Task CancellationToken_FixAll_SkipsStaleLocationAndAddsOnlyOneContextProperty(FixAllScope scope)
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check()
                {
                    Task.Delay(17);
                    Task.Delay(29);
                }
            }
            """;
        const string expected = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check()
                {
                    Task.Delay(17, TestContext.CancellationToken);
                    Task.Delay(29, TestContext.CancellationToken);
                }
                public TestContext TestContext { get; set; }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(document, new FlowTestContextCancellationTokenAnalyzer());
        Assert.HasCount(2, diagnostics);
        Assert.AreSequenceEqual(
            new[] { "Task.Delay(17)", "Task.Delay(29)" },
            diagnostics.Select(diagnostic => source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length)).ToArray());
        Assert.IsTrue(diagnostics.All(diagnostic => diagnostic.Id == "MSTEST0049"
            && diagnostic.Properties["TestContextState"] == "CouldBeInScopeAsProperty"));
        SyntaxNode root = (await document.GetSyntaxRootAsync())!;
        var stale = Diagnostic.Create(
            diagnostics[0].Descriptor, root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().Single().GetLocation(),
            properties: diagnostics[0].Properties);
        var fixer = new FlowTestContextCancellationTokenFixer();
        var context = new FixAllContext(document, fixer, scope, nameof(FlowTestContextCancellationTokenFixer), fixer.FixableDiagnosticIds,
            new SnapshotDiagnosticProvider([stale, .. diagnostics]), CancellationToken.None);
        CodeAction action = (await fixer.GetFixAllProvider().GetFixAsync(context))!;
        Assert.AreEqual("Pass 'TestContext.CancellationToken' argument to method call", action.Title);
        Assert.AreEqual(nameof(FlowTestContextCancellationTokenFixer), action.EquivalenceKey);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(await AnalyzerContinuationTestHelpers.ApplyAsync(document, action), expected);
    }

    [TestMethod]
    public async Task ConditionalAccess_FixAll_SkipsStaleDiagnosticAndSharesTheNullGuard()
    {
        const string source = """
            #nullable enable
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public void Check(string? text)
                {
                    Assert.AreEqual(3, text?.Length);
                    Assert.AreEqual('a', text?[0]);
                }
            }
            """;
        const string expected = """
            #nullable enable
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                public void Check(string? text)
                {
                    Assert.IsNotNull(text);
                    Assert.AreEqual(3, text.Length);
                    Assert.AreEqual('a', text[0]);
                }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            document, new AssertionArgsShouldAvoidConditionalAccessAnalyzer(), enableDisabledRules: true);
        Assert.HasCount(2, diagnostics);
        Assert.IsTrue(diagnostics.All(diagnostic => diagnostic.Id == "MSTEST0026" && diagnostic.AdditionalLocations.Count == 1));
        SyntaxNode root = (await document.GetSyntaxRootAsync())!;
        Location staleLocation = root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().Single().GetLocation();
        var stale = Diagnostic.Create(diagnostics[0].Descriptor, staleLocation, additionalLocations: [staleLocation]);
        var fixer = new AssertionArgsShouldAvoidConditionalAccessFixer();
        List<CodeAction> singleActions = await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostics[0], fixer);
        Assert.HasCount(1, singleActions);
        Assert.AreEqual("Move conditional access in assertion to separate 'Assert.IsNotNull' check", singleActions[0].Title);
        Assert.AreEqual(nameof(AssertionArgsShouldAvoidConditionalAccessFixer), singleActions[0].EquivalenceKey);
        var context = new FixAllContext(document, fixer, FixAllScope.Document, nameof(AssertionArgsShouldAvoidConditionalAccessFixer), fixer.FixableDiagnosticIds,
            new SnapshotDiagnosticProvider([stale, .. diagnostics]), CancellationToken.None);
        CodeAction action = (await fixer.GetFixAllProvider().GetFixAsync(context))!;
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(await AnalyzerContinuationTestHelpers.ApplyAsync(document, action), expected);
    }

    [TestMethod]
    [DataRow(false, DisplayName = "ParenthesizedOutVariableSingleFix")]
    [DataRow(true, DisplayName = "ParenthesizedOutVariableFixAll")]
    public async Task ConditionalAccess_LambdaWithParenthesizedOutVariable_LeavesDeclarationBeforeRead(bool fixAll)
    {
        const string source = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                private string GetText(out string text) => text = "abc";
                public Action Check() => () => Assert.IsTrue(GetText(out var text).Length == ((text?.Length)));
                public Action Other(string value) => () => Assert.AreEqual(3, value?.Length);
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            document, new AssertionArgsShouldAvoidConditionalAccessAnalyzer(), enableDisabledRules: true);
        Assert.HasCount(2, diagnostics);
        var fixer = new AssertionArgsShouldAvoidConditionalAccessFixer();
        if (!fixAll)
        {
            Assert.IsEmpty(await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostics[0], fixer));
            return;
        }

        const string expected = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class Tests
            {
                private string GetText(out string text) => text = "abc";
                public Action Check() => () => Assert.IsTrue(GetText(out var text).Length == ((text?.Length)));
                public Action Other(string value) => () =>
                {
                    Assert.IsNotNull(value);
                    Assert.AreEqual(3, value.Length);
                };
            }
            """;
        var context = new FixAllContext(document, fixer, FixAllScope.Document, nameof(AssertionArgsShouldAvoidConditionalAccessFixer), fixer.FixableDiagnosticIds,
            new SnapshotDiagnosticProvider(diagnostics), CancellationToken.None);
        CodeAction action = (await fixer.GetFixAllProvider().GetFixAsync(context))!;
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(await AnalyzerContinuationTestHelpers.ApplyAsync(document, action), expected);
    }

    [TestMethod]
    public async Task CollectionMigration_ImplicitOptionalArgument_DoesNotPartiallyRewriteTheCall()
    {
        const string source = """
            namespace Microsoft.VisualStudio.TestTools.UnitTesting
            {
                public static class CollectionAssert
                {
                    public static void Contains(System.Collections.ICollection collection, object element, string message = "fallback") { }
                }
            }
            public class Tests
            {
                public void Check()
                {
                    Microsoft.VisualStudio.TestTools.UnitTesting.CollectionAssert.Contains(new[] { 17, 29 }, 17);
                }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source, includeMSTest: false);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(document, new CollectionAssertToAssertAnalyzer());
        Diagnostic diagnostic = Assert.ContainsSingle(diagnostics);
        AnalyzerContinuationTestHelpers.AssertDiagnostic(diagnostic, "MSTEST0068", DiagnosticSeverity.Info, source,
            "Microsoft.VisualStudio.TestTools.UnitTesting.CollectionAssert.Contains(new[] { 17, 29 }, 17)",
            "Use 'Assert.Contains' instead of 'CollectionAssert.Contains'");
        List<CodeAction> actions = await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostic, new CollectionAssertToAssertFixer());
        Assert.HasCount(1, actions);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(await AnalyzerContinuationTestHelpers.ApplyAsync(document, actions[0]), source);
    }

    [TestMethod]
    public async Task CancellationToken_OutOfOrderNamedArguments_AppendsANamedTokenWithoutReordering()
    {
        const string source = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            [TestClass]
            public class Tests
            {
                public TestContext TestContext { get; set; }
                [TestMethod]
                public void Check() { Work(second: 29, first: 17); }
                private void Work(int first, int second) { }
                private void Work(int first, int second, CancellationToken token) { }
            }
            """;
        const string expected = """
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            [TestClass]
            public class Tests
            {
                public TestContext TestContext { get; set; }
                [TestMethod]
                public void Check() { Work(second: 29, first: 17, token: TestContext.CancellationToken); }
                private void Work(int first, int second) { }
                private void Work(int first, int second, CancellationToken token) { }
            }
            """;
        await VerifyFixAsync(source, expected, new FlowTestContextCancellationTokenAnalyzer(), new FlowTestContextCancellationTokenFixer(),
            "MSTEST0049", DiagnosticSeverity.Info, "Work(second: 29, first: 17)",
            "Consider using the overload that accepts a CancellationToken and pass 'TestContext.CancellationToken'");
    }

    [TestMethod]
    public async Task ExecuteOverride_IncompleteReturn_PreservesTheIndependentCompilerError()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class CustomAttribute : TestMethodAttribute
            {
                public override TestResult[] Execute(ITestMethod testMethod) { return; }
            }
            """;
        const string expected = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class CustomAttribute : TestMethodAttribute
            {
                public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod) { return; }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        Compilation compilation = (await document.Project.GetCompilationAsync())!;
        AnalyzerContinuationTestHelpers.AssertCompilerErrors(compilation, "CS0115", "CS0126");
        Diagnostic diagnostic = compilation.GetDiagnostics().Single(candidate => candidate.Id == "CS0115");
        Assert.AreEqual("Execute", source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length));
        List<CodeAction> actions = await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostic, new UseExecuteAsyncOverrideFixer());
        Assert.HasCount(1, actions);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(await AnalyzerContinuationTestHelpers.ApplyAsync(document, actions[0]), expected, "CS0126");
    }

    internal static string ProperAssertSource(string invocation) => $$"""
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using Microsoft.VisualStudio.TestTools.UnitTesting;
        public class Tests
        {
            public void Check(object item, bool flag, List<string> values)
            {
                {{invocation}};
            }
        }
        """;

    internal static string BooleanSource(string invocation) => $$"""
        using Microsoft.VisualStudio.TestTools.UnitTesting;
        public class Tests
        {
            public void Check(bool flag, bool other)
            {
                {{invocation}};
            }
        }
        """;

    internal static string OSSource(string attribute, string statement) => $$"""
        using System;
        using Microsoft.VisualStudio.TestTools.UnitTesting;
        public class Tests
        {
            [TestMethod]
            [{{attribute}}]
            public void Check()
            {
                {{statement}}
                Assert.AreEqual(17, GetValue());
            }
            private int GetValue() => 17;
        }
        """;

    private static string CallerInfoSource(string parameters, string initializer) => $$"""
        using System.Runtime.CompilerServices;
        using Microsoft.VisualStudio.TestTools.UnitTesting;
        public class CustomTestMethodAttribute : TestMethodAttribute
        {
            public CustomTestMethodAttribute({{parameters}}){{initializer}} { }
        }
        """;

    private static async Task VerifyFixAsync(
        string source,
        string expected,
        DiagnosticAnalyzer analyzer,
        CodeFixProvider fixer,
        string id,
        DiagnosticSeverity severity,
        string span,
        string message,
        bool includeMSTest = true,
        string[]? originalCompilerErrors = null,
        string[]? fixedCompilerErrors = null)
    {
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source, includeMSTest);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            document, analyzer, expectedCompilerErrors: originalCompilerErrors ?? []);
        Assert.HasCount(1, diagnostics);
        AnalyzerContinuationTestHelpers.AssertDiagnostic(diagnostics[0], id, severity, source, span, message);
        List<CodeAction> actions = await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostics[0], fixer);
        Assert.HasCount(1, actions);
        Assert.IsFalse(string.IsNullOrWhiteSpace(actions[0].Title));
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, actions[0]);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, expected, fixedCompilerErrors ?? []);
    }

    private sealed class SnapshotDiagnosticProvider(ImmutableArray<Diagnostic> diagnostics) : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            SyntaxTree? tree = await document.GetSyntaxTreeAsync(cancellationToken);
            return diagnostics.Where(diagnostic => diagnostic.Location.SourceTree == tree);
        }

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken)
            => Task.FromResult<IEnumerable<Diagnostic>>([]);

        public override Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
            => Task.FromResult<IEnumerable<Diagnostic>>(diagnostics);
    }
}
