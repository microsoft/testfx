// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.RedundantTestMethodDisplayNameAnalyzer,
    MSTest.Analyzers.RedundantTestMethodDisplayNameFixer>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class RedundantTestMethodDisplayNameAnalyzerTests
{
    [TestMethod]
    public void Rule_IsEnabledByDefaultAsUsageSuggestion()
    {
        DiagnosticDescriptor rule = Assert.ContainsSingle(new RedundantTestMethodDisplayNameAnalyzer().SupportedDiagnostics);
        Assert.AreEqual("MSTEST0071", rule.Id);
        Assert.AreEqual("Usage", rule.Category);
        Assert.AreEqual(DiagnosticSeverity.Info, rule.DefaultSeverity);
        Assert.IsTrue(rule.IsEnabledByDefault);
    }

    [TestMethod]
    public async Task WhenTestMethodHasNoDisplayName_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDisplayNameIsDifferentFromMethodName_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod(DisplayName = "My friendly name")]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDisplayNameEqualsMethodName_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [[|TestMethod(DisplayName = "MyTestMethod")|]]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenDisplayNameEqualsMethodNameWithOtherArguments_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [[|TestMethod(DisplayName = "MyTestMethod", UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Auto)|]]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod(UnfoldingStrategy = TestDataSourceUnfoldingStrategy.Auto)]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenDataTestMethodDisplayNameEqualsMethodName_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [[|DataTestMethod(DisplayName = "MyTestMethod")|]]
                [DataRow(1)]
                public void MyTestMethod(int value)
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataTestMethod]
                [DataRow(1)]
                public void MyTestMethod(int value)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode, useMSTestV4: true);
    }

    [TestMethod]
    public async Task WhenNonTestMethodAttributeDisplayNameEqualsMethodName_NoDiagnostic()
    {
        string code = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public sealed class InfoAttribute : Attribute
            {
                public string DisplayName { get; set; }
            }

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                [Info(DisplayName = "MyTestMethod")]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDisplayNameEqualsMethodNameWithDifferentCasing_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod(DisplayName = "mytestmethod")]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenCustomDerivedAttributeDisplayNameEqualsMethodName_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomTestMethodAttribute : TestMethodAttribute { }

            [TestClass]
            public class MyTestClass
            {
                [[|CustomTestMethod(DisplayName = "MyTestMethod")|]]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomTestMethodAttribute : TestMethodAttribute { }

            [TestClass]
            public class MyTestClass
            {
                [CustomTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenMethodIsNotInTestClass_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyClass
            {
                [[|TestMethod(DisplayName = "MyTestMethod")|]]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyClass
            {
                [TestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenMethodHasCustomDerivedAttributeAndBuiltinTestMethodAttributeAndOnlyCustomHasRedundantDisplayName_SingleDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomTestMethodAttribute : TestMethodAttribute { }

            [TestClass]
            public class MyTestClass
            {
                [[|CustomTestMethod(DisplayName = "MyTestMethod")|]]
                [DataTestMethod(DisplayName = "My friendly name")]
                [DataRow(1)]
                public void MyTestMethod(int value)
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomTestMethodAttribute : TestMethodAttribute { }

            [TestClass]
            public class MyTestClass
            {
                [CustomTestMethod]
                [DataTestMethod(DisplayName = "My friendly name")]
                [DataRow(1)]
                public void MyTestMethod(int value)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode, useMSTestV4: true);
    }
}
