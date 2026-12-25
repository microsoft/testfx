// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.PreferDisposeOverTestCleanupAnalyzer,
    MSTest.Analyzers.PreferDisposeOverTestCleanupFixer>;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class PreferDisposeOverTestCleanupAnalyzerTests
{
    [TestMethod]
    public async Task WhenTestClassHasDispose_NoDiagnostic()
    {
        string code = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass : IDisposable
            {
                public void Dispose()
                {
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

#if NET
    [TestMethod]
    public async Task WhenTestClassHasDisposeAsync_NoDiagnostic()
    {
        string code = """
            using System;
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass : IAsyncDisposable
            {
                public ValueTask DisposeAsync()
                {
                    return ValueTask.CompletedTask;
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }
#endif

    [TestMethod]
    public async Task WhenTestClassHasTestCleanup_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestCleanup]
                public void [|MyTestCleanup|]()
                {
                    int x = 1;
                }
            }
            """;
        string fixedCode = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass : IDisposable
            {
                public void Dispose()
                {
                    int x = 1;
                }
            }
            """;
        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenTestClassHasTestCleanup_WithAnotherBaseClass_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            public class LocalBase{}

            [TestClass]
            public class MyTestClass : LocalBase
            {
                [TestCleanup]
                public void [|MyTestCleanup|]()
                {
                }
            }
            """;
        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            public class LocalBase{}

            [TestClass]
            public class MyTestClass : LocalBase, IDisposable
            {
                public void Dispose()
                {
                }
            }
            """;
        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenTestClassHasTestCleanup_AndReimplementsIDisposableAfterAnotherBaseType_DoesNotAddIDisposableAgain()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            public class LocalBase
            {
                public void Dispose()
                {
                }
            }

            [TestClass]
            public class MyTestClass : LocalBase, IDisposable
            {
                [TestCleanup]
                public void [|MyTestCleanup|]()
                {
                    int x = 1;
                }
            }
            """;
        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            public class LocalBase
            {
                public void Dispose()
                {
                }
            }

            [TestClass]
            public class MyTestClass : LocalBase, IDisposable
            {
                public void Dispose()
                {
                    int x = 1;
                }
            }
            """;
        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenTestClassHasTestCleanup_AndHasDispose_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            [TestClass]
            public class MyTestClass : IDisposable
            {
                [TestCleanup]
                public void [|MyTestCleanup|]()
                {
                    int y = 1;
                }

                public void Dispose()
                {
                    int x = 1;
                }
            }
            """;
        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            [TestClass]
            public class MyTestClass : IDisposable
            {
                public void Dispose()
                {
                    int x = 1;
                    int y = 1;
                }
            }
            """;
        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenTestClassHasTestCleanup_AndHasDisposeInAnotherPartial_Diagnostic()
    {
        // This scenario should now work correctly after fixing the codefix
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            public partial class MyTestClass : IDisposable
            {
                public void Dispose()
                {
                    int x = 1;
                }
            }

            [TestClass]
            public partial class MyTestClass
            {
                [TestCleanup]
                public void [|MyTestCleanup|]()
                {
                    int y = 1;
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            public partial class MyTestClass : IDisposable
            {
                public void Dispose()
                {
                    int x = 1;
                    int y = 1;
                }
            }

            [TestClass]
            public partial class MyTestClass
            {
            }
            """;
        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenTestClassHasTestCleanup_AndHasDisposeInAnotherPartialInDifferentFile_Diagnostic()
    {
        var test = new VerifyCS.Test
        {
            TestState =
            {
                Sources =
                {
                    @"
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

public partial class MyTestClass : IDisposable
{
    public void Dispose()
    {
        int x = 1;
    }
}",
                    @"
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public partial class MyTestClass
{
    [TestCleanup]
    public void [|MyTestCleanup|]()
    {
        int y = 1;
    }
}",
                },
            },
            FixedState =
            {
                Sources =
                {
                    @"
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

public partial class MyTestClass : IDisposable
{
    public void Dispose()
    {
        int x = 1;
        int y = 1;
    }
}",
                    @"
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public partial class MyTestClass
{
}",
                },
            },
        };

        await test.RunAsync();
    }

    [TestMethod]
    public async Task WhenTestClassHasTestCleanup_AndHasDisposeInAnotherPartialInDifferentFile_ReversedOrder_Diagnostic()
    {
        var test = new VerifyCS.Test
        {
            TestState =
            {
                Sources =
                {
                    @"
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public partial class MyTestClass
{
    [TestCleanup]
    public void [|MyTestCleanup|]()
    {
        int y = 1;
    }
}",
                    @"
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

public partial class MyTestClass : IDisposable
{
    public void Dispose()
    {
        int x = 1;
    }
}",
                },
            },
            FixedState =
            {
                Sources =
                {
                    @"
using Microsoft.VisualStudio.TestTools.UnitTesting;

[TestClass]
public partial class MyTestClass
{
}",
                    @"
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;

public partial class MyTestClass : IDisposable
{
    public void Dispose()
    {
        int x = 1;
        int y = 1;
    }
}",
                },
            },
        };

        await test.RunAsync();
    }

    [TestMethod]
    public async Task WhenTestClassHasTestCleanupTask_Diagnostic()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            [TestClass]
            public class MyTestClass
            {
                [TestCleanup]
                public Task [|MyTestCleanup|]()
                {
                    int x=1;
                    return Task.CompletedTask;
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

#if NET
    [TestMethod]
    public async Task WhenTestClassHasTestCleanupValueTask_Diagnostic()
    {
        string code = """
            using System.Threading.Tasks;
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            [TestClass]
            public class MyTestClass
            {
                [TestCleanup]
                public ValueTask [|MyTestCleanup|]()
                {
                    return ValueTask.CompletedTask;
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }
#endif

    [TestMethod]
    public async Task WhenTestCleanupMethodInNonTestClass_Diagnostic()
    {
        // The analyzer fires regardless of whether the containing class has [TestClass],
        // and the fixer adds IDisposable to the base list and replaces the method with Dispose().
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyClass
            {
                [TestCleanup]
                public void [|MyCleanup|]()
                {
                    int x = 1;
                }
            }
            """;
        string fixedCode = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyClass : IDisposable
            {
                public void Dispose()
                {
                    int x = 1;
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenTestClassHasTestCleanupWithMultiLineBody_PreservesIndentation()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestCleanup]
                public void [|MyTestCleanup|]()
                {
                    Cleanup(
                        1,
                        2,
                        3);
                }

                private void Cleanup(int a, int b, int c) { }
            }
            """;
        string fixedCode = """
            using System;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass : IDisposable
            {
                public void Dispose()
                {
                    Cleanup(
                        1,
                        2,
                        3);
                }

                private void Cleanup(int a, int b, int c) { }
            }
            """;
        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }
}
