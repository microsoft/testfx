// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.TestMethodAttributeShouldPropagateSourceInformationAnalyzer,
    MSTest.Analyzers.TestMethodAttributeShouldPropagateSourceInformationFixer>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class TestMethodAttributeShouldPropagateSourceInformationAnalyzerTests
{
    [TestMethod]
    public async Task WhenConstructorsChain_FixAllForwardsCallerInfoToUpdatedTarget()
    {
        string code = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|](int value) : base() { }
                public [|MyTestMethodAttribute|]() : this(42) { }
            }
            """;

        string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute(int value, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : this(42, callerFilePath, callerLineNumber) { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenBaseConstructorIsFixed_FixAllForwardsCallerInfoFromOrdinaryAndPrimaryConstructors()
    {
        string code = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                public [|BaseAttribute|](int id) : base() { }
            }

            public class DerivedAttribute : BaseAttribute
            {
                public [|DerivedAttribute|]() : base(42) { }
            }

            public class [|PrimaryAttribute|](int value) : BaseAttribute(value);
            """;

        string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute(int id, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(42, callerFilePath, callerLineNumber) { }
            }

            public class PrimaryAttribute(int value, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : BaseAttribute(value, callerFilePath, callerLineNumber);
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenDelegatedConstructorIsNotFixed_FixPreservesThisArguments()
    {
        string code = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|]() : this(42) { }
            #pragma warning disable MSTEST0057
                private MyTestMethodAttribute(int value) : base() { }
            }
            """;

        string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : this(42) { }
            #pragma warning disable MSTEST0057
                private MyTestMethodAttribute(int value) : base() { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    [DataRow(" : base()", DisplayName = "ExplicitParameterlessBaseCall")]
    [DataRow("", DisplayName = "ImplicitParameterlessBaseCall")]
    public async Task WhenBaseHasParameterlessConstructor_FixSelectsCallerInfoOverload(string initializer)
    {
        string code = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : IntermediateAttribute
            {
                public [|MyTestMethodAttribute|](){{initializer}} { }
            }

            #pragma warning disable MSTEST0057
            public class IntermediateAttribute : TestMethodAttribute
            {
                protected IntermediateAttribute() { }
                protected IntermediateAttribute([CallerFilePath] string path = "", [CallerLineNumber] int line = -1) : base(path, line) { }
            }
            """;

        string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : IntermediateAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }

            #pragma warning disable MSTEST0057
            public class IntermediateAttribute : TestMethodAttribute
            {
                protected IntermediateAttribute() { }
                protected IntermediateAttribute([CallerFilePath] string path = "", [CallerLineNumber] int line = -1) : base(path, line) { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    [DataRow("42", "42, callerFilePath, callerLineNumber")]
    [DataRow("id: 42", "id: 42, path: callerFilePath, line: callerLineNumber")]
    public async Task WhenBaseOverloadExtendsOriginalSignature_FixPreservesArgumentsAndForwardsCallerInfo(string arguments, string fixedArguments)
    {
        const string intermediate = """
            #pragma warning disable MSTEST0057
            public class IntermediateAttribute : TestMethodAttribute
            {
                protected IntermediateAttribute(int id) { }
                protected IntermediateAttribute(int id, [CallerFilePath] string path = "", [CallerLineNumber] int line = -1) : base(path, line) { }
                protected IntermediateAttribute(string name, [CallerFilePath] string path = "", [CallerLineNumber] int line = -1) : base(path, line) { }
            }
            """;
        string code = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : IntermediateAttribute
            {
                public [|MyTestMethodAttribute|]() : base({{arguments}}) { }
            }

            {{intermediate}}
            """;
        string fixedCode = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : IntermediateAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base({{fixedArguments}}) { }
            }

            {{intermediate}}
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenTestMethodAttribute_NoDiagnostic()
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
    public async Task WhenDataTestMethodAttribute_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [DataTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code, useMSTestV4: true);
    }

    [TestMethod]
    public async Task WhenSTATestMethodAttribute_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [STATestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeWithCallerInfoParameters_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeWithoutCallerInfoParameters_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|]()
                    : base()
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeWithOnlyCallerFilePath_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|]([CallerFilePath] string callerFilePath = "")
                    : base(callerFilePath)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenOnlyCallerFilePathAttributeIsWrittenWithFullName_CodeFixAddsOnlyCallerLineNumber()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|]([CallerFilePathAttribute] string callerFilePath = "")
                    : base(callerFilePath)
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute([CallerFilePathAttribute] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenOnlyCallerLineNumberAttributeIsWrittenWithFullName_CodeFixAddsOnlyCallerFilePath()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|]([CallerLineNumberAttribute] int callerLineNumber = -1)
                    : base(callerLineNumber: callerLineNumber)
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumberAttribute] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber: callerLineNumber)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenOneParameterHasBothCallerFilePathAndCallerLineNumber_Diagnostic()
    {
        // C# applies only CallerLineNumber when both attributes are on the same parameter (CS7082), so the file path is not propagated.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|]([CallerFilePath, CallerLineNumber] object caller = null)
                    : base(callerLineNumber: (int)caller)
                {
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeWithOnlyCallerLineNumber_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|]([CallerLineNumber] int callerLineNumber = -1)
                    : base(callerLineNumber: callerLineNumber)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber: callerLineNumber)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeWithMultipleConstructors_SomeValid_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|](string displayName)
                    : base()
                {
                }

                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|](string displayName, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }

                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeWithMultipleConstructors_NoneValid_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|](string displayName, int i)
                    : base()
                {
                }

                public [|MyTestMethodAttribute|]([CallerFilePath] string callerFilePath = "")
                    : base(callerFilePath)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|](string displayName, int i, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }

                public [|MyTestMethodAttribute|]([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenAbstractDerivedTestMethodAttribute_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class [|MyTestMethodAttribute|] : TestMethodAttribute
            {
            }
            """;

        string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenNonPublicConstructor_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                private [|MyTestMethodAttribute|]()
                    : base()
                {
                }
            }
            """;

        string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                private MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenNonTestMethodAttributeDerivedClass_NoDiagnostic()
    {
        string code = """
            using System;

            public class MyAttribute : Attribute
            {
                public MyAttribute()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenClassDoesNotInheritFromTestMethodAttribute_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyCustomClass
            {
                public MyCustomClass()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDeeplyDerivedTestMethodAttribute_WithCallerInfo_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class BaseTestMethodAttribute : TestMethodAttribute
            {
                public BaseTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }

            public class DerivedTestMethodAttribute : BaseTestMethodAttribute
            {
                public DerivedTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeWithStaticConstructor_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                static MyTestMethodAttribute()
                {
                }

                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeWithStaticField_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;
            using System.Runtime.CompilerServices;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                static DateTimeOffset s_field = new();

                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeWithStaticConstructorAndMissingCallerInfo_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class SomeTestMethodAttribute : TestMethodAttribute
            {
                static SomeTestMethodAttribute()
                {
                }

                public [|SomeTestMethodAttribute|]()
                    : base()
                {
                }
            }
            """;

        string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class SomeTestMethodAttribute : TestMethodAttribute
            {
                static SomeTestMethodAttribute()
                {
                }

                public SomeTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber)
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    [DataRow("", "", DisplayName = "PartialPrimaryWithoutBaseList")]
    [DataRow(" : IDisposable", ", IDisposable", DisplayName = "PartialPrimaryWithInterface")]
    public async Task WhenBaseClassIsOnAnotherPartialDeclaration_FixAddsBaseInitializer(string baseList, string interfaces)
    {
        string code = $$"""
            using System;
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public partial class [|MyTestMethodAttribute|](){{baseList}}
            {
                public void Dispose() { }
            }

            public partial class MyTestMethodAttribute : TestMethodAttribute;
            """;
        string fixedCode = $$"""
            using System;
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public partial class MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : TestMethodAttribute(callerFilePath, callerLineNumber){{interfaces}}
            {
                public void Dispose() { }
            }

            public partial class MyTestMethodAttribute : TestMethodAttribute;
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [DataRow("TestMethodAttribute", DisplayName = "BaseTypeWithoutArgumentList")]
    [DataRow("TestMethodAttribute()", DisplayName = "BaseTypeWithEmptyArgumentList")]
    [TestMethod]
    public async Task WhenDerivedTestMethodAttributeHasPrimaryConstructor_FixUpdatesPrimaryConstructor(string baseType)
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13268: adding a second constructor
        // next to a primary constructor does not compile (CS8862).
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class [|MyTestMethodAttribute|]() : {{baseType}};

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : TestMethodAttribute(callerFilePath, callerLineNumber);

            [TestClass]
            public class MyTestClass
            {
                [MyTestMethod]
                public void MyTestMethod()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [DataRow(
        "base(callerFilePath: \"x\", callerLineNumber: 1)",
        "base(callerFilePath: callerFilePath, callerLineNumber: callerLineNumber)",
        DisplayName = "NamedArgumentsInDeclarationOrder")]
    [DataRow(
        "base(callerLineNumber: 1, callerFilePath: \"x\")",
        "base(callerLineNumber: callerLineNumber, callerFilePath: callerFilePath)",
        DisplayName = "NamedArgumentsInReverseOrder")]
    [TestMethod]
    public async Task WhenBaseInitializerPassesNamedCallerInfoArguments_FixPropagatesNewParametersThroughThem(string initializer, string fixedInitializer)
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13268: appending positional arguments
        // after named arguments that already bind the caller info parameters does not compile (CS1729, CS1738).
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public [|MyTestMethodAttribute|]()
                    : {{initializer}}
                {
                }
            }
            """;

        string fixedCode = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestMethodAttribute : TestMethodAttribute
            {
                public MyTestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : {{fixedInitializer}}
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenBaseCallerInfoParametersAreKeywords_FixEscapesNamedArguments()
    {
        string code = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseTestMethodAttribute : TestMethodAttribute
            {
                public BaseTestMethodAttribute(int id, [CallerFilePath] string @event = "", [CallerLineNumber] int @class = -1)
                    : base(@event, @class) { }
            }

            public class MyTestMethodAttribute : BaseTestMethodAttribute
            {
                public MyTestMethodAttribute() : base(id: 42) { }
            }
            """;

        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, code);
        Diagnostic diagnostic = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            document, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer()));
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(
            document, diagnostic, new TestMethodAttributeShouldPropagateSourceInformationFixer()));
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, action);

        // Reparse the generated text: factory-created identifiers can hide syntax errors in the original tree.
        string fixedCode = (await changed.GetTextAsync()).ToString();
        await VerifyCS.VerifyAnalyzerAsync(fixedCode);
        Assert.Contains("base(id: 42, @event: callerFilePath, @class: callerLineNumber)", fixedCode);
    }
}
