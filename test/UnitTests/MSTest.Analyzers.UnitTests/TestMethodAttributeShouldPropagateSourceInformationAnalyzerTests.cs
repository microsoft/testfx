// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CSharp.Syntax;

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
    public async Task WhenBaseCallerInfoParameterIsKeyword_FixEscapesNamedArgument()
    {
        const string code = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute(int other = 0, [CallerFilePath] string @class = "", [CallerLineNumber] int line = -1)
                    : base(@class, line) { }
            }

            public class CustomAttribute : BaseAttribute
            {
                public [|CustomAttribute|]() : base(other: 1) { }
            }
            """;
        const string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute(int other = 0, [CallerFilePath] string @class = "", [CallerLineNumber] int line = -1)
                    : base(@class, line) { }
            }

            public class CustomAttribute : BaseAttribute
            {
                public CustomAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(other: 1, @class: callerFilePath, line: callerLineNumber) { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    [DataRow(" : base()", DisplayName = "ExplicitBaseCall")]
    [DataRow("", DisplayName = "ImplicitBaseCall")]
    public async Task WhenBaseHasParameterlessAndCallerInfoOverloads_FixSelectsForwardingOverload(string initializer)
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
            #pragma warning disable MSTEST0057
                protected BaseAttribute() { }
            #pragma warning restore MSTEST0057
                protected BaseAttribute([CallerFilePath] string file = "", [CallerLineNumber] int line = -1)
                    : base(file, line) { }
                private BaseAttribute(int other = 0, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1)
                    : base(file, line) { }
                protected BaseAttribute(bool other, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1)
                    : base(file, line) { }
            }
            """;
        string code = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute : BaseAttribute
            {
                public [|CustomAttribute|](){{initializer}} { }
            }

            {{baseType}}
            """;
        string fixedCode = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute : BaseAttribute
            {
                public CustomAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }

            {{baseType}}
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    [DataRow("n", "n, callerFilePath, callerLineNumber", DisplayName = "PositionalBaseOverload")]
    [DataRow("n: n", "n: n, file: callerFilePath, line: callerLineNumber", DisplayName = "NamedBaseOverload")]
    [DataRow("n", "n, callerFilePath, callerLineNumber", true, DisplayName = "PrimaryConstructorBaseOverload")]
    public async Task WhenBaseHasMatchingCallerInfoOverload_FixPreservesArguments(string arguments, string fixedArguments, bool primaryConstructor = false)
    {
        const string parameters = """int n, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1""";
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
            #pragma warning disable MSTEST0057
                protected BaseAttribute(int n) { }
            #pragma warning restore MSTEST0057
                protected BaseAttribute(int n, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1)
                    : base(file, line) { }
                protected BaseAttribute(bool other, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1)
                    : base(file, line) { }
            }
            """;
        string derivedType = primaryConstructor
            ? $"public class [|CustomAttribute|](int n) : BaseAttribute({arguments});"
            : $"public class CustomAttribute : BaseAttribute {{ public [|CustomAttribute|](int n) : base({arguments}) {{ }} }}";
        string fixedDerivedType = primaryConstructor
            ? $"public class CustomAttribute({parameters}) : BaseAttribute({fixedArguments});"
            : $"public class CustomAttribute : BaseAttribute {{ public CustomAttribute({parameters}) : base({fixedArguments}) {{ }} }}";
        string code = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            {{derivedType}}

            {{baseType}}
            """;
        string fixedCode = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            {{fixedDerivedType}}

            {{baseType}}
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    [DataRow("[CallerFilePath] string callerFilePath = \"\"", "n, callerFilePath", "n, callerFilePath, callerLineNumber", DisplayName = "ForwardMissingLine")]
    [DataRow("[CallerFilePath] string callerFilePath = \"\"", "file: callerFilePath, n: n", "file: callerFilePath, n: n, line: callerLineNumber", DisplayName = "ForwardMissingLineAfterNamedFile")]
    [DataRow("[CallerLineNumber] int callerLineNumber = -1", "n, callerLineNumber", "n, callerFilePath, callerLineNumber", DisplayName = "ForwardMissingFileBeforeLine")]
    [DataRow("[CallerLineNumber] int callerLineNumber = -1", "n: n, callerLineNumber", "n: n, callerFilePath, callerLineNumber", DisplayName = "ForwardMissingFileAfterInPositionNamedArgument")]
    public async Task WhenBaseOverloadAddsOneCallerParameter_FixPreservesForwardedArgument(string parameter, string arguments, string fixedArguments)
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
            #pragma warning disable MSTEST0057
                protected BaseAttribute(int n, [CallerFilePath] string file = "") : base(file) { }
                protected BaseAttribute(int n, [CallerLineNumber] int line = -1) : base(callerLineNumber: line) { }
            #pragma warning restore MSTEST0057
                protected BaseAttribute(int n, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1)
                    : base(file, line) { }
            }
            """;
        string code = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute : BaseAttribute
            {
                public [|CustomAttribute|](int n, {{parameter}}) : base({{arguments}}) { }
            }

            {{baseType}}
            """;
        string fixedCode = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute : BaseAttribute
            {
                public CustomAttribute(int n, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base({{fixedArguments}}) { }
            }

            {{baseType}}
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenSecondaryConstructorCallsPrimaryConstructor_FixAllForwardsCallerInfo()
    {
        const string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class [|CustomAttribute|](int n) : TestMethodAttribute
            {
                public [|CustomAttribute|]() : this(0) { }
            }
            """;
        const string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute(int n, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : TestMethodAttribute(callerFilePath, callerLineNumber)
            {
                public CustomAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : this(0, callerFilePath, callerLineNumber) { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    [DataRow(" : base()", DisplayName = "ExplicitEditableBaseCall")]
    [DataRow("", DisplayName = "ImplicitEditableBaseCall")]
    public async Task WhenBaseConstructorAlsoNeedsCallerInfo_FixAllForwardsThroughBothTypes(string initializer)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                protected [|BaseAttribute|]() { }
            }

            public class DerivedAttribute : BaseAttribute
            {
                public [|DerivedAttribute|](){{initializer}} { }
            }
            """;
        const string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenBaseConstructorIsImplicit_FixAllForwardsToGeneratedConstructor()
    {
        const string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class [|BaseAttribute|] : TestMethodAttribute
            {
            }

            public class DerivedAttribute : BaseAttribute
            {
                public [|DerivedAttribute|]() : base() { }
            }
            """;
        const string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber)
                {
                }
            }

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenPrimaryConstructorCallsEditableBase_FixAllPreservesNamedArgument()
    {
        const string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                protected [|BaseAttribute|](int n) { }
            }

            public class [|DerivedAttribute|](int n) : BaseAttribute(n: n);
            """;
        const string fixedCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute(int n, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }

            public class DerivedAttribute(int n, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : BaseAttribute(n: n, callerFilePath: callerFilePath, callerLineNumber: callerLineNumber);
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenForwardingOverloadsAreAmbiguous_SingleFixLeavesBaseConstructorsUnchanged()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute() { }
                protected BaseAttribute([CallerFilePath] string file = "", [CallerLineNumber] int line = -1) : base(file, line) { }
                protected BaseAttribute(int id = 0, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1) : base(file, line) { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, string.Empty, string.Empty, ["BaseAttribute"]);
    }

    [TestMethod]
    [DataRow(false, "int", "n, file", DisplayName = "BetterConversionDivertsBaseCall")]
    [DataRow(true, "int", "n, file", DisplayName = "BetterConversionDivertsPrimaryBaseCall")]
    [DataRow(false, "bool", "n, file, callerLineNumber", DisplayName = "InapplicableOverloadAllowsForwarding")]
    public async Task WhenForwardingCanSelectAnotherOverload_SingleFixPreservesBaseBinding(bool primary, string otherType, string expectedArguments)
    {
        const string parameters = "int n, [CallerFilePath] string file = \"\"";
        string source = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute(object n, [CallerFilePath] string file = "") : base(file) { }
                protected BaseAttribute(object n, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1) : base(file, line) { }
                protected BaseAttribute({{otherType}} n, string file, int line) { }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document changed = await ApplyDerivedDiagnosticAsync(workspace, Fixture(parameters, "n, file"), initialDiagnosticCount: 3);

        SemanticModel model = (await changed.GetSemanticModelAsync())!;
        ClassDeclarationSyntax derived = (await model.SyntaxTree.GetRootAsync()).DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "DerivedAttribute");
        SyntaxNode initializer = Assert.ContainsSingle(derived.DescendantNodes().Where(node => node is ConstructorInitializerSyntax or PrimaryConstructorBaseTypeSyntax));
        IMethodSymbol selected = Assert.IsInstanceOfType<IMethodSymbol>(model.GetSymbolInfo(initializer).Symbol);
        Assert.AreEqual(SpecialType.System_Object, selected.Parameters[0].Type.SpecialType);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, Fixture(parameters + ", [CallerLineNumber] int callerLineNumber = -1", expectedArguments));

        string Fixture(string signature, string arguments)
        {
            string derivedType = primary
                ? $"public class DerivedAttribute({signature}) : BaseAttribute({arguments});"
                : $"public class DerivedAttribute : BaseAttribute {{ public DerivedAttribute({signature}) : base({arguments}) {{ }} }}";
            return $"""
                {source}

                {derivedType}
                """;
        }
    }

    [TestMethod]
    [DataRow("this", "int n, string file, int line", "n, callerFilePath: callerFilePath, callerLineNumber: callerLineNumber", DisplayName = "BetterConversionDivertsUpdatedThis")]
    [DataRow("base", "int n, string file, int line", "n, callerFilePath: callerFilePath, callerLineNumber: callerLineNumber", DisplayName = "BetterConversionDivertsUpdatedBase")]
    [DataRow("primary", "int n, string file, int line", "n, callerFilePath: callerFilePath, callerLineNumber: callerLineNumber", DisplayName = "BetterConversionDivertsUpdatedPrimaryBase")]
    [DataRow("base", "int n, string callerFilePath, int callerLineNumber", "n", DisplayName = "MatchingNamesPreventDisambiguation")]
    [DataRow("this", "bool n, string file, int line", "n, callerFilePath, callerLineNumber", DisplayName = "InapplicableOverloadKeepsPositionalThis")]
    public async Task WhenUpdatingOverloadedTarget_SingleFixPreservesConstructorBinding(string initializer, string competitor, string expectedArguments)
    {
        string caller = initializer switch
        {
            "this" => "public partial class BaseAttribute { public BaseAttribute(bool flag, int n) : this(n) { } }",
            "base" => "public class DerivedAttribute : BaseAttribute { public DerivedAttribute(bool flag, int n) : base(n) { } }",
            _ => "public class DerivedAttribute(bool flag, int n) : BaseAttribute(n);",
        };
        string source = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public partial class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute(object n) { }
                public BaseAttribute({{competitor}}) { }
            }
            {{caller}}
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(document, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer());
        Assert.HasCount(3, diagnostics);
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(
            document, diagnostics[2], new TestMethodAttributeShouldPropagateSourceInformationFixer()));
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, action);

        SemanticModel model = (await changed.GetSemanticModelAsync())!;
        AnalyzerContinuationTestHelpers.AssertCompilerErrors(model.Compilation);
        ClassDeclarationSyntax updated = (await model.SyntaxTree.GetRootAsync()).DescendantNodes().OfType<ClassDeclarationSyntax>().Last();
        ParameterListSyntax parameters = Assert.ContainsSingle(updated.DescendantNodes().OfType<ParameterListSyntax>());
        Assert.AreSequenceEqual(["flag", "n", "callerFilePath", "callerLineNumber"], parameters.Parameters.Select(p => p.Identifier.ValueText));
        ArgumentListSyntax arguments = Assert.ContainsSingle(updated.DescendantNodes().OfType<ArgumentListSyntax>());
        IMethodSymbol selected = Assert.IsInstanceOfType<IMethodSymbol>(model.GetSymbolInfo(arguments.Parent!).Symbol);
        Assert.AreEqual(SpecialType.System_Object, selected.Parameters[0].Type.SpecialType);
        Assert.HasCount(expectedArguments == "n" ? 1 : 3, selected.Parameters);
        Assert.AreEqual($"({expectedArguments})", arguments.ToString());
    }

    [TestMethod]
    [DataRow("public DerivedAttribute() { }", DisplayName = "ImplicitBaseCallWithBetterOverload")]
    [DataRow("", DisplayName = "SynthesizedBaseCallWithBetterOverload")]
    public async Task WhenShorterOverloadWouldWin_FixKeepsParameterlessBaseCall(string constructor)
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute() { }
                protected BaseAttribute([CallerFilePath] string file = "", [CallerLineNumber] int line = -1, int tag = 0) : base(file, line) { }
                protected BaseAttribute(string file, int line) { }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document changed = await ApplyDerivedDiagnosticAsync(workspace, $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            {{baseType}}

            public class DerivedAttribute : BaseAttribute { {{constructor}} }
            """, initialDiagnosticCount: 3);

        await AssertDerivedConstructorFixAsync(changed, baseType, string.Empty, ["BaseAttribute", "BaseAttribute"]);
    }

    [TestMethod]
    [DataRow("string callerFilePath = \"\"", "callerFilePath", DisplayName = "UnannotatedFilePath")]
    [DataRow("int @callerLineNumber = -1", "callerLineNumber: @callerLineNumber", DisplayName = "UnannotatedVerbatimLineNumber")]
    public async Task WhenBaseAlreadyUsesCallerParameterName_SingleFixLeavesBaseUnchanged(string parameter, string argument)
    {
        string baseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute({{parameter}}) : base({{argument}}) { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, string.Empty, string.Empty, ["BaseAttribute"]);
    }

    [TestMethod]
    [DataRow("string callerFilePath = \"\"; _ = callerFilePath;", DisplayName = "FilePathLocal")]
    [DataRow("int.TryParse(\"1\", out int @callerLineNumber);", DisplayName = "VerbatimLineNumberOutVariable")]
    public async Task WhenBaseDeclaresLocalWithCallerParameterName_SingleFixLeavesBaseUnchanged(string body)
    {
        string baseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute() { {{body}} }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, string.Empty, string.Empty, ["BaseAttribute"]);
    }

    [TestMethod]
    [DataRow("static class callerLineNumber { public const int Value = 42; }", "callerLineNumber.Value", DisplayName = "TypeQualifier")]
    [DataRow("namespace callerLineNumber { static class Source { public const int Value = 42; } }", "callerLineNumber.Source.Value", DisplayName = "NamespaceQualifier")]
    public async Task WhenCallerParameterWouldShadowQualifier_SingleFixLeavesBaseUnchanged(string declaration, string expression)
    {
        string baseType = $$"""
            {{declaration}}

            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute() { _ = {{expression}}; }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, string.Empty, string.Empty, ["BaseAttribute"]);
    }

    [TestMethod]
    public async Task WhenBaseAssignsCallerLineNumber_SingleFixPreservesFieldBinding()
    {
        const string baseCode = """
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                public int callerLineNumber;
                protected BaseAttribute() { callerLineNumber = 42; }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, $$"""
            {{baseCode}}

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute() : base() { }
            }
            """);
        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            document, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer());
        Assert.HasCount(2, diagnostics);
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(
            document, diagnostics[1], new TestMethodAttributeShouldPropagateSourceInformationFixer()));
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, action);

        SemanticModel model = (await changed.GetSemanticModelAsync())!;
        AssignmentExpressionSyntax assignment = Assert.ContainsSingle((await model.SyntaxTree.GetRootAsync()).DescendantNodes().OfType<AssignmentExpressionSyntax>());
        Assert.IsInstanceOfType<IFieldSymbol>(model.GetSymbolInfo(assignment.Left).Symbol);
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, $$"""
            {{baseCode}}

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base() { }
            }
            """);
    }

    [TestMethod]
    public async Task WhenBaseAssignsQualifiedField_SingleFixForwardsCallerInfo()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                public int callerLineNumber;
                protected BaseAttribute() { this.callerLineNumber = 42; }
            }
            """;
        const string fixedBaseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                public int callerLineNumber;
                protected BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber) { this.callerLineNumber = 42; }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, fixedBaseType, string.Empty, "callerFilePath, callerLineNumber");
    }

    [TestMethod]
    [DataRow("public int Observed { get; } = callerLineNumber;", false, DisplayName = "PrimaryPropertyInitializer")]
    [DataRow("public int Observed = callerLineNumber;", true, DisplayName = "PartialPrimaryFieldInitializer")]
    public async Task WhenPrimaryBaseInitializerUsesConstant_SingleFixPreservesBinding(string member, bool separatePart)
    {
        string baseType = $$"""
            public partial class BaseAttribute() : TestMethodAttribute
            {
                private const int callerLineNumber = 42;
                {{(separatePart ? string.Empty : member)}}
            }
            """;
        string? otherPart = separatePart ? $"public partial class BaseAttribute {{ {member} }}" : null;
        using var workspace = new AdhocWorkspace();
        Document changed = await ApplyDerivedConstructorFixAsync(workspace, baseType, string.Empty, additionalSource: otherPart);
        Compilation compilation = (await changed.Project.GetCompilationAsync())!;
        AnalyzerContinuationTestHelpers.AssertCompilerErrors(compilation);
        Document initializerDocument = separatePart ? changed.Project.Documents.Single(d => d.Id != changed.Id) : changed;
        SyntaxTree tree = (await initializerDocument.GetSyntaxTreeAsync())!;
        IdentifierNameSyntax reference = Assert.ContainsSingle(
            name => name.Parent is EqualsValueClauseSyntax && name.Identifier.ValueText == "callerLineNumber",
            (await tree.GetRootAsync()).DescendantNodes().OfType<IdentifierNameSyntax>());
        Assert.AreEqual(42, compilation.GetSemanticModel(tree).GetConstantValue(reference).Value);
        await AssertDerivedConstructorFixAsync(changed, baseType, string.Empty, ["BaseAttribute"]);
    }

    [TestMethod]
    [DataRow("public int Observed() => callerLineNumber.Source.Value;", false, DisplayName = "PrimaryMethodNamespaceQualifier")]
    [DataRow("public int Observed { get { return callerLineNumber.Source.Value; } }", true, DisplayName = "PartialPrimaryGetterNamespaceQualifier")]
    public async Task WhenPrimaryParameterWouldShadowMemberQualifier_SingleFixLeavesBaseUnchanged(string member, bool separatePart)
    {
        string baseType = $$"""
            namespace callerLineNumber { static class Source { public const int Value = 42; } }

            public partial class BaseAttribute() : TestMethodAttribute
            {
                {{(separatePart ? string.Empty : member)}}
            }
            """;
        string? otherPart = separatePart ? $"public partial class BaseAttribute {{ {member} }}" : null;
        using var workspace = new AdhocWorkspace();
        Document changed = await ApplyDerivedConstructorFixAsync(workspace, baseType, string.Empty, additionalSource: otherPart);
        await AssertDerivedConstructorFixAsync(changed, baseType, string.Empty, ["BaseAttribute"]);
    }

    [TestMethod]
    public async Task WhenPrimaryBaseMethodReadsOwnMember_SingleFixForwardsCallerInfo()
    {
        const string baseType = """
            public class BaseAttribute() : TestMethodAttribute
            {
                public int callerLineNumber => 42;
                public int Observed() => callerLineNumber;
            }
            """;
        const string fixedBaseType = """
            public class BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : TestMethodAttribute(callerFilePath, callerLineNumber)
            {
                public int callerLineNumber => 42;
                public int Observed() => callerLineNumber;
            }
            """;

        using var workspace = new AdhocWorkspace();
        Document changed = await ApplyDerivedConstructorFixAsync(workspace, baseType, string.Empty);
        SemanticModel model = (await changed.GetSemanticModelAsync())!;
        IdentifierNameSyntax reference = Assert.ContainsSingle(
            name => name.Parent is ArrowExpressionClauseSyntax && name.Identifier.ValueText == "callerLineNumber",
            (await model.SyntaxTree.GetRootAsync()).DescendantNodes().OfType<IdentifierNameSyntax>());
        Assert.IsInstanceOfType<IPropertySymbol>(model.GetSymbolInfo(reference).Symbol);
        await AssertDerivedConstructorFixAsync(changed, fixedBaseType, "callerFilePath, callerLineNumber", null);
    }

    [TestMethod]
    public async Task WhenBaseIsGenerated_SingleFixChangesOnlyHandwrittenDerivedConstructor()
    {
        const string generated = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute() { }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document derived = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, """
            using System.Runtime.CompilerServices;

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute() : base() { }
            }
            """);
        Document baseDocument = derived.Project.AddDocument("BaseAttribute.g.cs", generated, filePath: "BaseAttribute.g.cs");
        derived = baseDocument.Project.GetDocument(derived.Id)!;
        Diagnostic diagnostic = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.AnalyzeAsync(
            derived, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer()));
        Assert.AreSame(await derived.GetSyntaxTreeAsync(), diagnostic.Location.SourceTree);
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(
            derived, diagnostic, new TestMethodAttributeShouldPropagateSourceInformationFixer()));
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(derived, action);

        Assert.AreEqual(generated, (await changed.Project.GetDocument(baseDocument.Id)!.GetTextAsync()).ToString());
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, """
            using System.Runtime.CompilerServices;

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base() { }
            }
            """);
    }

    [TestMethod]
    public async Task WhenBaseIsUsedWithNewConstraint_SingleFixPreservesParameterlessConstructor()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute() { }
            }

            public static class Factory
            {
                private static T Create<T>() where T : new() => new T();
                public static BaseAttribute Make() => Create<BaseAttribute>();
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, string.Empty, string.Empty, ["BaseAttribute"]);
    }

    [TestMethod]
    [DataRow("return Create(new BaseAttribute());", DisplayName = "InferredFromObjectCreation")]
    [DataRow("var value = new BaseAttribute(); return Create(value);", DisplayName = "InferredFromLocal")]
    [DataRow("System.Func<BaseAttribute, BaseAttribute> factory = Create; return factory(new BaseAttribute());", DisplayName = "InferredFromMethodGroup")]
    [DataRow("System.Func<BaseAttribute, BaseAttribute> factory = Factory.Create; return factory(new BaseAttribute());", DisplayName = "InferredFromQualifiedMethodGroup")]
    public async Task WhenBaseIsInferredWithNewConstraint_SingleFixPreservesParameterlessConstructor(string body)
    {
        string baseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute() { }
            }

            public static class Factory
            {
                private static T Create<T>(T value) where T : new() => new T();
                public static BaseAttribute Make() { {{body}} }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, string.Empty, string.Empty, ["BaseAttribute"]);
    }

    [TestMethod]
    public async Task WhenNewConstraintIsInferredInAnotherDocument_SingleFixPreservesParameterlessConstructor()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute() { }
            }

            public static class Factory
            {
                public static BaseAttribute Get() => new BaseAttribute();
            }
            """;
        const string consumer = """
            public static class Consumer
            {
                private static T Create<T>(T value) where T : new() => new T();
                public static object Make() => Create(Factory.Get());
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document changed = await ApplyDerivedConstructorFixAsync(workspace, baseType, string.Empty, additionalSource: consumer);
        await AssertDerivedConstructorFixAsync(changed, baseType, string.Empty, ["BaseAttribute"]);
    }

    [TestMethod]
    [DataRow("public", "return System.Activator.CreateInstance(typeof(BaseAttribute));", DisplayName = "ActivateByType")]
    [DataRow("public", "return System.Activator.CreateInstance<BaseAttribute>();", DisplayName = "ActivateByTypeArgument")]
    [DataRow("protected", "return System.Activator.CreateInstance(typeof(BaseAttribute), nonPublic: true);", DisplayName = "ActivateNonPublicConstructor")]
    [DataRow("public", "var type = typeof(BaseAttribute); return System.Activator.CreateInstance(type);", DisplayName = "ActivateByLocalType")]
    [DataRow("public", "static object Create(System.Type type) => System.Activator.CreateInstance(type); return Create(typeof(BaseAttribute));", DisplayName = "ActivateByForwardedType")]
    [DataRow("public", "static object Create<T>() => System.Activator.CreateInstance(typeof(T)); return Create<BaseAttribute>();", DisplayName = "ActivateByTypeParameter")]
    [DataRow("public", "return typeof(BaseAttribute).GetConstructor(System.Type.EmptyTypes)!.Invoke(null);", DisplayName = "GetParameterlessConstructor")]
    [DataRow("protected", "return typeof(BaseAttribute).GetConstructor(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, System.Type.EmptyTypes, null)!.Invoke(null);",
        DisplayName = "GetNonPublicParameterlessConstructor")]
    [DataRow("public", "return typeof(BaseAttribute).GetConstructor(new[] { typeof(int) })!.Invoke(new object[] { 1 });", "int n", "1", DisplayName = "GetConstructorWithArgument")]
    [DataRow("public", "return typeof(BaseAttribute).GetConstructors()[0].Invoke(null);", DisplayName = "EnumerateConstructors")]
    [DataRow("protected", "return typeof(BaseAttribute).GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)[0].Invoke(new object[] { 1 });",
        "int n", "1", DisplayName = "EnumerateNonPublicConstructors")]
    [DataRow("public", "System.Func<System.Reflection.ConstructorInfo[]> find = typeof(BaseAttribute).GetConstructors; return find()[0].Invoke(new object[] { 1 });",
        "int n", "1", DisplayName = "EnumerateConstructorsByDelegate")]
    [DataRow("public", "return System.Activator.CreateInstance(typeof(BaseAttribute), 1);", "int n", "1", DisplayName = "ActivateWithArgument")]
    [DataRow("public", "return typeof(BaseAttribute).Assembly.CreateInstance(typeof(BaseAttribute).FullName);", DisplayName = "ActivateByAssembly")]
    [DataRow("public", "System.Func<System.Type, object> create = System.Activator.CreateInstance; return create(typeof(BaseAttribute));",
        DisplayName = "ActivateByDelegate")]
    [DataRow("public", "System.Func<System.Type, object[], object> create = System.Activator.CreateInstance; return create(typeof(BaseAttribute), new object[] { 1 });",
        "int n", "1", DisplayName = "ActivateWithArgumentByDelegate")]
    [DataRow("public", "System.Func<string, object> create = typeof(BaseAttribute).Assembly.CreateInstance; return create(typeof(BaseAttribute).FullName);",
        DisplayName = "ActivateByAssemblyDelegate")]
    [DataRow("public", "System.Func<System.Type[], System.Reflection.ConstructorInfo> find = typeof(BaseAttribute).GetConstructor; return find(new[] { typeof(int) })!.Invoke(new object[] { 1 });",
        "int n", "1", DisplayName = "GetConstructorWithArgumentByDelegate")]
    public async Task WhenReflectionCreatesBase_SingleFixPreservesConstructor(string accessibility, string body, string parameters = "", string arguments = "")
    {
        string baseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                {{accessibility}} BaseAttribute({{parameters}}) { }
                public static object Make() { {{body}} }
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document changed = await ApplyDerivedConstructorFixAsync(workspace, baseType, arguments);
        Compilation compilation = (await changed.Project.GetCompilationAsync())!;
#if NETFRAMEWORK
        // Use this CLR's references for the emitted fixture, not the analyzer harness's .NET reference assemblies.
        compilation = compilation.WithReferences(
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(TestMethodAttribute).Assembly.Location));
#endif
        using var stream = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult result = compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        Type type = Assembly.Load(stream.ToArray()).GetType("BaseAttribute", throwOnError: true)!;
        var make = (Func<object>)type.GetMethod("Make")!.CreateDelegate(typeof(Func<object>));
        Assert.AreEqual(type, make().GetType());
        await AssertDerivedConstructorFixAsync(changed, baseType, arguments, ["BaseAttribute"]);
    }

    [TestMethod]
    [DataRow("var type = typeof(callerLineNumber); _ = System.Activator.CreateInstance(type);", DisplayName = "UnrelatedLocalType")]
    [DataRow("_ = System.Activator.CreateInstance(typeof(callerLineNumber));", DisplayName = "UnrelatedDirectType")]
    [DataRow("_ = typeof(callerLineNumber).GetConstructor(System.Type.EmptyTypes);", DisplayName = "UnrelatedConstructorLookup")]
    [DataRow("_ = typeof(callerLineNumber).GetConstructors();", DisplayName = "UnrelatedConstructorEnumeration")]
    [DataRow("_ = typeof(BaseAttribute).GetConstructor(new[] { typeof(int) });", DisplayName = "NonEmptyConstructorLookup")]
    [DataRow("_ = typeof(BaseAttribute).Assembly.CreateInstance(typeof(callerLineNumber).FullName);", DisplayName = "UnrelatedAssemblyActivation")]
    [DataRow(
        "System.Func<System.Type[], System.Reflection.ConstructorInfo> find = typeof(callerLineNumber).GetConstructor; _ = find(System.Type.EmptyTypes);",
        DisplayName = "UnrelatedConstructorDelegate")]
    [DataRow("System.Func<callerLineNumber> create = System.Activator.CreateInstance<callerLineNumber>; _ = create();", DisplayName = "UnrelatedGenericActivationDelegate")]
    public async Task WhenReflectionDoesNotRequireBaseConstructor_SingleFixForwardsCallerInfo(string body)
    {
        string baseType = $$"""
            public class callerLineNumber { }

            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute() { {{body}} }
            }
            """;
        string fixedBaseType = $$"""
            public class callerLineNumber { }

            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
                    : base(callerFilePath, callerLineNumber) { {{body}} }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, fixedBaseType, string.Empty, "callerFilePath, callerLineNumber");
    }

    [TestMethod]
    public async Task WhenOnlyOtherInferredTypeHasNewConstraint_SingleFixForwardsCallerInfo()
    {
        const string factory = """
            public static class Factory
            {
                private static T Create<T, U>(T value, U other) where U : new() => value;
                public static BaseAttribute Make() => Create(new BaseAttribute(), new object());
            }
            """;
        string baseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute() { }
            }

            {{factory}}
            """;
        string fixedBaseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }

            {{factory}}
            """;

        await VerifyDerivedConstructorFixAsync(baseType, fixedBaseType, string.Empty, "callerFilePath, callerLineNumber");
    }

    [TestMethod]
    public async Task WhenBaseIsUsedWithoutNewConstraint_SingleFixForwardsCallerInfo()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute() { }
                public static System.Collections.Generic.List<BaseAttribute> Instances { get; } = new();
            }
            """;
        const string fixedBaseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
                public static System.Collections.Generic.List<BaseAttribute> Instances { get; } = new();
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, fixedBaseType, string.Empty, "callerFilePath, callerLineNumber");
    }

    [TestMethod]
    public async Task WhenFactoryUsesAnotherBaseOverload_SingleFixPreservesItsBinding()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                public BaseAttribute() { }
                public BaseAttribute(string file, int line, bool tag = false) : base(file, line) { }
                public static BaseAttribute Make() => new BaseAttribute("x", 1);
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document changed = await ApplyDerivedConstructorFixAsync(workspace, baseType, string.Empty, initialDiagnosticCount: 3);
        SemanticModel model = (await changed.GetSemanticModelAsync())!;
        ObjectCreationExpressionSyntax creation = Assert.ContainsSingle((await model.SyntaxTree.GetRootAsync()).DescendantNodes().OfType<ObjectCreationExpressionSyntax>());
        IMethodSymbol constructor = Assert.IsInstanceOfType<IMethodSymbol>(model.GetSymbolInfo(creation).Symbol);
        Assert.AreSequenceEqual(["file", "line", "tag"], constructor.Parameters.Select(p => p.Name));
        await AssertDerivedConstructorFixAsync(changed, baseType, string.Empty, ["BaseAttribute", "BaseAttribute"]);
    }

    [TestMethod]
    public async Task WhenBaseDelegatesToAnotherOverload_SingleFixForwardsThroughTheChain()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute() : this(42) { }
                private BaseAttribute(int id) { }
            }
            """;
        const string fixedBaseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : this(42, callerFilePath, callerLineNumber) { }
                private BaseAttribute(int id, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, fixedBaseType, string.Empty, "callerFilePath, callerLineNumber", initialDiagnosticCount: 3);
    }

    [TestMethod]
    [DataRow(" : base()", DisplayName = "ExplicitSiblingBaseCall")]
    [DataRow("", DisplayName = "ImplicitSiblingBaseCall")]
    public async Task WhenSiblingUsesParameterlessBaseOverload_SingleFixPreservesBinding(string initializer)
    {
        string baseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute() { }
                protected BaseAttribute(int n = 0) { }
            }

            public class SiblingAttribute : BaseAttribute
            {
                public SiblingAttribute([CallerFilePath] string file = "", [CallerLineNumber] int line = -1){{initializer}} { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, string.Empty, string.Empty, ["BaseAttribute", "BaseAttribute"], initialDiagnosticCount: 3);
    }

    [TestMethod]
    public async Task WhenOnlyDerivedCallsParameterlessBaseOverload_SingleFixForwardsCallerInfo()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute() { }
                protected BaseAttribute(int n = 0) { }
            }
            """;
        const string fixedBaseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
                protected BaseAttribute(int n = 0) { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, fixedBaseType, string.Empty, "callerFilePath, callerLineNumber", ["BaseAttribute"], initialDiagnosticCount: 3);
    }

    [TestMethod]
    public async Task WhenBaseHasParams_SingleFixPreservesExpandedArguments()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute(params int[] values) { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, "1, 2", "1, 2", ["BaseAttribute"]);
    }

    [TestMethod]
    [DataRow("1")]
    [DataRow("n: 1")]
    public async Task WhenBaseOverloadDiffersByParameterName_SingleFixAvoidsSignatureCollision(string arguments)
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute(int n) { }
                protected BaseAttribute(int id, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1) : base(file, line) { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, arguments, arguments, ["BaseAttribute"]);
    }

    [TestMethod]
    [DataRow("dynamic", "object", "n", "new object()", DisplayName = "DynamicObjectForwarding")]
    [DataRow("System.Collections.Generic.List<dynamic>", "System.Collections.Generic.List<object>", "n", "new System.Collections.Generic.List<object>()", DisplayName = "NestedDynamicForwarding")]
    [DataRow("(int x, int y)", "(int a, int b)", "n", "(1, 2)", DisplayName = "TupleNamesForwarding")]
    [DataRow("dynamic", "object", "id", "new object()", DisplayName = "DynamicObjectNameCollision")]
    public async Task WhenBaseOverloadsHaveIdentityConvertibleTypes_SingleFixPreservesSignatures(string original, string forwarding, string name, string argument)
    {
        string baseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute({{original}} n) { }
                protected BaseAttribute({{forwarding}} {{name}}, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1) : base(file, line) { }
            }
            """;

        string fixedArguments = name == "n" ? $"{argument}, callerFilePath, callerLineNumber" : argument;
        await VerifyDerivedConstructorFixAsync(baseType, baseType, argument, fixedArguments, ["BaseAttribute"]);
    }

    [TestMethod]
    public async Task WhenSiblingPassesTrailingArgument_SingleFixPreservesItsBinding()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute(int n, [CallerFilePath] string file = "", bool tag = false) : base(file) { }
            }

            public class SiblingAttribute : BaseAttribute
            {
                public SiblingAttribute([CallerFilePath] string file = "", [CallerLineNumber] int line = -1) : base(1, file, true) { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, baseType, "1", "1, callerFilePath", ["BaseAttribute"]);
    }

    [TestMethod]
    public async Task WhenImplicitBaseCallsGrandparentWithOptionalPrefix_SingleFixForwardsByName()
    {
        const string grandparent = """
            public class GrandAttribute : TestMethodAttribute
            {
                protected GrandAttribute(int n = 0, [CallerFilePath] string file = "", [CallerLineNumber] int line = -1) : base(file, line) { }
            }
            """;
        const string baseType = $$"""
            {{grandparent}}

            public class BaseAttribute : GrandAttribute { }
            """;
        const string fixedBaseType = $$"""
            {{grandparent}}

            public class BaseAttribute : GrandAttribute
            {
                public BaseAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(file: callerFilePath, line: callerLineNumber) { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, fixedBaseType, string.Empty, "callerFilePath, callerLineNumber");
    }

    [TestMethod]
    [DataRow("[System.Runtime.CompilerServices.CallerFilePath] string callerFilePath = \"\"", "callerFilePath",
        "[System.Runtime.CompilerServices.CallerFilePath] string callerFilePath = \"\", [CallerLineNumber] int callerLineNumber = -1", "callerFilePath, callerLineNumber",
        DisplayName = "QualifiedCallerFilePath")]
    [DataRow("[global::System.Runtime.CompilerServices.CallerLineNumberAttribute] int line = -1", "callerLineNumber: line",
        "[CallerFilePath] string callerFilePath = \"\", [global::System.Runtime.CompilerServices.CallerLineNumberAttribute] int line = -1", "callerFilePath, callerLineNumber: line",
        DisplayName = "GloballyQualifiedCallerLineNumber")]
    public async Task WhenBaseCallerAttributeIsQualified_SingleFixAddsOnlyMissingParameter(string parameter, string argument, string fixedParameters, string fixedArguments)
    {
        string baseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute({{parameter}}) : base({{argument}}) { }
            }
            """;
        string fixedBaseType = $$"""
            public class BaseAttribute : TestMethodAttribute
            {
                protected BaseAttribute({{fixedParameters}}) : base({{fixedArguments}}) { }
            }
            """;

        await VerifyDerivedConstructorFixAsync(baseType, fixedBaseType, string.Empty, "callerFilePath, callerLineNumber");
    }

    private static async Task VerifyDerivedConstructorFixAsync(
        string baseType,
        string fixedBaseType,
        string arguments,
        string fixedArguments,
        string[]? remainingConstructors = null,
        int initialDiagnosticCount = 2)
    {
        using var workspace = new AdhocWorkspace();
        Document changed = await ApplyDerivedConstructorFixAsync(workspace, baseType, arguments, initialDiagnosticCount);
        await AssertDerivedConstructorFixAsync(changed, fixedBaseType, fixedArguments, remainingConstructors);
    }

    private static Task<Document> ApplyDerivedConstructorFixAsync(
        AdhocWorkspace workspace, string baseType, string arguments, int initialDiagnosticCount = 2, string? additionalSource = null)
        => ApplyDerivedDiagnosticAsync(workspace, $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            {{baseType}}

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute() : base({{arguments}}) { }
            }
            """, initialDiagnosticCount, additionalSource);

    private static async Task<Document> ApplyDerivedDiagnosticAsync(
        AdhocWorkspace workspace, string code, int initialDiagnosticCount, string? additionalSource = null)
    {
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, code);
        if (additionalSource is not null)
        {
            document = document.Project.AddDocument("Other.cs", additionalSource).Project.GetDocument(document.Id)!;
        }

        ImmutableArray<Diagnostic> diagnostics = await AnalyzerContinuationTestHelpers.AnalyzeAsync(document, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer());
        Assert.HasCount(initialDiagnosticCount, diagnostics);
        Diagnostic derived = Assert.ContainsSingle(d => code.Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length) == "DerivedAttribute", diagnostics);
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(
            document, derived, new TestMethodAttributeShouldPropagateSourceInformationFixer()));
        Document changed = await AnalyzerContinuationTestHelpers.ApplyAsync(document, action);
        if (additionalSource is not null)
        {
            Document other = changed.Project.Documents.Single(d => d.Id != changed.Id);
            Assert.AreEqual(additionalSource, (await other.GetTextAsync()).ToString());
        }

        return changed;
    }

    private static async Task AssertDerivedConstructorFixAsync(Document changed, string fixedBaseType, string fixedArguments, string[]? remainingConstructors)
    {
        ImmutableArray<Diagnostic> remaining = await AnalyzerContinuationTestHelpers.AnalyzeAsync(changed, new TestMethodAttributeShouldPropagateSourceInformationAnalyzer());
        string fixedCode = (await changed.GetTextAsync()).ToString();
        Assert.AreSequenceEqual(remainingConstructors ?? [], remaining.Select(d => fixedCode.Substring(d.Location.SourceSpan.Start, d.Location.SourceSpan.Length)));
        await AnalyzerContinuationTestHelpers.AssertSourceAsync(changed, $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            {{fixedBaseType}}

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base({{fixedArguments}}) { }
            }
            """);
    }

    [TestMethod]
    public async Task WhenBaseConstructorSuppressesCallerInfo_FixLeavesBaseUnchanged()
    {
        const string baseType = """
            public class BaseAttribute : TestMethodAttribute
            {
            #pragma warning disable MSTEST0057
                protected BaseAttribute() { }
            #pragma warning restore MSTEST0057
            }
            """;
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class DerivedAttribute : BaseAttribute
            {
                public [|DerivedAttribute|]() : base() { }
            }

            {{baseType}}
            """;
        string fixedCode = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class DerivedAttribute : BaseAttribute
            {
                public DerivedAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base() { }
            }

            {{baseType}}
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenConstructorsChainAcrossDocuments_FixForwardsCallerInfoInBothParts()
        => await new VerifyCS.Test
        {
            NumberOfIncrementalIterations = 1,
            TestState =
            {
                Sources =
                {
                    """
                    using Microsoft.VisualStudio.TestTools.UnitTesting;

                    public partial class CustomAttribute : TestMethodAttribute
                    {
                        public [|CustomAttribute|]() : this(0) { }
                    }
                    """,
                    """
                    public partial class CustomAttribute
                    {
                        public [|CustomAttribute|](int n) : base() { }
                    }
                    """,
                },
            },
            FixedState =
            {
                Sources =
                {
                    """
                    using System.Runtime.CompilerServices;
                    using Microsoft.VisualStudio.TestTools.UnitTesting;

                    public partial class CustomAttribute : TestMethodAttribute
                    {
                        public CustomAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : this(0, callerFilePath, callerLineNumber) { }
                    }
                    """,
                    """
                    using System.Runtime.CompilerServices;

                    public partial class CustomAttribute
                    {
                        public CustomAttribute(int n, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
                    }
                    """,
                },
            },
        }.RunAsync();

    [TestMethod]
    [DataRow("0", "0, callerFilePath, callerLineNumber", DisplayName = "PositionalChain")]
    [DataRow("n: 0", "n: 0, callerFilePath: callerFilePath, callerLineNumber: callerLineNumber", DisplayName = "NamedChain")]
    public async Task WhenConstructorsChain_FixForwardsCallerInfoThroughThisInitializer(string arguments, string fixedArguments)
    {
        string code = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute : TestMethodAttribute
            {
                public [|CustomAttribute|]() : this({{arguments}}) { }
                public [|CustomAttribute|](int n) : base() { }
            }
            """;
        string fixedCode = $$"""
            using System.Runtime.CompilerServices;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class CustomAttribute : TestMethodAttribute
            {
                public CustomAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : this({{fixedArguments}}) { }
                public CustomAttribute(int n, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1) : base(callerFilePath, callerLineNumber) { }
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
