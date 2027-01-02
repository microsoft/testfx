// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis.CSharp;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.TestContextShouldBeValidAnalyzer,
    MSTest.Analyzers.TestContextShouldBeValidFixer>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class TestContextShouldBeValidAnalyzerTests
{
    [TestMethod]
    public async Task ThrowingReadOnlyGetter_IsNotMistakenForAnAssignedContext()
    {
        const string source = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            [TestClass]
            public class Tests
            {
                public TestContext {|#0:TestContext|} => throw new System.NotSupportedException();
            }
            """;
        await VerifyCS.VerifyAnalyzerAsync(source, VerifyCS.Diagnostic().WithLocation(0));
    }

    [DataRow("TestContext", "private")]
    [DataRow("TestContext", "public")]
    [DataRow("TestContext", "internal")]
    [DataRow("TestContext", "protected")]
    [DataRow("testcontext", "private")]
    [DataRow("testcontext", "public")]
    [DataRow("testcontext", "internal")]
    [DataRow("testcontext", "protected")]
    [DataRow("TESTCONTEXT", "private")]
    [DataRow("TESTCONTEXT", "public")]
    [DataRow("TESTCONTEXT", "internal")]
    [DataRow("TESTCONTEXT", "protected")]
    [DataRow("TeStCoNtExT", "private")]
    [DataRow("TeStCoNtExT", "public")]
    [DataRow("TeStCoNtExT", "internal")]
    [DataRow("TeStCoNtExT", "protected")]
    [TestMethod]
    public async Task WhenTestContextCaseInsensitiveIsField_NoDiagnostic(string fieldName, string accessibility)
    {
        // MSTEST0005 only validates the TestContext property layout. Fields of type TestContext
        // are intentionally not flagged, because doing so produced too many false positives
        // (see https://github.com/microsoft/testfx/issues/4590). The static-field case is
        // covered by MSTEST0024 (DoNotStoreStaticTestContext).
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                {{accessibility}} TestContext {{fieldName}};
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [DataRow("_testContext")]
    [DataRow("s_testContext")]
    [DataRow("testContext")]
    [TestMethod]
    public async Task WhenStaticFieldOfTypeTestContextAssignedInClassInitialize_NoDiagnostic(string fieldName)
    {
        // Regression test for https://github.com/microsoft/testfx/issues/4590:
        // a static field of type TestContext that is assigned in a [ClassInitialize] method
        // must not trigger MSTEST0005. MSTEST0024 already covers the "do not store TestContext
        // in a static member" guidance.
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private static TestContext {{fieldName}};

                [ClassInitialize]
                public static void ClassInitialize(TestContext context) =>
                    {{fieldName}} = context;

                [TestMethod]
                public void TestMethod1() { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenStaticFieldOfTypeTestContextIsNeverAssigned_NoDiagnostic()
    {
        // Documents the deliberate behavior change tied to https://github.com/microsoft/testfx/issues/4590:
        // MSTEST0005 no longer reports on fields of type TestContext, including unassigned static fields.
        // Such a field is also not reported by MSTEST0024 (which only fires on assignment), so this is
        // an accepted trade-off in favor of removing the false positives that previously bothered users.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private static TestContext _context;

                [TestMethod]
                public void TestMethod1() { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextIsInPrimaryConstructor_NoDiagnostic()
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public sealed class Test1(TestContext testContext)
            {
                [TestMethod]
                public void TestMethod1()
                {
                    testContext.CancellationTokenSource.Cancel();
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextPrimaryConstructorParameterAssignedToField_NoDiagnostic()
    {
        // Regression test for https://github.com/microsoft/testfx/issues/8984:
        // capturing a TestContext primary-constructor parameter in a readonly field
        // must not trigger MSTEST0005. Fields of type TestContext are not validated
        // by MSTEST0005 (see WhenTestContextCaseInsensitiveIsField_NoDiagnostic), so
        // this pattern is allowed regardless of whether the constructor is primary or not.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTest(TestContext testContext)
            {
                private readonly TestContext _testContext = testContext;

                [TestMethod]
                public void TestMethod1()
                {
                    _testContext.CancellationTokenSource.Cancel();
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [DataRow("TestContext", "private")]
    [DataRow("TestContext", "internal")]
    [DataRow("testcontext", "private")]
    [DataRow("testcontext", "internal")]
    [DataRow("TESTCONTEXT", "private")]
    [DataRow("TESTCONTEXT", "internal")]
    [DataRow("TeStCoNtExT", "private")]
    [DataRow("TeStCoNtExT", "internal")]
    [TestMethod]
    public async Task WhenTestContextPropertyIsPrivateOrInternal_Diagnostic(string propertyName, string accessibility)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                {{accessibility}} TestContext [|{{propertyName}}|] { get; set; }
            }
            """;
        string fixedCode =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }
            }
            """;
        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [DataRow("TestContext", "private")]
    [DataRow("TestContext", "internal")]
    [DataRow("testcontext", "private")]
    [DataRow("testcontext", "internal")]
    [DataRow("TESTCONTEXT", "private")]
    [DataRow("TESTCONTEXT", "internal")]
    [DataRow("TeStCoNtExT", "private")]
    [DataRow("TeStCoNtExT", "internal")]
    [TestMethod]
    public async Task WhenTestContextPropertyIsPrivateOrInternal_AssignedInConstructor_NoDiagnostic(string propertyName, string accessibility)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public MyTestClass(TestContext testContext)
                {
                    this.{{propertyName}} = testContext;
                }

                {{accessibility}} TestContext {|#0:{{propertyName}}|} { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [DataRow(true)]
    [DataRow(false)]
    [TestMethod]
    public async Task WhenTestContextPropertyIsValid_NoDiagnostic(bool discoverInternals)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            {{(discoverInternals ? "[assembly: DiscoverInternals]" : string.Empty)}}

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDiscoverInternalsTestContextPropertyIsPrivate_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [assembly: DiscoverInternals]

            [TestClass]
            public class MyTestClass
            {
                private TestContext [|TestContext|] { get; set; }
            }
            """;
        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [assembly: DiscoverInternals]

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task WhenDiscoverInternalsTestContextPropertyIsPrivate_AssignedInConstructor_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [assembly: DiscoverInternals]

            [TestClass]
            public class MyTestClass
            {
                public MyTestClass(TestContext testContext)
                {
                    TestContext = testContext;
                }

                private TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDiscoverInternalsTestContextPropertyIsInternal_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [assembly: DiscoverInternals]

            [TestClass]
            public class MyTestClass
            {
                internal TestContext [|TestContext|] { get; set; }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [assembly: DiscoverInternals]

            [TestClass]
            public class MyTestClass
            {
                public TestContext [|TestContext|] { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenDiscoverInternalsTestContextPropertyIsInternal_AssignedInConstructor_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [assembly: DiscoverInternals]

            [TestClass]
            public class MyTestClass
            {
                public MyTestClass(TestContext testContext)
                {
                    TestContext = testContext;
                }

                internal TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextPropertyIsStatic_Diagnostic()
    {
        string code =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public static TestContext [|TestContext|] { get; set; }
            }
            """;
        string fixedCode =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task WhenTestContextPropertyIsReadonly_Diagnostic()
    {
        string code =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext [|TestContext|] { get; }
            }
            """;
        string fixedCode =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task WhenTestContextPropertyWithAccessorBodiesIsInternal_FixPreservesExistingAccessors()
    {
        string code =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;

                internal TestContext [|TestContext|] { get => _testContext; set => _testContext = value; }
            }
            """;
        string fixedCode =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;

                public TestContext TestContext { get => _testContext; set => _testContext = value; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task WhenTestContextPropertyIsNotCasedCorrectly_Diagnostic()
    {
        string code =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext [|testContext|] { get; set; }
            }
            """;
        string fixedCode =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task WhenTestContextPropertyIsReadonly_AssignedInConstructor_NoDiagnostic()
    {
        string code =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public MyTestClass(TestContext testContext)
                {
                    TestContext = testContext;
                }
                public TestContext TestContext { get; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextPropertyIsReadonly_AssignedInConstructorViaField_NoDiagnostic()
    {
        string code =
            """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private readonly TestContext _testContext;
                public MyTestClass(TestContext testContext)
                {
                    _testContext = testContext;
                }
                public TestContext TestContext => _testContext;
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [DataRow("TestContext", "private")]
    [DataRow("TestContext", "public")]
    [DataRow("TestContext", "internal")]
    [DataRow("TestContext", "protected")]
    [DataRow("testcontext", "private")]
    [DataRow("testcontext", "public")]
    [DataRow("testcontext", "internal")]
    [DataRow("testcontext", "protected")]
    [DataRow("TESTCONTEXT", "private")]
    [DataRow("TESTCONTEXT", "public")]
    [DataRow("TESTCONTEXT", "internal")]
    [DataRow("TESTCONTEXT", "protected")]
    [DataRow("TeStCoNtExT", "private")]
    [DataRow("TeStCoNtExT", "public")]
    [DataRow("TeStCoNtExT", "internal")]
    [DataRow("TeStCoNtExT", "protected")]
    [TestMethod]
    public async Task WhenTestContextIsFieldNotOnTestClass_NoDiagnostic(string fieldName, string accessibility)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestClass
            {
                {{accessibility}} TestContext {{fieldName}};
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextAssignedInConstructorWithNullCheck_NoDiagnostic()
    {
        string code = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private readonly TestContext _testContext;
                
                public MyTestClass(TestContext testContext)
                {
                    _testContext = testContext ?? throw new ArgumentNullException(nameof(testContext));
                }
                
                public TestContext TestContext => _testContext;
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextPropertyAssignedInConstructorWithNullCheck_NoDiagnostic()
    {
        string code = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public MyTestClass(TestContext testContext)
                {
                    TestContext = testContext ?? throw new ArgumentNullException(nameof(testContext));
                }
                
                public TestContext TestContext { get; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [DataRow("private")]
    [DataRow("protected")]
    [DataRow("internal")]
    [TestMethod]
    public async Task WhenTestContextPropertyHasNonPublicSetter_NoDiagnostic(string setterAccessibility)
    {
        // A public TestContext property named exactly "TestContext" with a non-public setter
        // satisfies IsTestContextPropertyAutomaticallyAssigned (SetMethod is not null, regardless
        // of the setter's accessibility), so the runtime can still inject the value via reflection
        // and no diagnostic should be reported.
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; {{setterAccessibility}} set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenInvalidTestContextPropertyIsOnNonTestClass_NoDiagnostic()
    {
        // The analyzer only validates TestContext properties inside [TestClass]-attributed types.
        // A class without [TestClass] must never be flagged, even if its TestContext property
        // layout would be invalid inside a test class.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyClass
            {
                public TestContext TestContext { get; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextAssignedOnlyInMultiParamConstructor_Diagnostic()
    {
        // TryGetTestContextParameterIfValidConstructor requires the constructor to have
        // exactly ONE parameter of type TestContext. A constructor with extra parameters
        // is not recognised, so the assignment is invisible to the analyzer and the
        // property (which lacks an auto-setter) must be reported.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public MyTestClass(TestContext testContext, string name)
                {
                    TestContext = testContext;
                }

                public TestContext [|TestContext|] { get; }
            }
            """;
        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public MyTestClass(TestContext testContext, string name)
                {
                    TestContext = testContext;
                }

                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [DataRow(true, DisplayName = "ValidPropertyDeclaredFirst")]
    [DataRow(false, DisplayName = "InvalidPropertyDeclaredFirst")]
    [TestMethod]
    public async Task WhenValidAndInvalidTestContextPropertiesAreDeclared_InvalidOneIsReportedRegardlessOfOrder(bool validPropertyFirst)
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13280: a valid TestContext property
        // must not stop the analysis of the other TestContext-named properties of the class.
        const string validProperty = "public TestContext TestContext { get; set; }";
        const string invalidProperty = "public TestContext [|testContext|] => _tc;";
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTests
            {
                private TestContext _tc;

                {{(validPropertyFirst ? validProperty : invalidProperty)}}

                {{(validPropertyFirst ? invalidProperty : validProperty)}}

                [TestMethod]
                public void M() { }
            }
            """;

        // Renaming the invalid property would duplicate the existing TestContext property.
        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextIsPositionalRecordParameter_NoDiagnostic()
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13251: MSTest injects the TestContext
        // through the record's primary constructor, which assigns the positional property.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public record MyTests(TestContext testContext)
            {
                [TestMethod]
                public void M() { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextIsPositionalRecordParameterOfMultiParameterConstructor_DiagnosticWithoutCodeFix()
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13251: the diagnostic is reported on a
        // positional parameter, which is not a property declaration the code fix can rewrite.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public record MyTests(TestContext [|testContext|], int value)
            {
                [TestMethod]
                public void M() { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [DataRow("_testContext", "_testContext")]
    [DataRow("_testContext!", "_testContext")]
    [DataRow("(_testContext)", "_testContext")]
    [DataRow("this._testContext", "this._testContext")]
    [TestMethod]
    public async Task WhenTestContextPropertyIsExpressionBodiedOverField_FixAddsSetterAssigningField(string expression, string assignedField)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext [|testContext|] => {{expression}}; // Comment
            }
            """;

        string fixedCode = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext TestContext
                {
                    get
                    {
                        return {{expression}};
                    }

                    set
                    {
                        {{assignedField}} = value;
                    }
                } // Comment
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenTestContextPropertyIsExpressionBodiedOverNullableField_FixAddsSetterAssigningField()
    {
        string code = """
            #nullable enable
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext? _testContext;
                public TestContext [|testContext|] => _testContext!;
            }
            """;

        string fixedCode = """
            #nullable enable
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext? _testContext;
                public TestContext TestContext
                {
                    get
                    {
                        return _testContext!;
                    }

                    set
                    {
                        _testContext = value;
                    }
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenExpressionBodyHasComments_FixKeepsCommentsInGetter()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext [|testContext|] => /* before */ _testContext /* after */; // Comment
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext TestContext
                {
                    get
                    {
                        /* before */
                        return _testContext; /* after */
                    }

                    set
                    {
                        _testContext = value;
                    }
                } // Comment
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenExpressionBodyHasSingleLineComments_FixKeepsCommentsInGetter()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext [|testContext|] => // supplied by the runner
                    // before each test
                    _testContext // keep this field
                    ; // Comment
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext TestContext
                {
                    get
                    {
                        // supplied by the runner
                        // before each test
                        return _testContext; // keep this field
                    }

                    set
                    {
                        _testContext = value;
                    }
                } // Comment
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenExpressionBodyHasCommentInsideMemberAccess_FixKeepsCommentOnlyInGetter()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext [|testContext|] => this./* runner-backed */_testContext;
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext TestContext
                {
                    get
                    {
                        return this./* runner-backed */_testContext;
                    }

                    set
                    {
                        this._testContext = value;
                    }
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenExpressionBodyContainsConditionalDirectives_NoCodeFix()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                private TestContext _otherTestContext;
                public TestContext [|testContext|] =>
            #if SOME_SYMBOL
                    _otherTestContext;
            #else
                    _testContext;
            #endif
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenExpressionBodyContainsPragmaDirective_NoCodeFix()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext [|testContext|] =>
            #pragma warning disable CS0649
                    _testContext;
            #pragma warning restore CS0649
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenTestContextPropertyIsExpressionBodiedInCSharp6_FixCompiles()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext [|testContext|] => _testContext;
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private TestContext _testContext;
                public TestContext TestContext
                {
                    get
                    {
                        return _testContext;
                    }

                    set
                    {
                        _testContext = value;
                    }
                }
            }
            """;

        var test = new VerifyCS.Test
        {
            TestCode = code,
            FixedCode = fixedCode,
        };
        test.SolutionTransforms.Add((solution, projectId) =>
        {
            var options = (CSharpParseOptions)solution.GetProject(projectId)!.ParseOptions!;
            return solution.WithProjectParseOptions(projectId, options.WithLanguageVersion(LanguageVersion.CSharp6));
        });

        await test.RunAsync();
    }

    [DataRow("public abstract TestContext TestContext { get; }", "public override TestContext [|TestContext|] => _testContext;")]
    [DataRow("public abstract TestContext TestContext { get; }", "public override TestContext [|TestContext|] { get; }")]
    [DataRow("public virtual TestContext TestContext { get; protected set; }", "public override TestContext [|TestContext|] => _testContext;")]
    [TestMethod]
    public async Task WhenOverriddenPropertyHasNoPublicSetter_NoCodeFix(string baseProperty, string property)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class MyTestBase
            {
                {{baseProperty}}
            }

            [TestClass]
            public class MyTestClass : MyTestBase
            {
                private TestContext _testContext;
                {{property}}
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenOverriddenPropertyHasPublicSetter_FixAddsSetterAssigningField()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestBase
            {
                public virtual TestContext TestContext { get; set; }
            }

            public class MyIntermediateTestBase : MyTestBase
            {
                public override TestContext TestContext => null;
            }

            [TestClass]
            public class MyTestClass : MyIntermediateTestBase
            {
                private TestContext _testContext;
                public override TestContext [|TestContext|] => _testContext;
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestBase
            {
                public virtual TestContext TestContext { get; set; }
            }

            public class MyIntermediateTestBase : MyTestBase
            {
                public override TestContext TestContext => null;
            }

            [TestClass]
            public class MyTestClass : MyIntermediateTestBase
            {
                private TestContext _testContext;
                public override TestContext TestContext
                {
                    get
                    {
                        return _testContext;
                    }

                    set
                    {
                        _testContext = value;
                    }
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [DataRow("private readonly TestContext _testContext;", "public TestContext [|testContext|] => _testContext;")]
    [DataRow("private static TestContext s_testContext;", "public TestContext [|testContext|] => s_testContext;")]
    [DataRow("private static TestContext s_testContext;", "public static TestContext [|TestContext|] => s_testContext;")]
    [DataRow("private object _testContext;", "public TestContext [|testContext|] => (TestContext)_testContext;")]
    [DataRow("private TestContext value;", "public TestContext [|testContext|] => value;")]
    [DataRow("private TestContext TestContext;", "public TestContext [|testContext|] => TestContext;")]
    [DataRow("private TestContext GetContext() => null;", "public TestContext [|testContext|] => GetContext();")]
    [DataRow("", "public TestContext [|TestContext|] => throw new System.NotSupportedException();")]
    [TestMethod]
    public async Task WhenTestContextPropertyIsExpressionBodiedWithoutAssignableField_NoCodeFix(string member, string property)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                {{member}}
                {{property}}
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }
}
