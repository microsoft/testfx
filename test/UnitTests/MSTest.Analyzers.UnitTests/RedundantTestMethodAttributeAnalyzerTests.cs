// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.RedundantTestMethodAttributeAnalyzer,
    MSTest.Analyzers.RedundantTestMethodAttributeFixer>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class RedundantTestMethodAttributeAnalyzerTests
{
    [TestMethod]
    public void Rule_IsEnabledByDefaultAsUsageSuggestion()
    {
        DiagnosticDescriptor rule = Assert.ContainsSingle(new RedundantTestMethodAttributeAnalyzer().SupportedDiagnostics);
        Assert.AreEqual("MSTEST0086", rule.Id);
        Assert.AreEqual("Usage", rule.Category);
        Assert.AreEqual(DiagnosticSeverity.Info, rule.DefaultSeverity);
        Assert.IsTrue(rule.IsEnabledByDefault);
    }

    [TestMethod]
    public async Task WhenMethodConditionMatchesClassCondition_RemovesMethodCondition()
    {
        string code = """
            using System.Runtime.Versioning;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [SupportedOSPlatform("windows")]
            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:OSCondition(OperatingSystems.Windows)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using System.Runtime.Versioning;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [SupportedOSPlatform("windows")]
            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[OSCondition]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenMethodConditionIsBroaderThanClassCondition_RemovesMethodCondition()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:OSCondition(OperatingSystems.Windows | OperatingSystems.Linux)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[OSCondition]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenMethodConditionExcludesOSAlreadyExcludedByClass_RemovesMethodCondition()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:OSCondition(ConditionMode.Exclude, OperatingSystems.Linux)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[OSCondition]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenNonInheritedClassAttributesCanBeBypassedByDerivedTestClass_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            [CICondition(ConditionMode.Exclude)]
            [Ignore("Class reason")]
            [Retry(3)]
            [DependsOn(nameof(Setup))]
            public class BaseTestClass
            {
                [TestMethod]
                public void Setup()
                {
                }

                [TestMethod]
                [OSCondition(OperatingSystems.Windows)]
                [CICondition(ConditionMode.Exclude)]
                [Ignore("Class reason")]
                [Retry(3)]
                [DependsOn(nameof(Setup))]
                public void TestMethod()
                {
                }
            }

            [TestClass]
            public class DerivedTestClass : BaseTestClass
            {
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenMethodConditionFurtherRestrictsClassCondition_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows | OperatingSystems.Linux)]
            public class MyTestClass
            {
                [TestMethod]
                [OSCondition(OperatingSystems.Windows)]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenMethodConditionRestrictsUnknownOperatingSystems_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(ConditionMode.Exclude, OperatingSystems.Linux)]
            public class MyTestClass
            {
                [TestMethod]
                [OSCondition(OperatingSystems.Windows | OperatingSystems.OSX | OperatingSystems.FreeBSD)]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenClassOSConditionHasEmptyMessageAndMethodHasMessage_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows, IgnoreMessage = "")]
            public sealed class MyTestClass
            {
                [TestMethod]
                [OSCondition(OperatingSystems.Windows | OperatingSystems.Linux, IgnoreMessage = "Method reason")]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenClassAndMethodOSConditionsHaveEmptyMessages_RemovesMethodCondition()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows, IgnoreMessage = "")]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:OSCondition(OperatingSystems.Windows | OperatingSystems.Linux, IgnoreMessage = "")|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows, IgnoreMessage = "")]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[OSCondition]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenMethodHasNoClassCondition_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [OSCondition(OperatingSystems.Windows)]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenConditionsShareAttributeList_RemovesOnlyMethodCondition()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod, {|#0:OSCondition(OperatingSystems.Windows)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[OSCondition]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenRedundantAttributeInSharedListHasComment_KeepsComment()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod, /* Windows only. */ {|#0:OSCondition(OperatingSystems.Windows)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [OSCondition(OperatingSystems.Windows)]
            public sealed class MyTestClass
            {
                [TestMethod /* Windows only. */ ]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[OSCondition]", "TestMethod"),
            fixedCode);
    }

#if NET
    [TestMethod]
    public async Task WhenArchitectureConditionIsBroaderThanClassCondition_RemovesMethodCondition()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ArchitectureCondition(TestArchitectures.X64)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:ArchitectureCondition(TestArchitectures.X64 | TestArchitectures.Arm64)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ArchitectureCondition(TestArchitectures.X64)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[ArchitectureCondition]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenClassArchitectureConditionHasEmptyMessageAndMethodHasMessage_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ArchitectureCondition(TestArchitectures.X64, IgnoreMessage = "")]
            public class MyTestClass
            {
                [TestMethod]
                [ArchitectureCondition(TestArchitectures.X64 | TestArchitectures.Arm64, IgnoreMessage = "Method reason")]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenArchitectureConditionCanBeBypassedByDerivedTestClass_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ArchitectureCondition(TestArchitectures.X64)]
            public class BaseTestClass
            {
                [TestMethod]
                [ArchitectureCondition(TestArchitectures.X64)]
                public void TestMethod()
                {
                }
            }

            [TestClass]
            public class DerivedTestClass : BaseTestClass
            {
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }
#endif

    [TestMethod]
    public async Task WhenCIConditionMatchesClassCondition_RemovesMethodCondition()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [CICondition(ConditionMode.Exclude)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:CICondition(ConditionMode.Exclude)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [CICondition(ConditionMode.Exclude)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[CICondition]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenClassCIConditionHasEmptyMessageAndMethodHasMessage_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [CICondition(ConditionMode.Exclude, IgnoreMessage = "")]
            public class MyTestClass
            {
                [TestMethod]
                [CICondition(ConditionMode.Exclude, IgnoreMessage = "Method reason")]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenClassAndMethodDisableParallelization_RemovesMethodAttribute()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DoNotParallelize]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:DoNotParallelize|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DoNotParallelize]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[DoNotParallelize]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenRetrySettingsMatchClassSettings_RemovesMethodAttribute()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Retry(3, MillisecondsDelayBetweenRetries = 100, BackoffType = DelayBackoffType.Exponential)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:Retry(3, BackoffType = DelayBackoffType.Exponential, MillisecondsDelayBetweenRetries = 100)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Retry(3, MillisecondsDelayBetweenRetries = 100, BackoffType = DelayBackoffType.Exponential)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[Retry]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenClassRetryHasMalformedDuplicateDelay_UsesFirstIntegerValue()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Retry(3, MillisecondsDelayBetweenRetries = "bad", MillisecondsDelayBetweenRetries = 100)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:Retry(3, MillisecondsDelayBetweenRetries = 100)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Retry(3, MillisecondsDelayBetweenRetries = "bad", MillisecondsDelayBetweenRetries = 100)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        var test = new VerifyCS.Test
        {
            TestCode = code,
            FixedCode = fixedCode,
            CompilerDiagnostics = CompilerDiagnostics.None,
        };
        test.ExpectedDiagnostics.Add(
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[Retry]", "TestMethod"));

        await test.RunAsync();
    }

    [TestMethod]
    public async Task WhenRetrySettingsDifferFromClassSettings_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Retry(3)]
            public class MyTestClass
            {
                [TestMethod]
                [Retry(2)]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenClassResourceLockIsStronger_RemovesMethodAttribute()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ResourceLock("Database")]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:ResourceLock("Database", Mode = ResourceAccessMode.Read)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ResourceLock("Database")]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[ResourceLock]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenMethodResourceLockIsStrongerThanClassLock_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ResourceLock("Database", Mode = ResourceAccessMode.Read)]
            public class MyTestClass
            {
                [TestMethod]
                [ResourceLock("Database")]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenClassIgnoreMessageTakesPrecedence_RemovesMethodIgnore()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Ignore("Class reason")]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:Ignore("Method reason")|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Ignore("Class reason")]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[Ignore]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenClassIgnoreHasDuplicateNamedMessages_UsesLastMessage()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Ignore(IgnoreMessage = "Class reason", IgnoreMessage = "")]
            public sealed class MyTestClass
            {
                [TestMethod]
                [Ignore("Method reason")]
                public void TestMethod()
                {
                }
            }
            """;

        var test = new VerifyCS.Test
        {
            TestCode = code,
            CompilerDiagnostics = CompilerDiagnostics.None,
        };

        await test.RunAsync();
    }

    [TestMethod]
    public async Task WhenMethodIgnoreProvidesOnlyMessage_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Ignore]
            public class MyTestClass
            {
                [TestMethod]
                [Ignore("Method reason")]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestCategoryMatchesClassCategory_RemovesMethodAttribute()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [TestCategory("Integration")]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:TestCategory("Integration")|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [TestCategory("Integration")]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[TestCategory]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenTestPropertyMatchesClassProperty_RemovesMethodAttribute()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [TestProperty("Feature", "Search")]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:TestProperty("Feature", "Search")|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [TestProperty("Feature", "Search")]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[TestProperty]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenTestPropertyValueDiffersFromClassProperty_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [TestProperty("Feature", "Search")]
            public class MyTestClass
            {
                [TestMethod]
                [TestProperty("Feature", "Checkout")]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDeploymentItemMatchesClassItem_RemovesMethodAttribute()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DeploymentItem("TestData/", "Data")]
            public class MyTestClass
            {
                [TestMethod]
                [{|#0:DeploymentItem("testdata", "data")|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DeploymentItem("TestData/", "Data")]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[DeploymentItem]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenDependencyMatchesClassDependency_RemovesMethodAttribute()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DependsOn(nameof(Setup))]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void Setup()
                {
                }

                [TestMethod]
                [{|#0:DependsOn(nameof(Setup))|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DependsOn(nameof(Setup))]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void Setup()
                {
                }

                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[DependsOn]", "TestMethod"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenMethodDependencyStrengthensClassDependency_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DependsOn(nameof(Setup), ProceedOnFailure = true)]
            public class MyTestClass
            {
                [TestMethod]
                public void Setup()
                {
                }

                [TestMethod]
                [DependsOn(nameof(Setup))]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenClassDependencyIsDroppedAsSelfReference_MethodDependencyIsNotRedundant()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DependsOn(nameof(TestMethod))]
            public class MyTestClass
            {
                [TestMethod]
                [DependsOn(nameof(TestMethod))]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenMemberConditionMatchesClassCondition_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [MemberCondition(typeof(Conditions), nameof(Conditions.IsSupported))]
            public class MyTestClass
            {
                [TestMethod]
                [MemberCondition(typeof(Conditions), nameof(Conditions.IsSupported))]
                public void TestMethod()
                {
                }
            }

            public static class Conditions
            {
                public static bool IsSupported => true;
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenExecutableConditionMatchesClassCondition_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ExecutableCondition("dotnet")]
            public class MyTestClass
            {
                [TestMethod]
                [ExecutableCondition("dotnet")]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

#if NET
    [TestMethod]
    public async Task WhenMethodArchitectureIncludeMatchesClassExclude_RemovesMethodCondition()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ArchitectureCondition(ConditionMode.Exclude, TestArchitectures.X64)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [{|#0:ArchitectureCondition(TestArchitectures.X86 | TestArchitectures.Arm | TestArchitectures.Arm64 | TestArchitectures.Wasm | TestArchitectures.S390x | TestArchitectures.LoongArch64 | TestArchitectures.Armv6 | TestArchitectures.Ppc64le | TestArchitectures.RiscV64)|}]
                public void TestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [ArchitectureCondition(ConditionMode.Exclude, TestArchitectures.X64)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.Diagnostic().WithLocation(0).WithArguments("[ArchitectureCondition]", "TestMethod"),
            fixedCode);
    }
#endif

    [TestMethod]
    public async Task WhenSealedClassCIConditionIsMalformed_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [{|CS7036:CICondition|}]
            public sealed class MyTestClass
            {
                [TestMethod]
                [CICondition(ConditionMode.Exclude)]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDeploymentItemsHaveNullOutputDirectory_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DeploymentItem("TestData", null)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [DeploymentItem("TestData", null)]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDependenciesHaveNullMethodName_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DependsOn((string)null)]
            public sealed class MyTestClass
            {
                [TestMethod]
                [DependsOn((string)null)]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenMethodDependencyStrengthensSealedClassDependency_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [DependsOn(nameof(Setup), ProceedOnFailure = true)]
            public sealed class MyTestClass
            {
                [TestMethod]
                public void Setup()
                {
                }

                [TestMethod]
                [DependsOn(nameof(Setup))]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenMethodHasDefaultRetryAndSealedClassHasNoRetry_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public sealed class MyTestClass
            {
                [TestMethod]
                [Retry(0)]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenMethodHasNullIgnoreMessageAndSealedClassHasNoIgnore_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public sealed class MyTestClass
            {
                [TestMethod]
                [Ignore(null)]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenClassNamedIgnoreMessageOverridesConstructorMessage_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            [Ignore("Class reason", IgnoreMessage = "")]
            public sealed class MyTestClass
            {
                [TestMethod]
                [Ignore("Method reason")]
                public void TestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }
}
