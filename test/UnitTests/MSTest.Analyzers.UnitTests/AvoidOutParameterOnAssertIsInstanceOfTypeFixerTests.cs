// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    Microsoft.CodeAnalysis.Testing.EmptyDiagnosticAnalyzer,
    MSTest.Analyzers.AvoidOutParameterOnAssertIsInstanceOfTypeFixer>;

namespace MSTest.Analyzers.UnitTests;

[TestClass]
public sealed class AvoidOutParameterOnAssertIsInstanceOfTypeFixerTests
{
    [TestMethod]
    public async Task FixIsInstanceOfTypeWithOutVar()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    /*trivia1*/Assert.IsInstanceOfType<string>(value, out {|CS1615:var result|})/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";


                    Assert.IsInstanceOfType<string>(value, out {|CS1615:var result|});

                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    /*trivia1*/var result = Assert.IsInstanceOfType<string>(value)/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";


                    var result = Assert.IsInstanceOfType<string>(value);

                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixIsInstanceOfTypeWithExistingVariable()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    string result;
                    /*trivia1*/Assert.IsInstanceOfType<string>(value, out {|CS1615:result|})/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";
                    string result;


                    Assert.IsInstanceOfType<string>(value, out {|CS1615:result|});

                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    string result;
                    /*trivia1*/
                    result = Assert.IsInstanceOfType<string>(value)/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";
                    string result;


                    result = Assert.IsInstanceOfType<string>(value);

                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixIsInstanceOfTypeWithOutVarAndMessage()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    /*trivia1*/Assert.IsInstanceOfType<string>(value, out {|CS1615:var result|}, "message")/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";


                    Assert.IsInstanceOfType<string>(value, out {|CS1615:var result|}, "message");

                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    /*trivia1*/var result = Assert.IsInstanceOfType<string>(value, "message")/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";


                    var result = Assert.IsInstanceOfType<string>(value, "message");

                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixIsInstanceOfTypeWithExistingVariableAndMessage()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    string result;
                    /*trivia1*/Assert.IsInstanceOfType<string>(value, out {|CS1615:result|}, "message")/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";
                    string result;


                    Assert.IsInstanceOfType<string>(value, out {|CS1615:result|}, "message");

                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    string result;
                    /*trivia1*/
                    result = Assert.IsInstanceOfType<string>(value, "message")/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";
                    string result;


                    result = Assert.IsInstanceOfType<string>(value, "message");

                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixIsInstanceOfTypeWithFullyQualifiedCall_ShouldTransformToAssignment()
    {
        string code = """
            public class C
            {
                public void M()
                {
                    object value = "test";
                    Microsoft.VisualStudio.TestTools.UnitTesting.Assert.IsInstanceOfType<string>(value, out {|CS1615:var result|});
                }
            }
            """;

        string fixedCode = """
            public class C
            {
                public void M()
                {
                    object value = "test";
                    var result = Microsoft.VisualStudio.TestTools.UnitTesting.Assert.IsInstanceOfType<string>(value);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixIsInstanceOfTypeWithExplicitType_ShouldProduceTypedVariableDeclaration()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    /*trivia1*/Assert.IsInstanceOfType<string>(value, out {|CS1615:string result|})/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";


                    Assert.IsInstanceOfType<string>(value, out {|CS1615:string result|});

                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    /*trivia1*/string result = Assert.IsInstanceOfType<string>(value)/*trivia2*/;/*trivia3*/
                }

                [TestMethod]
                public void TestMethod2()
                {
                    object value = "test";


                    string result = Assert.IsInstanceOfType<string>(value);

                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixIsInstanceOfTypeWithExplicitTypeAndMessage_ShouldProduceTypedVariableDeclaration()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                    object value = "test";
                    Assert.IsInstanceOfType<string>(value, out {|CS1615:string result|}, "message");
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                    object value = "test";
                    string result = Assert.IsInstanceOfType<string>(value, "message");
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixIsInstanceOfTypeWithMultiLineStatements_PreservesIndentation()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                    object value = GetValue(
                        1,
                        2,
                        3);
                    Assert.IsInstanceOfType<string>(value, out {|CS1615:var result|});
                }

                private object GetValue(int a, int b, int c) => "test";
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                    object value = GetValue(
                        1,
                        2,
                        3);
                    var result = Assert.IsInstanceOfType<string>(value);
                }

                private object GetValue(int a, int b, int c) => "test";
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task OutArgumentOnOtherAssertMethod_NoFix()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                    Assert.IsNotNull(out {|CS1615:object result|});
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task OutDiscardDeclaration_NoFix()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod()
                {
                    object value = "test";
                    Assert.IsInstanceOfType<string>(value, out {|CS1615:var _|});
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task FixIsInstanceOfTypeWithOutDeclaration_PreservesVerbatimIdentifier()
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13261.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    Assert.IsInstanceOfType<string>(value, out {|CS1615:string @class|});
                    Assert.AreEqual("test", @class);
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    string @class = Assert.IsInstanceOfType<string>(value);
                    Assert.AreEqual("test", @class);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task FixIsInstanceOfTypeWithExistingVariable_PreservesVerbatimIdentifier()
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13261.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    string @class;
                    Assert.IsInstanceOfType<string>(value, out {|CS1615:@class|});
                    Assert.AreEqual("test", @class);
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void TestMethod1()
                {
                    object value = "test";
                    string @class;
                    @class = Assert.IsInstanceOfType<string>(value);
                    Assert.AreEqual("test", @class);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }
}
