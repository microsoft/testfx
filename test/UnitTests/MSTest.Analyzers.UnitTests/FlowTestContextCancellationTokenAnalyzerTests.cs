// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.FlowTestContextCancellationTokenAnalyzer,
    MSTest.Analyzers.FlowTestContextCancellationTokenFixer>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class FlowTestContextCancellationTokenAnalyzerTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task WhenTaskDelayWithoutCancellationToken_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    await Task.Delay(1000, TestContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenMethodCallAlreadyHasCancellationToken_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    await Task.Delay(1000, TestContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenNotInTestMethod_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            public class MyClass
            {
                public async Task MyMethod()
                {
                    await Task.Delay(1000);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenMethodHasNoOverloadWithCancellationToken_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public void MyTestMethod()
                {
                    Console.WriteLine("Hello World");
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenInTestInitialize_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestInitialize]
                public async Task TestInit()
                {
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestInitialize]
                public async Task TestInit()
                {
                    await Task.Delay(1000, TestContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInTestCleanup_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestCleanup]
                public async Task TestCleanup()
                {
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestCleanup]
                public async Task TestCleanup()
                {
                    await Task.Delay(1000, TestContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInClassInitialize_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [ClassInitialize]
                public static async Task ClassInit(TestContext testContext)
                {
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [ClassInitialize]
                public static async Task ClassInit(TestContext testContext)
                {
                    await Task.Delay(1000, testContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInClassCleanupWithTestContextParameter_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [ClassCleanup]
                public static async Task ClassCleanup(TestContext testContext)
                {
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [ClassCleanup]
                public static async Task ClassCleanup(TestContext testContext)
                {
                    await Task.Delay(1000, testContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInClassCleanupWithoutTestContextParameter_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [ClassCleanup]
                public static async Task ClassCleanup()
                {
                    await [|Task.Delay(1000)|];
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [ClassCleanup]
                public static async Task ClassCleanup(TestContext testContext)
                {
                    await Task.Delay(1000, testContext.CancellationToken);
                    await Task.Delay(1000, testContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInTestMethodWithoutTestContextInScope_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public async Task Test1()
                {
                    await [|Task.Delay(1000)|];
                }

                [TestMethod]
                [DataRow(0)]
                [DataRow(1)]
                public async Task Test2(int _)
                {
                    await [|Task.Delay(1000)|];
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public async Task Test1()
                {
                    await Task.Delay(1000, TestContext.CancellationToken);
                }

                [TestMethod]
                [DataRow(0)]
                [DataRow(1)]
                public async Task Test2(int _)
                {
                    await Task.Delay(1000, TestContext.CancellationToken);
                    await Task.Delay(1000, TestContext.CancellationToken);
                }

                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInTestMethodWithTestContextFieldInScope_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                private readonly TestContext _testContext;

                public MyTestClass(TestContext testContext)
                    => _testContext = testContext;

                [TestMethod]
                public async Task Test1()
                {
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                private readonly TestContext _testContext;

                public MyTestClass(TestContext testContext)
                    => _testContext = testContext;

                [TestMethod]
                public async Task Test1()
                {
                    await Task.Delay(1000, _testContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenOnlyStaticTestContextFieldAndOtherInstanceMembers_ShouldAddTestContextProperty()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                private static TestContext s_testContext;
                private int _value;

                [TestMethod]
                public async Task Test1()
                {
                    _ = s_testContext;
                    _ = _value;
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                private static TestContext s_testContext;
                private int _value;

                [TestMethod]
                public async Task Test1()
                {
                    _ = s_testContext;
                    _ = _value;
                    await Task.Delay(1000, TestContext.CancellationToken);
                }

                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInvocationIsAnArgumentOfAnotherCall_FixesTheNestedInvocations()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    await Task.WhenAll([|Task.Delay(1000)|], [|Task.Delay(2000)|]);
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    await Task.WhenAll(Task.Delay(1000, TestContext.CancellationToken), Task.Delay(2000, TestContext.CancellationToken));
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInTestMethodWithTestContextInScopeViaPrimaryConstructor_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass(TestContext MyTestContext)
            {
                [TestMethod]
                public async Task Test1()
                {
                    _ = MyTestContext;
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass(TestContext MyTestContext)
            {
                [TestMethod]
                public async Task Test1()
                {
                    _ = MyTestContext;
                    await Task.Delay(1000, MyTestContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenWithCancellationTokenNone_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    await Task.Delay(1000, CancellationToken.None);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenHttpClientMethodWithoutCancellationToken_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Net.Http;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    using var client = new HttpClient();
                    var response = await [|client.GetAsync("https://example.com")|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Net.Http;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    using var client = new HttpClient();
                    var response = await client.GetAsync("https://example.com", TestContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenMultipleFixesInSameClassWithoutTestContext_ShouldAddPropertyOnce()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public async Task Test1()
                {
                    await [|Task.Delay(1000)|];
                    await [|Task.Delay(2000)|];
                }

                [TestMethod]
                public async Task Test2()
                {
                    await [|Task.Delay(3000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public async Task Test1()
                {
                    await Task.Delay(1000, TestContext.CancellationToken);
                    await Task.Delay(2000, TestContext.CancellationToken);
                }

                [TestMethod]
                public async Task Test2()
                {
                    await Task.Delay(3000, TestContext.CancellationToken);
                }

                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenMultipleFixesInSameClassMultiplePartialsWithoutTestContext_ShouldAddPropertyOnce()
    {
        var test = new VerifyCS.Test
        {
            TestState =
            {
                Sources =
                {
                    """
                    using Microsoft.VisualStudio.TestTools.UnitTesting;
                    using System.Threading;
                    using System.Threading.Tasks;

                    [TestClass]
                    public partial class MyTestClass
                    {
                        [TestMethod]
                        public async Task Test1()
                        {
                            await [|Task.Delay(1000)|];
                            await [|Task.Delay(2000)|];
                        }

                        [TestMethod]
                        public async Task Test2()
                        {
                            await [|Task.Delay(3000)|];
                        }
                    }
                    """,
                    """
                    using Microsoft.VisualStudio.TestTools.UnitTesting;
                    using System.Threading;
                    using System.Threading.Tasks;

                    public partial class MyTestClass
                    {
                        [TestMethod]
                        public async Task Test3()
                        {
                            await [|Task.Delay(1000)|];
                            await [|Task.Delay(2000)|];
                        }

                        [TestMethod]
                        public async Task Test4()
                        {
                            await [|Task.Delay(3000)|];
                        }
                    }
                    """,
                },
            },
            FixedState =
            {
                Sources =
                {
                    """
                    using Microsoft.VisualStudio.TestTools.UnitTesting;
                    using System.Threading;
                    using System.Threading.Tasks;

                    [TestClass]
                    public partial class MyTestClass
                    {
                        [TestMethod]
                        public async Task Test1()
                        {
                            await Task.Delay(1000, TestContext.CancellationToken);
                            await Task.Delay(2000, TestContext.CancellationToken);
                        }

                        [TestMethod]
                        public async Task Test2()
                        {
                            await Task.Delay(3000, TestContext.CancellationToken);
                        }

                        public TestContext TestContext { get; set; }
                    }
                    """,
                    """
                    using Microsoft.VisualStudio.TestTools.UnitTesting;
                    using System.Threading;
                    using System.Threading.Tasks;

                    public partial class MyTestClass
                    {
                        [TestMethod]
                        public async Task Test3()
                        {
                            await Task.Delay(1000, TestContext.CancellationToken);
                            await Task.Delay(2000, TestContext.CancellationToken);
                        }

                        [TestMethod]
                        public async Task Test4()
                        {
                            await Task.Delay(3000, TestContext.CancellationToken);
                        }
                    }
                    """,
                },
            },
        };

        await test.RunAsync();
    }

    [TestMethod]
    public async Task WhenInAssemblyCleanupWithoutTestContextParameter_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [AssemblyCleanup]
                public static async Task AssemblyCleanup()
                {
                    await [|Task.Delay(1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                [AssemblyCleanup]
                public static async Task AssemblyCleanup(TestContext testContext)
                {
                    await Task.Delay(1000, testContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenMethodWithPositionalArguments_ShouldUseNamedArgumentForCancellationToken()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;
            public static class TestHelper
            {
                public static void DoSomething(string x = "", int i = 1, CancellationToken ct = default) { }
            }
            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }
                [TestMethod]
                public void Test()
                {
                    [|TestHelper.DoSomething("test")|];
                    [|TestHelper.DoSomething("test", 42)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;
            public static class TestHelper
            {
                public static void DoSomething(string x = "", int i = 1, CancellationToken ct = default) { }
            }
            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }
                [TestMethod]
                public void Test()
                {
                    TestHelper.DoSomething("test", ct: TestContext.CancellationToken);
                    TestHelper.DoSomething("test", 42, TestContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenTaskDelayWithoutCancellationToken_MultiLineWithDifferentIndentation()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    await [|Task.Delay(
                        1000)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    await Task.Delay(
                        1000, TestContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenInsideExpressionTree_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;
            using System.Linq.Expressions;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public void MyTestMethod()
                {
                    Expression<Func<Task>> expr = () => Task.Delay(1000);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenInsideExpressionTreeWithOverloadHavingCancellationToken_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;
            using System.Linq.Expressions;
            using System.Threading;
            using System.Threading.Tasks;

            public interface IMyService
            {
                Task DoWorkAsync(string input);
                Task DoWorkAsync(string input, CancellationToken cancellationToken);
            }

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public void MyTestMethod()
                {
                    Expression<Func<IMyService, Task>> expr = svc => svc.DoWorkAsync("test");
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task WhenInsideLambdaButNotExpressionTree_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    Func<Task> action = () => [|Task.Delay(1000)|];
                    await action();
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;
            using System.Threading;
            using System.Threading.Tasks;

            [TestClass]
            public class MyTestClass
            {
                public TestContext TestContext { get; set; }

                [TestMethod]
                public async Task MyTestMethod()
                {
                    Func<Task> action = () => Task.Delay(1000, TestContext.CancellationToken);
                    await action();
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public void RuleIsAnEnabledUsageSuggestion()
    {
        var analyzer = new FlowTestContextCancellationTokenAnalyzer();
        Assert.HasCount(1, analyzer.SupportedDiagnostics);
        DiagnosticDescriptor rule = analyzer.SupportedDiagnostics[0];
        Assert.AreEqual("MSTEST0049", rule.Id);
        Assert.AreEqual("Usage", rule.Category);
        Assert.AreEqual(DiagnosticSeverity.Info, rule.DefaultSeverity);
        Assert.IsTrue(rule.IsEnabledByDefault);
    }

    [DataRow("public TestContext TestContext { get; set; }", DisplayName = "PublicProperty")]
    [DataRow("public TestContext TestContext { protected get; set; }", DisplayName = "ProtectedGetter")]
    [TestMethod]
    public async Task WhenTestContextIsInheritedFromBaseClass_FixUsesInheritedMember(string baseMember)
    {
        // Regression test for https://github.com/microsoft/testfx/issues/13270: adding a TestContext property to the
        // derived class would hide the inherited one (CS0108) and stop MSTest from setting the base class property.
        string code = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests
            {
                {{baseMember}}
            }

            [TestClass]
            public class DerivedTests : BaseTests
            {
                [TestMethod]
                public async Task M()
                {
                    await [|Task.Delay(1)|];
                }
            }
            """;

        string fixedCode = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests
            {
                {{baseMember}}
            }

            [TestClass]
            public class DerivedTests : BaseTests
            {
                [TestMethod]
                public async Task M()
                {
                    await Task.Delay(1, TestContext.CancellationToken);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenOnlyEnclosingClassHasTestContext_FixAddsPropertyToNestedTestClass()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests { }

            public class Outer
            {
                public TestContext TestContext { get; set; }

                [TestClass]
                public class NestedTests : BaseTests
                {
                    [TestMethod]
                    public async Task M() => await [|Task.Delay(1)|];
                }
            }
            """;

        string fixedCode = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests { }

            public class Outer
            {
                public TestContext TestContext { get; set; }

                [TestClass]
                public class NestedTests : BaseTests
                {
                    [TestMethod]
                    public async Task M() => await Task.Delay(1, TestContext.CancellationToken);

                    public TestContext TestContext { get; set; }
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [DataRow("protected TestContext TestContext { get; }", "TestContext", DisplayName = "ProtectedProperty")]
    [DataRow("protected TestContext Context { get; private set; }", "Context", DisplayName = "ConstructorAssignedAutoProperty")]
    [DataRow("protected readonly TestContext TestContext;", "TestContext", DisplayName = "ProtectedField")]
    [DataRow("protected readonly TestContext @event;", "@event", DisplayName = "KeywordField")]
    [TestMethod]
    public async Task WhenBaseConstructorStoresInjectedContext_FixUsesInheritedMember(string baseMember, string memberName)
    {
        string source = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests
            {
                {{baseMember}}
                protected BaseTests(TestContext context) => {{memberName}} = context;
            }

            [TestClass]
            public class DerivedTests : BaseTests
            {
                public DerivedTests(TestContext context) : base(context) { }

                [TestMethod]
                public async Task M() => await [|Task.Delay(1)|];
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(source, source.Replace("[|Task.Delay(1)|]", $"Task.Delay(1, {memberName}.CancellationToken)"));
    }

    [DataRow("private TestContext Context;", "", "", DisplayName = "PrivateField")]
    [DataRow("public TestContext Context { private get; set; }", "", "", DisplayName = "PrivateGetter")]
    [DataRow("public TestContext Context { set { } }", "", "", DisplayName = "WriteOnlyProperty")]
    [DataRow("protected TestContext Context { get => null; set { } }", "", "", DisplayName = "NonStoringProperty")]
    [DataRow("protected TestContext Context;", "", "public new string Context;", DisplayName = "HiddenInTestClass")]
    [DataRow("protected TestContext Context { get; set; }", "public new string Context { get; set; }", "", DisplayName = "HiddenInIntermediateClass")]
    [DataRow("protected TestContext Context;", "", "", "{ Context = context; Context = null; }", DisplayName = "OverwrittenAssignment")]
    [TestMethod]
    public async Task WhenBaseClassTestContextIsNotUsable_FixAddsTestContextPropertyToDerivedClass(string baseMember, string intermediateMember, string derivedMember, string constructorBody = "=> Context = context;")
    {
        string code = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests
            {
                {{baseMember}}
                protected BaseTests(TestContext context) {{constructorBody}}
            }

            public abstract class IntermediateTests : BaseTests
            {
                protected IntermediateTests(TestContext context) : base(context) { }
                {{intermediateMember}}
            }

            [TestClass]
            public class DerivedTests : IntermediateTests
            {
                public DerivedTests(TestContext context) : base(context) { }
                {{derivedMember}}

                [TestMethod]
                public async Task M()
                {
                    await [|Task.Delay(1)|];
                }
            }
            """;

        string fixedCode = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests
            {
                {{baseMember}}
                protected BaseTests(TestContext context) {{constructorBody}}
            }

            public abstract class IntermediateTests : BaseTests
            {
                protected IntermediateTests(TestContext context) : base(context) { }
                {{intermediateMember}}
            }

            [TestClass]
            public class DerivedTests : IntermediateTests
            {
                public DerivedTests(TestContext context) : base(context) { }
                {{derivedMember}}

                [TestMethod]
                public async Task M()
                {
                    await Task.Delay(1, TestContext.CancellationToken);
                }

                public TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [DataRow("protected TestContext TestContext { get; set; }", "public new", DisplayName = "UninitializedProperty")]
    [DataRow("protected TestContext TestContext;", "public new", DisplayName = "UninitializedField")]
    [DataRow("public TestContext TestContext { get; private set; }", "public new", DisplayName = "PrivateBaseSetter")]
    [DataRow("public TestContext TestContext { private get; set; }", "public new", DisplayName = "PrivateBaseGetter")]
    [DataRow("public TestContext TestContext { set { } }", "public new", DisplayName = "WriteOnlyBaseProperty")]
    [DataRow("public TestContext Context { get; set; }", "public", DisplayName = "WrongPropertyName")]
    [TestMethod]
    public async Task WhenInheritedContextIsNotInjected_FixAddsWritablePublicProperty(string baseMember, string modifiers)
    {
        string code = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests
            {
                {{baseMember}}
            }

            [TestClass]
            public class DerivedTests : BaseTests
            {
                [TestMethod]
                public async Task M() => await [|Task.Delay(1)|];
            }
            """;

        string fixedCode = $$"""
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests
            {
                {{baseMember}}
            }

            [TestClass]
            public class DerivedTests : BaseTests
            {
                [TestMethod]
                public async Task M() => await Task.Delay(1, TestContext.CancellationToken);

                {{modifiers}} TestContext TestContext { get; set; }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [DataRow("protected TestContext TestContext;", DisplayName = "ExecuteWithUninitializedField")]
    [DataRow("protected TestContext TestContext { get; set; }", DisplayName = "ExecuteWithUninitializedProperty")]
    [DataRow(
        "protected TestContext Context { get => null; set { } } protected BaseTests(TestContext context) => Context = context;",
        "public DerivedTests(TestContext context) : base(context) { }",
        DisplayName = "ExecuteWithNonStoringProperty")]
    [TestMethod]
    public async Task WhenBaseMemberIsUninitialized_FixedMethodReceivesInjectedToken(string baseMember, string derivedConstructor = "")
    {
        string source = $$"""
            using System.Threading;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public abstract class BaseTests
            {
                {{baseMember}}
            }

            [TestClass]
            public class DerivedTests : BaseTests
            {
                {{derivedConstructor}}
                public CancellationToken? Received { get; private set; }
                private void Capture(CancellationToken token = default) => Received = token;

                [TestMethod]
                public void Run() => Capture();
            }
            """;
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(workspace, source);
        Diagnostic diagnostic = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.AnalyzeAsync(document, new FlowTestContextCancellationTokenAnalyzer()));
        CodeAction action = Assert.ContainsSingle(await AnalyzerContinuationTestHelpers.GetActionsAsync(document, diagnostic, new FlowTestContextCancellationTokenFixer()));
        Document fixedDocument = await AnalyzerContinuationTestHelpers.ApplyAsync(document, action);
        Compilation compilation = (await fixedDocument.Project.GetCompilationAsync())!;
#if NETFRAMEWORK
        // The analyzer harness uses .NET reference assemblies, but the emitted fixture must run on this CLR.
        compilation = compilation.WithReferences(
            MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
            MetadataReference.CreateFromFile(typeof(TestContext).Assembly.Location));
#endif
        using var stream = new MemoryStream();
        Microsoft.CodeAnalysis.Emit.EmitResult result = compilation.Emit(stream);
        Assert.IsTrue(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        // Mirror the adapter's constructor and public property injection using this test's live context.
        Type type = Assembly.Load(stream.ToArray()).GetType("DerivedTests", throwOnError: true)!;
        object instance = Activator.CreateInstance(type, derivedConstructor.Length == 0 ? [] : [TestContext])!;
        type.GetProperty(nameof(TestContext))?.SetValue(instance, TestContext);
        type.GetMethod("Run")!.Invoke(instance, null);
        Assert.AreEqual(TestContext.CancellationToken, (CancellationToken?)type.GetProperty("Received")!.GetValue(instance));
    }
}
