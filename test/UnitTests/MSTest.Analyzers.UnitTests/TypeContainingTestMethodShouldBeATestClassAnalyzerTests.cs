// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.TypeContainingTestMethodShouldBeATestClassAnalyzer,
    MSTest.Analyzers.AddTestClassFixer>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class TypeContainingTestMethodShouldBeATestClassAnalyzerTests
{
    [TestMethod]
    public async Task WhenTestClassHasTestMethod_NoDiagnostic()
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

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenClassWithoutTestAttribute_HaveTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class [|MyTestClass|]
            {
                [TestMethod]
                public void TestMethod1() {}
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1() {}
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenClassWithoutTestAttribute_AndWithoutTestMethods_InheritTestClassWithTestMethods_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class [|MyTestClass|] : WithTestMethods_WithoutTestClass
            {

            }

            [TestClass]
            public class WithTestMethods_WithoutTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                }

                [TestMethod]
                public void TestMethod2()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass : WithTestMethods_WithoutTestClass
            {

            }

            [TestClass]
            public class WithTestMethods_WithoutTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                }

                [TestMethod]
                public void TestMethod2()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenClassWithoutTestAttribute_AndWithTestMethods_InheritTestClass_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class Base
            {

            }

            public class [|MyTestClass|] : Base
            {
                [TestMethod]
                public void TestMethod1()
                {
                }

                [TestMethod]
                public void TestMethod2()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class Base
            {

            }

            [TestClass]
            public class MyTestClass : Base
            {
                [TestMethod]
                public void TestMethod1()
                {
                }

                [TestMethod]
                public void TestMethod2()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInheritedTestClassAttribute_HasInheritedTestMethodAttribute_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class DerivedTestMethod : TestMethodAttribute
            {
            }

            public class DerivedTestClass : TestClassAttribute
            {
            }

            [DerivedTestClass]
            public class MyTestClass
            {
                [DerivedTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenClassWithoutTestAttribute_HasInheritedTestMethodAttribute_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class DerivedTestMethod : TestMethodAttribute
            {
            }

            public class [|MyTestClass|]
            {
                [DerivedTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class DerivedTestMethod : TestMethodAttribute
            {
            }

            [TestClass]
            public class MyTestClass
            {
                [DerivedTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenAbstractClassWithoutTestAttribute_HaveTestMethod_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class AbstractClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenClassHasTestInitializeAndThenTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class [|TestClass|]
            {
                [TestInitialize]
                public void Initialize()
                {

                }

                [TestMethod]
                public void TestMethod1()
                {

                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestClass
            {
                [TestInitialize]
                public void Initialize()
                {

                }

                [TestMethod]
                public void TestMethod1()
                {

                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenStructWithTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public struct [|TestStruct|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestStruct
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenStructWithoutTestMethod_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public struct TestStruct
            {
                public void RegularMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenRecordStructWithTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public record struct [|TestRecordStruct|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public record TestRecordStruct
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenRecordClassWithTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public record class [|TestRecordClass|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public record class TestRecordClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenRecordWithTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public record [|TestRecord|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public record TestRecord
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenReadonlyRecordStructWithTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public readonly record struct [|TestRecordStruct|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public record TestRecordStruct
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenClassWithoutTestAttribute_HasDataTestMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class [|MyTestClass|]
            {
                [DataTestMethod]
                [DataRow(1)]
                public void TestMethod1(int value) {}
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataTestMethod]
                [DataRow(1)]
                public void TestMethod1(int value) {}
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode, useMSTestV4: true);
    }

    [TestMethod]
    public async Task WhenClassWithoutTestAttribute_InheritsDataTestMethodFromAbstractBase_Diagnostic()
    {
        // Abstract base is exempt from the diagnostic; derived non-test class
        // that inherits [DataTestMethod] via the inheritance walk should fire.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class AbstractBase
            {
                [DataTestMethod]
                [DataRow(1)]
                public void TestMethod1(int value) {}
            }

            public class [|MyTestClass|] : AbstractBase
            {
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class AbstractBase
            {
                [DataTestMethod]
                [DataRow(1)]
                public void TestMethod1(int value) {}
            }

            [TestClass]
            public class MyTestClass : AbstractBase
            {
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode, useMSTestV4: true);
    }

    [TestMethod]
    [DataRow("class", "class", "AddTestClassFixer_MSTEST0030")]
    [DataRow("struct", "class", "AddTestClassFixer_ChangeStructToClass_MSTEST0030")]
    [DataRow("record struct", "record", "AddTestClassFixer_ChangeRecordStructToClass_MSTEST0030")]
    public async Task WhenTypeContainsTestMethod_CodeFixIsRegisteredWithKindSpecificEquivalenceKey(string declaredKind, string fixedKind, string equivalenceKey)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public {{declaredKind}} [|MyTestType|]
            {
                [TestMethod]
                public void TestMethod1() {}
            }
            """;

        string fixedCode = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public {{fixedKind}} MyTestType
            {
                [TestMethod]
                public void TestMethod1() {}
            }
            """;

        await new VerifyCS.Test
        {
            TestCode = code,
            FixedCode = fixedCode,
            CodeActionEquivalenceKey = equivalenceKey,
        }.RunAsync();
    }

    [DataRow("readonly struct")]
    [DataRow("ref struct")]
    [DataRow("readonly ref struct")]
    [TestMethod]
    public async Task WhenStructWithStructOnlyModifiersHasTestMethod_FixDropsModifiersInvalidOnClass(string structKeywords)
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13266.
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public {{structKeywords}} [|TestStruct|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class TestStruct
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    [DataRow("readonly", "partial ")]
    [DataRow("readonly ref", "")]
    public async Task WhenStructModifiersAreConditional_FixPreservesDirectivesAndComments(string modifiers, string retained)
    {
        string code = $$"""
            #define FLAG
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public
            #if FLAG
            {{modifiers}} // Keep this comment.
            #endif
            {{retained}}struct MyTests
            {
                [TestMethod]
                public void Test() { }
            }
            """;

        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, code);
        Diagnostic diagnostic = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            document, new TypeContainingTestMethodShouldBeATestClassAnalyzer()));
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostic, new AddTestClassFixer()));
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, action);

        // Reparse the text to catch unbalanced directives in the generated source.
        await VerifyCS.VerifyAnalyzerAsync((await changed.GetTextAsync()).ToString());
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, $$"""
            #define FLAG
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public
            #if FLAG
            // Keep this comment.
            #endif
            {{retained}}class MyTests
            {
                [TestMethod]
                public void Test() { }
            }
            """);
    }

    [TestMethod]
    public async Task WhenIndentedStructWithConditionalReadonlyModifierAndSymbolDefined_FixKeepsIndentationAndDirectives()
    {
        string code = """
            #define FLAG
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace MyNamespace
            {
                public
            #if FLAG
                readonly
            #endif
                partial struct [|TestStruct|]
                {
                    [TestMethod]
                    public void TestMethod1()
                    {
                    }
                }
            }
            """;

        string fixedCode = """
            #define FLAG
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace MyNamespace
            {
                [TestClass]
                public
            #if FLAG
            #endif
                partial class TestStruct
                {
                    [TestMethod]
                    public void TestMethod1()
                    {
                    }
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenIndentedStructWithConditionalReadonlyModifierAndSymbolNotDefined_FixKeepsIndentationAndDirectives()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace MyNamespace
            {
                public
            #if FLAG
                readonly
            #endif
                partial struct [|TestStruct|]
                {
                    [TestMethod]
                    public void TestMethod1()
                    {
                    }
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace MyNamespace
            {
                [TestClass]
                public
            #if FLAG
                readonly
            #endif
                partial class TestStruct
                {
                    [TestMethod]
                    public void TestMethod1()
                    {
                    }
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenStructStartsWithConditionalReadonlyModifier_FixKeepsDirectivesBalanced()
    {
        string code = """
            #define FLAG
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            #if FLAG
            readonly
            #endif
            public struct [|TestStruct|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            #define FLAG
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            #if FLAG
            [TestClass]
            #endif
            public class TestStruct
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenStructOnlyModifierHasLeadingComment_FixKeepsComment()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public
            // keep
            readonly struct [|TestStruct|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public
            // keep
            class TestStruct
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenStructHasLeadingCommentAndModifier_FixDoesNotDuplicateComment()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            // leading comment
            public struct [|TestStruct|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            // leading comment
            [TestClass]
            public class TestStruct
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenStructKeywordIsPrecededByDirective_FixKeepsDirectivesBalanced()
    {
        string code = """
            #define FLAG
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            #if FLAG
            public
            #endif
            struct [|TestStruct|]
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        string fixedCode = """
            #define FLAG
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            #if FLAG
            [TestClass]
            public
            #endif
            class TestStruct
            {
                [TestMethod]
                public void TestMethod1()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenStructModifierHasTrailingComment_FixKeepsCommentWithoutExtraSpaces()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace MyNamespace
            {
                public readonly /* keep */ partial struct [|TestStruct|]
                {
                    [TestMethod]
                    public void TestMethod1()
                    {
                    }
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace MyNamespace
            {
                [TestClass]
                public /* keep */ partial class TestStruct
                {
                    [TestMethod]
                    public void TestMethod1()
                    {
                    }
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenStructModifiersAreOnSeparateLines_FixDoesNotStackIndentation()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace MyNamespace
            {
                public
                readonly
                partial struct [|TestStruct|]
                {
                    [TestMethod]
                    public void TestMethod1()
                    {
                    }
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace MyNamespace
            {
                [TestClass]
                public
                partial class TestStruct
                {
                    [TestMethod]
                    public void TestMethod1()
                    {
                    }
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }
}
