// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    Microsoft.CodeAnalysis.Testing.EmptyDiagnosticAnalyzer,
    MSTest.Analyzers.UseExecuteAsyncOverrideFixer>;

namespace MSTest.Analyzers.UnitTests;

[TestClass]
public sealed class UseExecuteAsyncOverrideFixerTests
{
    [TestMethod]
    public async Task NamespaceQualifiedSignature_IsRecognizedAndProducesACompilableAsyncOverride()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class CustomAttribute : TestMethodAttribute
            {
                public override Microsoft.VisualStudio.TestTools.UnitTesting.TestResult[] {|CS0115:Execute|}(Microsoft.VisualStudio.TestTools.UnitTesting.ITestMethod testMethod)
                    => new TestResult[0];
            }
            """;
        const string expected = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class CustomAttribute : TestMethodAttribute
            {
                public override Task<TestResult[]> ExecuteAsync(Microsoft.VisualStudio.TestTools.UnitTesting.ITestMethod testMethod)
                    => Task.FromResult(new TestResult[0]);
            }
            """;
        await VerifyCS.VerifyCodeFixAsync(source, expected);
    }

    [TestMethod]
    public async Task AliasQualifiedSignature_TransformsOuterReturnButPreservesAllNestedDelegateReturns()
    {
        const string source = """
            using System;
            using M = Microsoft.VisualStudio.TestTools.UnitTesting;
            public class CustomAttribute : M::TestMethodAttribute
            {
                public override M::TestResult[] {|CS0115:Execute|}(M::ITestMethod testMethod)
                {
                    Func<int, M::TestResult[]> simple = value => { return new M::TestResult[0]; };
                    Func<M::TestResult[]> parenthesized = () => { return new M::TestResult[0]; };
                    Func<M::TestResult[]> anonymous = delegate { return new M::TestResult[0]; };
                    return simple(17);
                }
            }
            """;
        const string expected = """
            using System;
            using System.Threading.Tasks;
            using M = Microsoft.VisualStudio.TestTools.UnitTesting;
            public class CustomAttribute : M::TestMethodAttribute
            {
                public override Task<M::TestResult[]> ExecuteAsync(M::ITestMethod testMethod)
                {
                    Func<int, M::TestResult[]> simple = value => { return new M::TestResult[0]; };
                    Func<M::TestResult[]> parenthesized = () => { return new M::TestResult[0]; };
                    Func<M::TestResult[]> anonymous = delegate { return new M::TestResult[0]; };
                    return Task.FromResult(simple(17));
                }
            }
            """;
        await VerifyCS.VerifyCodeFixAsync(source, expected);
    }

    [TestMethod]
    public async Task FixExecuteOverrideWithBlockBody_ShouldTransformToExecuteAsync()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override TestResult[] {|CS0115:Execute|}(ITestMethod testMethod)
                {
                    return localFunction();

                    TestResult[] localFunction()
                    {
                        return new TestResult[] { };
                    }
                }
            }
            """;

        string fixedCode = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
                {
                    return Task.FromResult(localFunction());

                    TestResult[] localFunction()
                    {
                        return new TestResult[] { };
                    }
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixExecuteOverrideWithExpressionBody_ShouldTransformToExecuteAsync()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override TestResult[] {|CS0115:Execute|}(ITestMethod testMethod)
                    => new TestResult[] { };
            }
            """;

        string fixedCode = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
                    => Task.FromResult(new TestResult[] { });
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixExecuteOverrideWithMultipleReturns_ShouldTransformAllReturns()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override TestResult[] {|CS0115:Execute|}(ITestMethod testMethod)
                {
                    if (testMethod == null)
                    {
                        return new TestResult[] { };
                    }

                    return new TestResult[] { };
                }
            }
            """;

        string fixedCode = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
                {
                    if (testMethod == null)
                    {
                        return Task.FromResult(new TestResult[] { });
                    }

                    return Task.FromResult(new TestResult[] { });
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task NonExecuteMethod_ShouldNotOfferCodeFix()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override TestResult[] {|CS0115:SomeOtherMethod|}(ITestMethod testMethod)
                {
                    return new TestResult[] { };
                }
            }
            """;

        // Should not offer a code fix since it's not an Execute method
        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task ExecuteMethodWithWrongSignature_ShouldNotOfferCodeFix()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override int {|CS0115:Execute|}(ITestMethod testMethod)
                {
                    return 0;
                }
            }
            """;

        // Should not offer a code fix since return type is not TestResult[]
        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task FixExecuteOverrideWithMultiLineExpression_PreservesIndentation()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override TestResult[] {|CS0115:Execute|}(ITestMethod testMethod)
                {
                    return CreateResults(
                        1,
                        2,
                        3);
                }

                private TestResult[] CreateResults(int a, int b, int c) => new TestResult[] { };
            }
            """;

        string fixedCode = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
                {
                    return Task.FromResult(CreateResults(
                        1,
                        2,
                        3));
                }

                private TestResult[] CreateResults(int a, int b, int c) => new TestResult[] { };
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task ExecuteMethodWithoutPublicModifier_ShouldNotOfferCodeFix()
    {
        // The fixer requires a public modifier; a protected override Execute should not be transformed.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                protected override TestResult[] {|CS0115:Execute|}(ITestMethod testMethod)
                {
                    return new TestResult[] { };
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task ExecuteMethodWithZeroParameters_ShouldNotOfferCodeFix()
    {
        // The fixer requires exactly one parameter; Execute with no parameters should not be transformed.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override TestResult[] {|CS0115:Execute|}()
                {
                    return new TestResult[] { };
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task ExecuteMethodWithWrongParameterType_ShouldNotOfferCodeFix()
    {
        // The fixer requires an ITestMethod parameter; a different parameter type should not be transformed.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class C : TestMethodAttribute
            {
                public override TestResult[] {|CS0115:Execute|}(int testMethod)
                {
                    return new TestResult[] { };
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [DataRow("=> null;", "=> Task.FromResult<TestResult[]>(null);", DisplayName = "ExpressionBodyNull")]
    [DataRow("=> default;", "=> Task.FromResult<TestResult[]>(default);", DisplayName = "ExpressionBodyDefault")]
    [DataRow("=> [];", "=> Task.FromResult<TestResult[]>([]);", DisplayName = "ExpressionBodyCollectionExpression")]
    [DataRow("{ return null; }", "{ return Task.FromResult<TestResult[]>(null); }", DisplayName = "BlockBodyNull")]
    [DataRow("{ return default; }", "{ return Task.FromResult<TestResult[]>(default); }", DisplayName = "BlockBodyDefault")]
    [DataRow("=> throw new System.NotImplementedException();", "=> throw new System.NotImplementedException();", DisplayName = "ExpressionBodyThrow")]
    [TestMethod]
    public async Task ReturnedExpressionWithoutNaturalType_ProducesCompilableAsyncOverride(string body, string fixedBody)
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13267.
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyAttribute : TestMethodAttribute
            {
                public override TestResult[] {|CS0115:Execute|}(ITestMethod testMethod) {{body}}
            }
            """;

        string fixedCode = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyAttribute : TestMethodAttribute
            {
                public override Task<TestResult[]> ExecuteAsync(ITestMethod testMethod) {{fixedBody}}
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }
}
