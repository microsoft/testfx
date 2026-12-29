// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.DoNotUseShadowingAnalyzer,
    Microsoft.CodeAnalysis.Testing.EmptyCodeFixProvider>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class DoNotUseShadowingAnalyzerTests
{
    [TestMethod]
    public async Task WhenTestClassHaveShadowingMethod_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public void Method() { }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public new void [|Method|]() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHasAdditionalAttributes_Diagnostic()
    {
        string code = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public void Method() { }
            }

            [Serializable]
            [TestClass]
            public class DerivedClass : BaseClass
            {
                public new void [|Method|]() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenClassWithoutAttributesShadowsBaseMember_NoDiagnostic()
    {
        string code = """
            public class BaseClass
            {
                public void Method() { }
            }

            public class DerivedClass : BaseClass
            {
                public new void Method() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSameMethodAsBaseClassMethod_ButDifferentParameters_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public void Method(int x) { }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public void Method() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSameMethodAsBaseClassMethod_ButBothArePrivate_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                private void Method() { }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                private void Method() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSameMethodAsBaseClassMethod_ButBaseMethodIsPrivate_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                private void Method() { }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public void Method() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSameMethodAsBaseClassMethod_ButDerivedMethodIsPrivate_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public void Method() { }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                private void [|Method|]() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSameMethodAsBaseClassMethod_ButDerivedMethodIsProtected_AndBaseMethodIsInternal_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                internal void Method() { }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                protected void [|Method|]() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSamePropertyAsBaseClassMethod__ButBasePropertyIsProtected_AndDerivedPropertyIsInternal_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                protected int Property { get; }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                internal int [|Property|] { get; }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSamePropertyAsBaseClassMethod_ButBothArePrivate_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                private int Property { get; }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                private int Property { get; }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSamePropertyAsBaseClassMethod_ButBasePropertyIsPrivate_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                private int Property { get; }
            }
            
            [TestClass]
            public class DerivedClass : BaseClass
            {
                public int Property { get; }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSamePropertyAsBaseClassMethod_ButDerivedPropertyIsPrivate_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public int Property { get; }
            }
            
            [TestClass]
            public class DerivedClass : BaseClass
            {
                private int [|Property|] { get; }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSameMethodAsBaseClassMethod_ButOneIsGeneric_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;
            [TestClass]
            public class BaseTest
            {
                protected TObject CreateObject<TObject>()
                {
                    throw new NotImplementedException();
                }
            }

            [TestClass]
            public class ExtendedTest : BaseTest
            {
                private SomeType CreateObject()
                {
                    throw new NotImplementedException();
                }
            }

            public class SomeType
            {
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveSameMethodAsBaseClassMethod_WithParameters_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public void Method(int x) { }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public void [|Method|](int y) { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveOverrideProperty_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public abstract class BaseClass
            {
                public abstract int Method { get; }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public override int Method { get; }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassOverrideMethodFromBaseClass_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public abstract class BaseClass
            {
                public abstract void Method();
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public override void Method() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveShadowingProperty_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public TestContext TestContext { get; } = null;
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public new TestContext [|TestContext|] { get; } = null;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveShadowingMethod_WithoutNewModifier_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public void Method() { }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public void [|Method|]() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHaveShadowingProperty_WithoutNewModifier_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public TestContext TestContext { get; set; } = null;
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public TestContext [|TestContext|] { get; set; } = null;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenClassAndBaseClassHaveStaticCtor_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                static BaseClass() { }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                static DerivedClass() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassShadowsGrandparentMemberThroughIntermediateClass_Diagnostic()
    {
        // Shadowing of a grandparent member through an intermediate class (that does not
        // redeclare the member) is reported, as the full inheritance chain is considered.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class GrandparentClass
            {
                public void Method() { }
            }

            public class IntermediateClass : GrandparentClass
            {
            }

            [TestClass]
            public class DerivedClass : IntermediateClass
            {
                public void [|Method|]() { }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHasSamePropertyNameAsBaseClassButDifferentType_NoDiagnostic()
    {
        // A property with the same name but a different type is not considered shadowing,
        // so no diagnostic is reported.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public int Property { get; }
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public new string Property { get; }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenTestClassHasSameFieldNameAsBaseClass_NoDiagnostic()
    {
        // Field hiding is not reported; only shadowed methods and properties trigger a diagnostic.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            public class BaseClass
            {
                public int Field = 0;
            }

            [TestClass]
            public class DerivedClass : BaseClass
            {
                public new int Field = 0;
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }
}
