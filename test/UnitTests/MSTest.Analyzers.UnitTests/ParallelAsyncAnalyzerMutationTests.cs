// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class ParallelAsyncAnalyzerMutationTests
{
    private const string MinimalCoreLibrary = """
        namespace System
        {
            public class Object { }
            public abstract class ValueType { }
            public abstract class Enum : ValueType { }
            public class Attribute { }
            public struct Void { }
            public struct Boolean { }
            public struct Int32 { }
            public sealed class String { }
        }
        """;

    private const string ParallelPrologue = """
        using System;
        using System.Globalization;
        using Microsoft.VisualStudio.TestTools.UnitTesting;
        [assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]
        """;

    public static IEnumerable<object[]> AnalyzerRegistrations =>
    [
        [new SharedFileSystemPathInTestAnalyzer()],
        [new UndeclaredProcessGlobalStateMutationAnalyzer()],
        [new CurrentDirectoryMutationUnderParallelizationAnalyzer()],
        [new CultureMutationUnderParallelizationAnalyzer()],
        [new PreferConstantForResourceLockAnalyzer()],
        [new UseParallelizeAttributeAnalyzer()],
        [new AvoidThreadSleepAndTaskWaitInTestsAnalyzer()],
        [new PreferAsyncAssertionAnalyzer()],
        [new AvoidUsingAssertsInAsyncVoidContextAnalyzer()],
        [new AvoidAssertsInCatchBlocksAnalyzer()],
        [new AssertThrowsShouldContainSingleStatementAnalyzer()],
    ];

    [TestMethod]
    [DynamicData(nameof(AnalyzerRegistrations))]
    public void Initialize_EnablesConcurrentExecution(DiagnosticAnalyzer analyzer)
    {
        var context = new RecordingAnalysisContext();

        analyzer.Initialize(context);

        Assert.IsTrue(context.ConcurrentExecutionEnabled, analyzer.GetType().Name);
    }

    [TestMethod]
    public void Rules_HaveTheDocumentedDefaultEnablement()
    {
        string[] actual =
        [
            .. new DiagnosticAnalyzer[]
            {
                new CultureMutationUnderParallelizationAnalyzer(),
                new CurrentDirectoryMutationUnderParallelizationAnalyzer(),
                new PreferAsyncAssertionAnalyzer(),
                new PreferConstantForResourceLockAnalyzer(),
                new SharedFileSystemPathInTestAnalyzer(),
                new UndeclaredProcessGlobalStateMutationAnalyzer(),
                new AvoidThreadSleepAndTaskWaitInTestsAnalyzer(),
                new AssertThrowsShouldContainSingleStatementAnalyzer(),
            }.Select(analyzer => $"{analyzer.GetType().Name}={analyzer.SupportedDiagnostics[0].IsEnabledByDefault}"),
        ];

        AssertSequence(
            new[]
            {
                "CultureMutationUnderParallelizationAnalyzer=True",
                "CurrentDirectoryMutationUnderParallelizationAnalyzer=True",
                "PreferAsyncAssertionAnalyzer=True",
                "PreferConstantForResourceLockAnalyzer=True",
                "SharedFileSystemPathInTestAnalyzer=True",
                "UndeclaredProcessGlobalStateMutationAnalyzer=True",
                "AvoidThreadSleepAndTaskWaitInTestsAnalyzer=False",
                "AssertThrowsShouldContainSingleStatementAnalyzer=True",
            },
            actual);
    }

    // Each row builds a compilation that contains only the listed BCL/MSTest types (a minimal core library), runs the
    // compilation-start callback and records the actions it registers. A missing type must short-circuit the analyzer
    // and any single available type must be enough to register its operation callbacks.
    [TestMethod]
    [DataRow("SharedFileSystem", "File,TestMethod", "Invocation")]
    [DataRow("SharedFileSystem", "Directory,TestMethod", "Invocation")]
    [DataRow("SharedFileSystem", "TestMethod", "")]
    [DataRow("SharedFileSystem", "File", "")]
    [DataRow("Undeclared", "Environment,TestMethod", "Invocation")]
    [DataRow("Undeclared", "Console,TestMethod", "Invocation")]
    [DataRow("Undeclared", "TestMethod", "")]
    [DataRow("Undeclared", "Environment", "")]
    [DataRow("CurrentDirectory", "Environment,TestMethod", "SimpleAssignment,CompoundAssignment")]
    [DataRow("CurrentDirectory", "Directory,TestMethod", "Invocation")]
    [DataRow("CurrentDirectory", "TestMethod", "")]
    [DataRow("CurrentDirectory", "Directory", "")]
    [DataRow("Culture", "CultureInfo,TestMethod", "SimpleAssignment,CompoundAssignment,CoalesceAssignment")]
    [DataRow("Culture", "TestMethod", "")]
    [DataRow("Culture", "CultureInfo", "")]
    [DataRow("ThreadSleep", "Thread,TestMethod", "Invocation")]
    [DataRow("ThreadSleep", "Task,TestMethod", "Invocation")]
    [DataRow("ThreadSleep", "TaskOfT,TestMethod", "Invocation;PropertyReference")]
    [DataRow("ThreadSleep", "Thread", "")]
    [DataRow("AssertsInCatch", "StringAssert", "Invocation")]
    [DataRow("AssertsInCatch", "CollectionAssert", "Invocation")]
    [DataRow("AsyncVoid", "StringAssert", "Invocation")]
    [DataRow("AsyncVoid", "CollectionAssert", "Invocation")]
    [DataRow("AsyncVoid", "TestMethod", "")]
    [DataRow("PreferConstant", "ResourceLock", "Symbol:Method,NamedType")]
    [DataRow("PreferConstant", "TestMethod", "")]
    [DataRow("AssertThrows", "Assert", "Invocation")]
    [DataRow("AssertThrows", "TestMethod", "")]
    public void CompilationStart_RegistersCallbacksOnlyWhenTheRequiredTypesExist(string analyzerName, string availableTypes, string expectedRegistrations)
    {
        DiagnosticAnalyzer analyzer = analyzerName switch
        {
            "SharedFileSystem" => new SharedFileSystemPathInTestAnalyzer(),
            "Undeclared" => new UndeclaredProcessGlobalStateMutationAnalyzer(),
            "CurrentDirectory" => new CurrentDirectoryMutationUnderParallelizationAnalyzer(),
            "Culture" => new CultureMutationUnderParallelizationAnalyzer(),
            "ThreadSleep" => new AvoidThreadSleepAndTaskWaitInTestsAnalyzer(),
            "AssertsInCatch" => new AvoidAssertsInCatchBlocksAnalyzer(),
            "AsyncVoid" => new AvoidUsingAssertsInAsyncVoidContextAnalyzer(),
            "PreferConstant" => new PreferConstantForResourceLockAnalyzer(),
            "AssertThrows" => new AssertThrowsShouldContainSingleStatementAnalyzer(),
            _ => throw new ArgumentOutOfRangeException(nameof(analyzerName)),
        };
        string source = MinimalCoreLibrary + Environment.NewLine + string.Join(
            Environment.NewLine,
            availableTypes.Split(',').Select(type => type switch
            {
                "File" => "namespace System.IO { public static class File { } }",
                "Directory" => "namespace System.IO { public static class Directory { } }",
                "Environment" => "namespace System { public static class Environment { } }",
                "Console" => "namespace System { public static class Console { } }",
                "CultureInfo" => "namespace System.Globalization { public class CultureInfo { } }",
                "Thread" => "namespace System.Threading { public sealed class Thread { } }",
                "Task" => "namespace System.Threading.Tasks { public class Task { } }",
                "TaskOfT" => "namespace System.Threading.Tasks { public class Task<TResult> { } }",
                _ => $"namespace Microsoft.VisualStudio.TestTools.UnitTesting {{ public class {type}{(type.EndsWith("Assert", StringComparison.Ordinal) ? string.Empty : "Attribute : System.Attribute")} {{ }} }}",
            }));
        Compilation compilation = CreateMinimalCompilation(source);
        AnalyzerContinuationTestHelpers.AssertCompilerErrors(compilation);
        var analysisContext = new RecordingAnalysisContext();
        analyzer.Initialize(analysisContext);
        var startContext = new RecordingCompilationStartContext(compilation, AlwaysModeOptions());

        foreach (Action<CompilationStartAnalysisContext> action in analysisContext.CompilationStartActions)
        {
            action(startContext);
        }

        Assert.HasCount(1, analysisContext.CompilationStartActions);
        Assert.AreEqual(expectedRegistrations, string.Join(";", startContext.Registrations));
    }

    [TestMethod]
    public async Task ThreadSleep_TaskOfTDeclaringItsOwnWait_IsReported()
    {
        const string source = MinimalCoreLibrary + """

            namespace System.Threading.Tasks { public class Task<TResult> { public void Wait() { } } }
            namespace Microsoft.VisualStudio.TestTools.UnitTesting { public class TestMethodAttribute : System.Attribute { } }
            public class Tests
            {
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]
                public void Check() { new System.Threading.Tasks.Task<int>().Wait(); }
            }
            """;
        var analyzer = new AvoidThreadSleepAndTaskWaitInTestsAnalyzer();
        Compilation compilation = CreateMinimalCompilation(source, analyzer);
        AnalyzerContinuationTestHelpers.AssertCompilerErrors(compilation);

        ImmutableArray<Diagnostic> diagnostics = await compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync();

        AssertSequence(
            new[] { "new System.Threading.Tasks.Task<int>().Wait()|" + ThreadSleepMessage("Task.Wait") },
            diagnostics.Select(diagnostic => Format(source, diagnostic)).ToArray());
    }

    [TestMethod]
    public async Task SharedFileSystem_MoveAndReplaceReportTheirConstantDestinations()
    {
        const string source = ParallelPrologue + """

            [TestClass]
            public class Tests
            {
                private readonly string _source = "dynamic";

                [TestMethod]
                public void Check()
                {
                    System.IO.File.Move(_source, "C:\\move-dest");
                    System.IO.File.Replace(_source, "C:\\replace-dest", null);
                }
            }
            """;

        AssertSequence(
            new[]
            {
                """System.IO.File.Move(_source, "C:\\move-dest")|""" + SharedFileSystemMessage("C:\\move-dest"),
                """System.IO.File.Replace(_source, "C:\\replace-dest", null)|""" + SharedFileSystemMessage("C:\\replace-dest"),
            },
            await DiagnoseAsync(new SharedFileSystemPathInTestAnalyzer(), source));
    }

    [TestMethod]
    public async Task SharedFileSystem_UserStaticMethodWithFileSystemName_IsNotReported()
    {
        const string source = ParallelPrologue + """

            public static class Helper { public static void Delete(string path) { } }

            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check() { Helper.Delete("C:\\shared"); }
            }
            """;

        Assert.IsEmpty(await DiagnoseAsync(new SharedFileSystemPathInTestAnalyzer(), source));
    }

    [TestMethod]
    public async Task CurrentDirectory_OtherDirectoryApisAndUnrelatedStaticCalls_AreNotReported()
    {
        const string source = ParallelPrologue + """

            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check(string path)
                {
                    System.IO.Directory.CreateDirectory(path);
                    Math.Abs(1);
                }
            }
            """;

        Assert.IsEmpty(await DiagnoseAsync(new CurrentDirectoryMutationUnderParallelizationAnalyzer(), source));
    }

    [TestMethod]
    public async Task Undeclared_ConsoleMethodsThatDoNotRedirect_AreNotReported()
    {
        const string source = ParallelPrologue + """

            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check()
                {
                    Console.WriteLine("x");
                    Math.Abs(1);
                }
            }
            """;

        Assert.IsEmpty(await DiagnoseAsync(new UndeclaredProcessGlobalStateMutationAnalyzer(), source));
    }

    [TestMethod]
    public async Task Undeclared_NonResourceLockAttributeCarryingTheResourceKey_DoesNotSuppress()
    {
        const string source = ParallelPrologue + """

            [TestClass]
            public class Tests
            {
                [TestMethod]
                [TestCategory("System.Environment.Variables")]
                public void Check() { Environment.SetEnvironmentVariable("KEY", "VALUE"); }
            }
            """;

        AssertSequence(
            new[] { """Environment.SetEnvironmentVariable("KEY", "VALUE")|""" + UndeclaredMessage("Environment.SetEnvironmentVariable", "EnvironmentVariables") },
            await DiagnoseAsync(new UndeclaredProcessGlobalStateMutationAnalyzer(), source));
    }

    [TestMethod]
    public async Task Undeclared_ResourceLockWithoutConstructorArguments_DoesNotSuppressOrCrash()
    {
        const string source = """
            [assembly: Microsoft.VisualStudio.TestTools.UnitTesting.Parallelize]

            namespace Microsoft.VisualStudio.TestTools.UnitTesting
            {
                public sealed class TestClassAttribute : System.Attribute { }
                public class TestMethodAttribute : System.Attribute { }
                public sealed class ParallelizeAttribute : System.Attribute { }
                [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = true)]
                public sealed class ResourceLockAttribute : System.Attribute { }
            }

            [Microsoft.VisualStudio.TestTools.UnitTesting.TestClass]
            public class Tests
            {
                [Microsoft.VisualStudio.TestTools.UnitTesting.TestMethod]
                [Microsoft.VisualStudio.TestTools.UnitTesting.ResourceLock]
                public void Check() { System.Environment.SetEnvironmentVariable("KEY", "VALUE"); }
            }
            """;

        AssertSequence(
            new[] { """System.Environment.SetEnvironmentVariable("KEY", "VALUE")|""" + UndeclaredMessage("Environment.SetEnvironmentVariable", "EnvironmentVariables") },
            await DiagnoseAsync(new UndeclaredProcessGlobalStateMutationAnalyzer(), source, includeMSTest: false));
    }

    [TestMethod]
    [DataRow("global", "never", false)]
    [DataRow("tree", "never", false)]
    [DataRow("global", "always", true)]
    [DataRow("tree", "always", true)]
    public async Task ParallelSafetyMode_OnlyTheAlwaysValueEnablesTheRulesWithoutParallelize(string scope, string mode, bool expectDiagnostic)
    {
        const string source = """
            using System.Globalization;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check() { CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture; }
            }
            """;
        Dictionary<string, string> values = new() { ["mstest_parallel_safety_mode"] = mode };
        var options = new TestOptionsProvider(
            scope == "global" ? values : [],
            scope == "tree" ? values : []);

        string[] diagnostics = await DiagnoseAsync(new CultureMutationUnderParallelizationAnalyzer(), source, options: options);

        AssertSequence(
            expectDiagnostic ? new[] { "CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture|" + CultureMessage() } : [],
            diagnostics);
    }

    [TestMethod]
    [DataRow("[TestCleanup] public void Fixture()")]
    [DataRow("[ClassCleanup] public static void Fixture()")]
    public async Task Culture_MutationInsideCleanupFixtures_IsReported(string fixtureDeclaration)
    {
        string source = ParallelPrologue + $$"""

            [TestClass]
            public class Tests
            {
                {{fixtureDeclaration}} { CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture; }

                [TestMethod]
                public void Check() { }
            }
            """;

        AssertSequence(
            new[] { "CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture|" + CultureMessage() },
            await DiagnoseAsync(new CultureMutationUnderParallelizationAnalyzer(), source));
    }

    [TestMethod]
    public async Task ThreadSleep_ReportsTheBlockingApiNamesAndIgnoresLookalikes()
    {
        const string source = """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public sealed class Holder { public int Result { get; set; } }

            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check(Task task, Holder holder)
                {
                    Thread.Yield();
                    _ = Task<int>.Factory;
                    _ = holder.Result;
                    Task.WaitAll(task);
                    _ = Task.FromResult(1).Result;
                }

                [Obsolete]
                public void NotATest() { Thread.Sleep(1); }
            }
            """;

        AssertSequence(
            new[]
            {
                "Task.WaitAll(task)|" + ThreadSleepMessage("Task.WaitAll"),
                "Task.FromResult(1).Result|" + ThreadSleepMessage("Task<TResult>.Result"),
            },
            await DiagnoseAsync(new AvoidThreadSleepAndTaskWaitInTestsAnalyzer(), source));
    }

    [TestMethod]
    public async Task AssertsInCatch_ThrowingANonAssertExceptionInCatch_IsNotReported()
    {
        const string source = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check()
                {
                    try { }
                    catch { throw new InvalidOperationException(); }
                }
            }
            """;

        Assert.IsEmpty(await DiagnoseAsync(new AvoidAssertsInCatchBlocksAnalyzer(), source));
    }

    [TestMethod]
    public async Task AssertThrows_OnlyAssertThrowsMethodsAreInspected()
    {
        const string source = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public static class Helper { public static void ThrowsSomething(Action action) { } }

            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check()
                {
                    Assert.AreEqual<Action>(() => { First(); Second(); }, null);
                    Helper.ThrowsSomething(() => { First(); Second(); });
                    Assert.Throws<Exception>(() => { First(); Second(); });
                }

                private static void First() { }

                private static void Second() { }
            }
            """;

        string[] diagnostics = await DiagnoseAsync(new AssertThrowsShouldContainSingleStatementAnalyzer(), source);

        Assert.HasCount(1, diagnostics);
        Assert.StartsWith("Assert.Throws<Exception>(", diagnostics[0]);
    }

    [TestMethod]
    [DataRow("public unsafe void Check()", false)]
    [DataRow("public void Check()", true)]
    public async Task PreferAsync_UnsafeTestMethod_IsNotReported(string declaration, bool expectDiagnostic)
    {
        string source = $$"""
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class Tests
            {
                [TestMethod]
                {{declaration}}
                {
                    Assert.ThrowsExactly<InvalidOperationException>(() => BarAsync().GetAwaiter().GetResult());
                }

                private static Task BarAsync() => Task.CompletedTask;
            }
            """;

        Assert.HasCount(expectDiagnostic ? 1 : 0, await DiagnoseAsync(new PreferAsyncAssertionAnalyzer(), source));
    }

    [TestMethod]
    public async Task PreferAsync_LambdaReturningAnExplicitLocalAfterBlocking_IsNotReported()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class Tests
            {
                [TestMethod]
                public void Check()
                {
                    object value = new();
                    Assert.Throws<Exception>(() => { BarAsync().GetAwaiter().GetResult(); return value; });
                }

                private static Task BarAsync() => Task.CompletedTask;
            }
            """;

        Assert.IsEmpty(await DiagnoseAsync(new PreferAsyncAssertionAnalyzer(), source));
    }

    [TestMethod]
    public async Task PreferConstant_OtherAttributesWithStringLiterals_AreNotReported()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class Tests
            {
                [TestMethod]
                [TestCategory("literal")]
                public void Check() { }
            }
            """;

        Assert.IsEmpty(await DiagnoseAsync(new PreferConstantForResourceLockAnalyzer(), source));
    }

    private static void AssertSequence(string[] expected, string[] actual)
        => Assert.AreEqual(string.Join(Environment.NewLine, expected), string.Join(Environment.NewLine, actual));

    private static string SharedFileSystemMessage(string path)
        => string.Format(CultureInfo.InvariantCulture, MessageFormat(new SharedFileSystemPathInTestAnalyzer()), path);

    private static string UndeclaredMessage(string api, string resource)
        => string.Format(CultureInfo.InvariantCulture, MessageFormat(new UndeclaredProcessGlobalStateMutationAnalyzer()), api, resource);

    private static string CultureMessage()
        => string.Format(CultureInfo.InvariantCulture, MessageFormat(new CultureMutationUnderParallelizationAnalyzer()), "CultureInfo.DefaultThreadCurrentCulture");

    private static string ThreadSleepMessage(string api)
        => string.Format(CultureInfo.InvariantCulture, MessageFormat(new AvoidThreadSleepAndTaskWaitInTestsAnalyzer()), api);

    private static string MessageFormat(DiagnosticAnalyzer analyzer)
        => analyzer.SupportedDiagnostics.Single().MessageFormat.ToString(CultureInfo.InvariantCulture);

    private static AnalyzerOptions AlwaysModeOptions()
        => new([], new TestOptionsProvider(new() { ["mstest_parallel_safety_mode"] = "always" }, []));

    private static CSharpCompilation CreateMinimalCompilation(string source, DiagnosticAnalyzer? analyzer = null)
        => CSharpCompilation.Create(
            "MinimalCoreLibrary",
            [CSharpSyntaxTree.ParseText(source)],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
                .WithSpecificDiagnosticOptions(analyzer?.SupportedDiagnostics.ToDictionary(rule => rule.Id, _ => ReportDiagnostic.Info) ?? []));

    private static async Task<string[]> DiagnoseAsync(DiagnosticAnalyzer analyzer, string source, bool includeMSTest = true, AnalyzerConfigOptionsProvider? options = null)
    {
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source, includeMSTest);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            document,
            analyzer,
            options is null ? null : new AnalyzerOptions([], options),
            enableDisabledRules: true);
        return [.. diagnostics.Select(diagnostic => Format(source, diagnostic))];
    }

    private static string Format(string source, Diagnostic diagnostic)
        => source.Substring(diagnostic.Location.SourceSpan.Start, diagnostic.Location.SourceSpan.Length) + "|" + diagnostic.GetMessage(CultureInfo.InvariantCulture);

    private sealed class RecordingAnalysisContext : AnalysisContext
    {
        public bool ConcurrentExecutionEnabled { get; private set; }

        public List<Action<CompilationStartAnalysisContext>> CompilationStartActions { get; } = [];

        public override void EnableConcurrentExecution() => ConcurrentExecutionEnabled = true;

        public override void ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags analysisMode)
        {
        }

        public override void RegisterCompilationStartAction(Action<CompilationStartAnalysisContext> action) => CompilationStartActions.Add(action);

        public override void RegisterCompilationAction(Action<CompilationAnalysisContext> action)
        {
        }

        public override void RegisterSemanticModelAction(Action<SemanticModelAnalysisContext> action)
        {
        }

        public override void RegisterSymbolAction(Action<SymbolAnalysisContext> action, ImmutableArray<SymbolKind> symbolKinds)
        {
        }

        public override void RegisterCodeBlockStartAction<TLanguageKindEnum>(Action<CodeBlockStartAnalysisContext<TLanguageKindEnum>> action)
        {
        }

        public override void RegisterCodeBlockAction(Action<CodeBlockAnalysisContext> action)
        {
        }

        public override void RegisterSyntaxTreeAction(Action<SyntaxTreeAnalysisContext> action)
        {
        }

        public override void RegisterSyntaxNodeAction<TLanguageKindEnum>(Action<SyntaxNodeAnalysisContext> action, ImmutableArray<TLanguageKindEnum> syntaxKinds)
        {
        }

        public override void RegisterOperationAction(Action<OperationAnalysisContext> action, ImmutableArray<OperationKind> operationKinds)
        {
        }
    }

    private sealed class RecordingCompilationStartContext(Compilation compilation, AnalyzerOptions options)
        : CompilationStartAnalysisContext(compilation, options, CancellationToken.None)
    {
        public List<string> Registrations { get; } = [];

        public override void RegisterOperationAction(Action<OperationAnalysisContext> action, ImmutableArray<OperationKind> operationKinds)
            => Registrations.Add(string.Join(",", operationKinds));

        public override void RegisterSymbolAction(Action<SymbolAnalysisContext> action, ImmutableArray<SymbolKind> symbolKinds)
            => Registrations.Add("Symbol:" + string.Join(",", symbolKinds));

        public override void RegisterCompilationEndAction(Action<CompilationAnalysisContext> action) => Registrations.Add("CompilationEnd");

        public override void RegisterSemanticModelAction(Action<SemanticModelAnalysisContext> action) => Registrations.Add("SemanticModel");

        public override void RegisterCodeBlockStartAction<TLanguageKindEnum>(Action<CodeBlockStartAnalysisContext<TLanguageKindEnum>> action) => Registrations.Add("CodeBlockStart");

        public override void RegisterCodeBlockAction(Action<CodeBlockAnalysisContext> action) => Registrations.Add("CodeBlock");

        public override void RegisterSyntaxTreeAction(Action<SyntaxTreeAnalysisContext> action) => Registrations.Add("SyntaxTree");

        public override void RegisterSyntaxNodeAction<TLanguageKindEnum>(Action<SyntaxNodeAnalysisContext> action, ImmutableArray<TLanguageKindEnum> syntaxKinds) => Registrations.Add("SyntaxNode");
    }

    private sealed class TestOptionsProvider(Dictionary<string, string> globalValues, Dictionary<string, string> treeValues) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions => new DictionaryOptions(globalValues);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => new DictionaryOptions(treeValues);

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => new DictionaryOptions([]);
    }

    private sealed class DictionaryOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            if (values.TryGetValue(key, out string? found))
            {
                value = found;
                return true;
            }

            value = null;
            return false;
        }
    }
}
