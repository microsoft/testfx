// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.AssertionArgsShouldBePassedInCorrectOrderAnalyzer,
    MSTest.Analyzers.AssertionArgsShouldBePassedInCorrectOrderFixer>;

namespace MSTest.Analyzers.UnitTests;

[TestClass]
public sealed class AssertionArgsShouldBePassedInCorrectOrderAnalyzerTests
{
    [TestMethod]
    public async Task WhenUsingLiterals()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Collections.Generic;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";
                    bool b = true;
                    int i = 42;

                    [|Assert.AreEqual(s, "")|];
                    [|Assert.AreEqual(b, true)|];
                    [|Assert.AreEqual(i, 1)|];

                    [|Assert.AreNotEqual(s, "")|];
                    [|Assert.AreNotEqual(b, true)|];
                    [|Assert.AreNotEqual(i, 1)|];

                    [|Assert.AreSame(s, "")|];
                    [|Assert.AreSame(b, true)|];
                    [|Assert.AreSame(i, 1)|];

                    [|Assert.AreNotSame(s, "")|];
                    [|Assert.AreNotSame(b, true)|];
                    [|Assert.AreNotSame(i, 1)|];

                    [|Assert.AreEqual(s, "", EqualityComparer<string>.Default)|];
                    [|Assert.AreEqual(s, "", "some message")|];
                    [|Assert.AreEqual(s, "", EqualityComparer<string>.Default, "some message")|];

                    [|Assert.AreNotEqual(s, "", EqualityComparer<string>.Default)|];
                    [|Assert.AreNotEqual(s, "", "some message")|];
                    [|Assert.AreNotEqual(s, "", EqualityComparer<string>.Default, "some message")|];

                    [|Assert.AreSame(s, "", "some message")|];
                }

                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    bool b = true;
                    int i = 42;

                    Assert.AreEqual("", s);
                    Assert.AreEqual(true, b);
                    Assert.AreEqual(1, i);

                    Assert.AreNotEqual("", s);
                    Assert.AreNotEqual(true, b);
                    Assert.AreNotEqual(1, i);

                    Assert.AreSame("", s);
                    Assert.AreSame(true, b);
                    Assert.AreSame(1, i);

                    Assert.AreNotSame("", s);
                    Assert.AreNotSame(true, b);
                    Assert.AreNotSame(1, i);
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Collections.Generic;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";
                    bool b = true;
                    int i = 42;

                    Assert.AreEqual("", s);
                    Assert.AreEqual(true, b);
                    Assert.AreEqual(1, i);

                    Assert.AreNotEqual("", s);
                    Assert.AreNotEqual(true, b);
                    Assert.AreNotEqual(1, i);

                    Assert.AreSame("", s);
                    Assert.AreSame(true, b);
                    Assert.AreSame(1, i);

                    Assert.AreNotSame("", s);
                    Assert.AreNotSame(true, b);
                    Assert.AreNotSame(1, i);

                    Assert.AreEqual("", s, EqualityComparer<string>.Default);
                    Assert.AreEqual("", s, "some message");
                    Assert.AreEqual("", s, EqualityComparer<string>.Default, "some message");

                    Assert.AreNotEqual("", s, EqualityComparer<string>.Default);
                    Assert.AreNotEqual("", s, "some message");
                    Assert.AreNotEqual("", s, EqualityComparer<string>.Default, "some message");

                    Assert.AreSame("", s, "some message");
                }

                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    bool b = true;
                    int i = 42;

                    Assert.AreEqual("", s);
                    Assert.AreEqual(true, b);
                    Assert.AreEqual(1, i);

                    Assert.AreNotEqual("", s);
                    Assert.AreNotEqual(true, b);
                    Assert.AreNotEqual(1, i);

                    Assert.AreSame("", s);
                    Assert.AreSame(true, b);
                    Assert.AreSame(1, i);

                    Assert.AreNotSame("", s);
                    Assert.AreNotSame(true, b);
                    Assert.AreNotSame(1, i);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task WhenUsingLiteralsAndHaveConversion_Diagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Collections.Generic;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    string s = null;
                    [|Assert.AreEqual(s?.Length, 0)|];
                    [|Assert.AreEqual<int?>(s.Length, 0)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Collections.Generic;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    string s = null;
                    Assert.AreEqual(0, s?.Length);
                    Assert.AreEqual<int?>(0, s.Length);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task WhenBothAreLiterals_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System.Collections.Generic;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    Assert.AreEqual(0, 0);
                    Assert.AreEqual(0, 1);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task LiteralUsingNamedArgument()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";
                    bool b = true;
                    int i = 42;

                    [|Assert.AreEqual(message: "message", actual: "", expected: s)|];
                    [|Assert.AreEqual(actual: true, expected: b)|];
                    [|Assert.AreEqual(actual: 1, expected: i)|];

                    [|Assert.AreNotEqual(message: "message", actual: "", notExpected: s)|];
                    [|Assert.AreNotEqual(actual: true, notExpected: b)|];
                    [|Assert.AreNotEqual(actual: 1, notExpected: i)|];

                    [|Assert.AreSame(actual: "", expected: s)|];
                    [|Assert.AreSame(actual: true, expected: b)|];
                    [|Assert.AreSame(actual: 1, expected: i)|];

                    [|Assert.AreNotSame(actual: "", notExpected: s)|];
                    [|Assert.AreNotSame(actual: true, notExpected: b)|];
                    [|Assert.AreNotSame(actual: 1, notExpected: i)|];

                    [|Assert.AreEqual(expected: s, "")|];
                    [|Assert.AreEqual(s, actual: "")|];
                }

                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    bool b = true;
                    int i = 42;

                    Assert.AreEqual(message: "message", actual: s, expected: "");
                    Assert.AreEqual(actual: b, expected: true);
                    Assert.AreEqual(actual: i, expected: 1);

                    Assert.AreNotEqual(actual: s, notExpected: "");
                    Assert.AreNotEqual(actual: b, notExpected: true);
                    Assert.AreNotEqual(actual: i, notExpected: 1);

                    Assert.AreSame(actual: s, expected: "");
                    Assert.AreSame(actual: b, expected: true);
                    Assert.AreSame(actual: i, expected: 1);

                    Assert.AreNotSame(actual: s, notExpected: "");
                    Assert.AreNotSame(actual: b, notExpected: true);
                    Assert.AreNotSame(actual: i, notExpected: 1);

                    Assert.AreEqual(expected: "", s);
                    Assert.AreEqual("", actual: s);
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";
                    bool b = true;
                    int i = 42;

                    Assert.AreEqual(message: "message", actual: s, expected: "");
                    Assert.AreEqual(actual: b, expected: true);
                    Assert.AreEqual(actual: i, expected: 1);

                    Assert.AreNotEqual(message: "message", actual: s, notExpected: "");
                    Assert.AreNotEqual(actual: b, notExpected: true);
                    Assert.AreNotEqual(actual: i, notExpected: 1);

                    Assert.AreSame(actual: s, expected: "");
                    Assert.AreSame(actual: b, expected: true);
                    Assert.AreSame(actual: i, expected: 1);

                    Assert.AreNotSame(actual: s, notExpected: "");
                    Assert.AreNotSame(actual: b, notExpected: true);
                    Assert.AreNotSame(actual: i, notExpected: 1);

                    Assert.AreEqual(expected: "", s);
                    Assert.AreEqual("", actual: s);
                }

                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    bool b = true;
                    int i = 42;

                    Assert.AreEqual(message: "message", actual: s, expected: "");
                    Assert.AreEqual(actual: b, expected: true);
                    Assert.AreEqual(actual: i, expected: 1);

                    Assert.AreNotEqual(actual: s, notExpected: "");
                    Assert.AreNotEqual(actual: b, notExpected: true);
                    Assert.AreNotEqual(actual: i, notExpected: 1);

                    Assert.AreSame(actual: s, expected: "");
                    Assert.AreSame(actual: b, expected: true);
                    Assert.AreSame(actual: i, expected: 1);

                    Assert.AreNotSame(actual: s, notExpected: "");
                    Assert.AreNotSame(actual: b, notExpected: true);
                    Assert.AreNotSame(actual: i, notExpected: 1);

                    Assert.AreEqual(expected: "", s);
                    Assert.AreEqual("", actual: s);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task ConstantValue()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private const string constString = "";
                private const int constInt = 42;

                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";
                    const string localConstString = "";
                    int i = 42;
                    const int localConstInt = 42;

                    [|Assert.AreEqual(s, constString)|];
                    [|Assert.AreEqual(s, localConstString)|];
                    [|Assert.AreEqual(i, constInt)|];
                    [|Assert.AreEqual(i, localConstInt)|];

                    [|Assert.AreNotEqual(s, constString)|];
                    [|Assert.AreNotEqual(s, localConstString)|];
                    [|Assert.AreNotEqual(i, constInt)|];
                    [|Assert.AreNotEqual(i, localConstInt)|];

                    [|Assert.AreSame(s, constString)|];
                    [|Assert.AreSame(s, localConstString)|];
                    [|Assert.AreSame(i, constInt)|];
                    [|Assert.AreSame(i, localConstInt)|];

                    [|Assert.AreNotSame(s, constString)|];
                    [|Assert.AreNotSame(s, localConstString)|];
                    [|Assert.AreNotSame(i, constInt)|];
                    [|Assert.AreNotSame(i, localConstInt)|];
                }

                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    const string localConstString = "";
                    int i = 42;
                    const int localConstInt = 42;

                    Assert.AreEqual(constString, s);
                    Assert.AreEqual(localConstString, s);
                    Assert.AreEqual(constInt, i);
                    Assert.AreEqual(localConstInt, i);

                    Assert.AreNotEqual(constString, s);
                    Assert.AreNotEqual(localConstString, s);
                    Assert.AreNotEqual(constInt, i);
                    Assert.AreNotEqual(localConstInt, i);

                    Assert.AreSame(constString, s);
                    Assert.AreSame(localConstString, s);
                    Assert.AreSame(constInt, i);
                    Assert.AreSame(localConstInt, i);

                    Assert.AreNotSame(constString, s);
                    Assert.AreNotSame(localConstString, s);
                    Assert.AreNotSame(constInt, i);
                    Assert.AreNotSame(localConstInt, i);
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private const string constString = "";
                private const int constInt = 42;

                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";
                    const string localConstString = "";
                    int i = 42;
                    const int localConstInt = 42;

                    Assert.AreEqual(constString, s);
                    Assert.AreEqual(localConstString, s);
                    Assert.AreEqual(constInt, i);
                    Assert.AreEqual(localConstInt, i);

                    Assert.AreNotEqual(constString, s);
                    Assert.AreNotEqual(localConstString, s);
                    Assert.AreNotEqual(constInt, i);
                    Assert.AreNotEqual(localConstInt, i);

                    Assert.AreSame(constString, s);
                    Assert.AreSame(localConstString, s);
                    Assert.AreSame(constInt, i);
                    Assert.AreSame(localConstInt, i);

                    Assert.AreNotSame(constString, s);
                    Assert.AreNotSame(localConstString, s);
                    Assert.AreNotSame(constInt, i);
                    Assert.AreNotSame(localConstInt, i);
                }

                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    const string localConstString = "";
                    int i = 42;
                    const int localConstInt = 42;

                    Assert.AreEqual(constString, s);
                    Assert.AreEqual(localConstString, s);
                    Assert.AreEqual(constInt, i);
                    Assert.AreEqual(localConstInt, i);

                    Assert.AreNotEqual(constString, s);
                    Assert.AreNotEqual(localConstString, s);
                    Assert.AreNotEqual(constInt, i);
                    Assert.AreNotEqual(localConstInt, i);

                    Assert.AreSame(constString, s);
                    Assert.AreSame(localConstString, s);
                    Assert.AreSame(constInt, i);
                    Assert.AreSame(localConstInt, i);

                    Assert.AreNotSame(constString, s);
                    Assert.AreNotSame(localConstString, s);
                    Assert.AreNotSame(constInt, i);
                    Assert.AreNotSame(localConstInt, i);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task ActualAsLocalVariableOrNot()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private string fieldString = "";
                private int fieldInt = 42;

                internal string PropertyString { get; set; } = "";
                internal int PropertyInt { get; set; } = 42;

                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    int i = 42;

                    Assert.AreEqual(fieldString, s);
                    Assert.AreEqual(PropertyString, s);
                    Assert.AreEqual(fieldInt, i);
                    Assert.AreEqual(PropertyInt, i);
                    Assert.AreEqual(s, fieldString);
                    Assert.AreEqual(s, PropertyString);
                    Assert.AreEqual(i, fieldInt);
                    Assert.AreEqual(i, PropertyInt);

                    Assert.AreNotEqual(fieldString, s);
                    Assert.AreNotEqual(PropertyString, s);
                    Assert.AreNotEqual(fieldInt, i);
                    Assert.AreNotEqual(PropertyInt, i);
                    Assert.AreNotEqual(s, fieldString);
                    Assert.AreNotEqual(s, PropertyString);
                    Assert.AreNotEqual(i, fieldInt);
                    Assert.AreNotEqual(i, PropertyInt);

                    Assert.AreSame(fieldString, s);
                    Assert.AreSame(PropertyString, s);
                    Assert.AreSame(fieldInt, i);
                    Assert.AreSame(PropertyInt, i);
                    Assert.AreSame(s, fieldString);
                    Assert.AreSame(s, PropertyString);
                    Assert.AreSame(i, fieldInt);
                    Assert.AreSame(i, PropertyInt);

                    Assert.AreNotSame(fieldString, s);
                    Assert.AreNotSame(PropertyString, s);
                    Assert.AreNotSame(fieldInt, i);
                    Assert.AreNotSame(PropertyInt, i);
                    Assert.AreNotSame(s, fieldString);
                    Assert.AreNotSame(s, PropertyString);
                    Assert.AreNotSame(i, fieldInt);
                    Assert.AreNotSame(i, PropertyInt);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            code);
    }

    [TestMethod]
    public async Task ActualOrExpectedPrefix()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private string _expectedString = "";
                private string ExpectedString { get; } = "";

                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";
                    string actualString = "";
                    string expectedString = "";
                    object o = 42;
                    object actualObject = 42;
                    object expectedObject = 42;

                    [|Assert.AreEqual(actualString, s)|];
                    [|Assert.AreEqual(s, expectedString)|];
                    [|Assert.AreEqual(actualString, expectedString)|];
                    [|Assert.AreEqual(s, _expectedString)|];
                    [|Assert.AreEqual(s, ExpectedString)|];
                    [|Assert.AreEqual(actualObject, o)|];
                    [|Assert.AreEqual(o, expectedObject)|];
                    [|Assert.AreEqual(actualObject, expectedObject)|];

                    [|Assert.AreNotEqual(actualString, s)|];
                    [|Assert.AreNotEqual(s, expectedString)|];
                    [|Assert.AreNotEqual(actualString, expectedString)|];
                    [|Assert.AreNotEqual(s, _expectedString)|];
                    [|Assert.AreNotEqual(s, ExpectedString)|];
                    [|Assert.AreNotEqual(actualObject, o)|];
                    [|Assert.AreNotEqual(o, expectedObject)|];
                    [|Assert.AreNotEqual(actualObject, expectedObject)|];

                    [|Assert.AreSame(actualString, s)|];
                    [|Assert.AreSame(s, expectedString)|];
                    [|Assert.AreSame(actualString, expectedString)|];
                    [|Assert.AreSame(s, _expectedString)|];
                    [|Assert.AreSame(s, ExpectedString)|];
                    [|Assert.AreSame(actualObject, o)|];
                    [|Assert.AreSame(o, expectedObject)|];
                    [|Assert.AreSame(actualObject, expectedObject)|];

                    [|Assert.AreNotSame(actualString, s)|];
                    [|Assert.AreNotSame(s, expectedString)|];
                    [|Assert.AreNotSame(actualString, expectedString)|];
                    [|Assert.AreNotSame(s, _expectedString)|];
                    [|Assert.AreNotSame(s, ExpectedString)|];
                    [|Assert.AreNotSame(actualObject, o)|];
                    [|Assert.AreNotSame(o, expectedObject)|];
                    [|Assert.AreNotSame(actualObject, expectedObject)|];
                }

                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    string actualString = "";
                    string expectedString = "";
                    object o = 42;
                    object actualObject = 42;
                    object expectedObject = 42;

                    Assert.AreEqual(expectedString, s);
                    Assert.AreEqual(s, actualString);
                    Assert.AreEqual(expectedString, actualString);
                    Assert.AreEqual(expectedObject, o);
                    Assert.AreEqual(o, actualObject);
                    Assert.AreEqual(expectedObject, actualObject);

                    Assert.AreNotEqual(expectedString, s);
                    Assert.AreNotEqual(s, actualString);
                    Assert.AreNotEqual(expectedString, actualString);
                    Assert.AreNotEqual(expectedObject, o);
                    Assert.AreNotEqual(o, actualObject);
                    Assert.AreNotEqual(expectedObject, actualObject);

                    Assert.AreSame(expectedString, s);
                    Assert.AreSame(s, actualString);
                    Assert.AreSame(expectedString, actualString);
                    Assert.AreSame(expectedObject, o);
                    Assert.AreSame(o, actualObject);
                    Assert.AreSame(expectedObject, actualObject);

                    Assert.AreNotSame(expectedString, s);
                    Assert.AreNotSame(s, actualString);
                    Assert.AreNotSame(expectedString, actualString);
                    Assert.AreNotSame(expectedObject, o);
                    Assert.AreNotSame(o, actualObject);
                    Assert.AreNotSame(expectedObject, actualObject);
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private string _expectedString = "";
                private string ExpectedString { get; } = "";

                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";
                    string actualString = "";
                    string expectedString = "";
                    object o = 42;
                    object actualObject = 42;
                    object expectedObject = 42;

                    Assert.AreEqual(s, actualString);
                    Assert.AreEqual(expectedString, s);
                    Assert.AreEqual(expectedString, actualString);
                    Assert.AreEqual(_expectedString, s);
                    Assert.AreEqual(ExpectedString, s);
                    Assert.AreEqual(o, actualObject);
                    Assert.AreEqual(expectedObject, o);
                    Assert.AreEqual(expectedObject, actualObject);

                    Assert.AreNotEqual(s, actualString);
                    Assert.AreNotEqual(expectedString, s);
                    Assert.AreNotEqual(expectedString, actualString);
                    Assert.AreNotEqual(_expectedString, s);
                    Assert.AreNotEqual(ExpectedString, s);
                    Assert.AreNotEqual(o, actualObject);
                    Assert.AreNotEqual(expectedObject, o);
                    Assert.AreNotEqual(expectedObject, actualObject);

                    Assert.AreSame(s, actualString);
                    Assert.AreSame(expectedString, s);
                    Assert.AreSame(expectedString, actualString);
                    Assert.AreSame(_expectedString, s);
                    Assert.AreSame(ExpectedString, s);
                    Assert.AreSame(o, actualObject);
                    Assert.AreSame(expectedObject, o);
                    Assert.AreSame(expectedObject, actualObject);

                    Assert.AreNotSame(s, actualString);
                    Assert.AreNotSame(expectedString, s);
                    Assert.AreNotSame(expectedString, actualString);
                    Assert.AreNotSame(_expectedString, s);
                    Assert.AreNotSame(ExpectedString, s);
                    Assert.AreNotSame(o, actualObject);
                    Assert.AreNotSame(expectedObject, o);
                    Assert.AreNotSame(expectedObject, actualObject);
                }

                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    string actualString = "";
                    string expectedString = "";
                    object o = 42;
                    object actualObject = 42;
                    object expectedObject = 42;

                    Assert.AreEqual(expectedString, s);
                    Assert.AreEqual(s, actualString);
                    Assert.AreEqual(expectedString, actualString);
                    Assert.AreEqual(expectedObject, o);
                    Assert.AreEqual(o, actualObject);
                    Assert.AreEqual(expectedObject, actualObject);

                    Assert.AreNotEqual(expectedString, s);
                    Assert.AreNotEqual(s, actualString);
                    Assert.AreNotEqual(expectedString, actualString);
                    Assert.AreNotEqual(expectedObject, o);
                    Assert.AreNotEqual(o, actualObject);
                    Assert.AreNotEqual(expectedObject, actualObject);

                    Assert.AreSame(expectedString, s);
                    Assert.AreSame(s, actualString);
                    Assert.AreSame(expectedString, actualString);
                    Assert.AreSame(expectedObject, o);
                    Assert.AreSame(o, actualObject);
                    Assert.AreSame(expectedObject, actualObject);

                    Assert.AreNotSame(expectedString, s);
                    Assert.AreNotSame(s, actualString);
                    Assert.AreNotSame(expectedString, actualString);
                    Assert.AreNotSame(expectedObject, o);
                    Assert.AreNotSame(o, actualObject);
                    Assert.AreNotSame(expectedObject, actualObject);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task MethodCalls()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void Compliant()
                {
                    string s = "";
                    int i = 42;

                    Assert.AreEqual(GetString(), s);
                    Assert.AreEqual(s, GetString());
                    Assert.AreEqual(GetInt(), i);
                    Assert.AreEqual(i, GetInt());

                    Assert.AreNotEqual(GetString(), s);
                    Assert.AreNotEqual(s, GetString());
                    Assert.AreNotEqual(GetInt(), i);
                    Assert.AreNotEqual(i, GetInt());

                    Assert.AreSame(GetString(), s);
                    Assert.AreSame(s, GetString());
                    Assert.AreSame(GetInt(), i);
                    Assert.AreSame(i, GetInt());

                    Assert.AreNotSame(GetString(), s);
                    Assert.AreNotSame(s, GetString());
                    Assert.AreNotSame(GetInt(), i);
                    Assert.AreNotSame(i, GetInt());
                }

                private string GetString() => "";
                private int GetInt() => 42;
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            code);
    }

    [TestMethod]
    public async Task LiteralWithExpectedNamedProperty_ShouldNotFlag()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                public class TestObject
                {
                    public string ExpectedValue { get; set; } = "";
                    public int expectedCount { get; set; } = 0;
                    public bool _expectedFlag { get; set; } = false;
                }

                [TestMethod]
                public void Compliant()
                {
                    var obj = new TestObject();

                    // These should NOT be flagged - comparing literals to properties with "expected" names is correct
                    Assert.AreEqual("value1", obj.ExpectedValue);
                    Assert.AreEqual(42, obj.expectedCount);
                    Assert.AreEqual(true, obj._expectedFlag);
                    Assert.AreEqual<object>(obj._expectedFlag, obj._expectedFlag);
                    Assert.AreEqual<object>(obj.ExpectedValue, obj._expectedFlag);

                    Assert.AreNotEqual("value2", obj.ExpectedValue);
                    Assert.AreNotEqual(24, obj.expectedCount);
                    Assert.AreNotEqual(false, obj._expectedFlag);

                    Assert.AreSame("value3", obj.ExpectedValue);
                    Assert.AreNotSame("value4", obj.ExpectedValue);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task ConstantWithExpectedNamedProperty_ShouldNotFlag()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                private const string EXPECTED_CONSTANT = "test";

                public class TestObject
                {
                    public string ExpectedValue { get; set; } = "";
                    public string expectedResult { get; set; } = "";
                }

                [TestMethod]
                public void Compliant()
                {
                    var obj = new TestObject();

                    // These should NOT be flagged - comparing constants to properties with "expected" names is correct
                    Assert.AreEqual(EXPECTED_CONSTANT, obj.ExpectedValue);
                    Assert.AreNotEqual(EXPECTED_CONSTANT, obj.expectedResult);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task TypeOfExpressions()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;
            using System.IO;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    Type actualType = typeof(string);
                    Exception exception = new IOException();

                    // These should be flagged - typeof() expressions should be treated as constants
                    [|Assert.AreEqual(actualType, typeof(string))|];
                    [|Assert.AreEqual(exception.GetType(), typeof(IOException))|];
                    [|Assert.AreNotEqual(actualType, typeof(int))|];
                    [|Assert.AreSame(actualType, typeof(string))|];
                    [|Assert.AreNotSame(actualType, typeof(int))|];
                }

                [TestMethod]
                public void Compliant()
                {
                    Type actualType = typeof(string);
                    Exception exception = new IOException();

                    // These are correct - typeof() expressions as expected values
                    Assert.AreEqual(typeof(string), actualType);
                    Assert.AreEqual(typeof(IOException), exception.GetType());
                    Assert.AreNotEqual(typeof(int), actualType);
                    Assert.AreSame(typeof(string), actualType);
                    Assert.AreNotSame(typeof(int), actualType);
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;
            using System.IO;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    Type actualType = typeof(string);
                    Exception exception = new IOException();

                    // These should be flagged - typeof() expressions should be treated as constants
                    Assert.AreEqual(typeof(string), actualType);
                    Assert.AreEqual(typeof(IOException), exception.GetType());
                    Assert.AreNotEqual(typeof(int), actualType);
                    Assert.AreSame(typeof(string), actualType);
                    Assert.AreNotSame(typeof(int), actualType);
                }

                [TestMethod]
                public void Compliant()
                {
                    Type actualType = typeof(string);
                    Exception exception = new IOException();

                    // These are correct - typeof() expressions as expected values
                    Assert.AreEqual(typeof(string), actualType);
                    Assert.AreEqual(typeof(IOException), exception.GetType());
                    Assert.AreNotEqual(typeof(int), actualType);
                    Assert.AreSame(typeof(string), actualType);
                    Assert.AreNotSame(typeof(int), actualType);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task TypeOfExpressionsAndConstants_ShouldNotFlag()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void Compliant()
                {
                    // When both are typeof() expressions, don't flag
                    Assert.AreEqual(typeof(string), typeof(string));
                    Assert.AreEqual(typeof(int), typeof(int));
                    Assert.AreNotEqual(typeof(string), typeof(int));
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task UserDefinedExplicitConversionOperator_ShouldNotFlag()
    {
        string code = """
            #nullable enable
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            [TestClass]
            public class MyTestClass
            {
                private sealed class Foo : IEquatable<Foo>
                {
                    private readonly string _value;
                    public Foo(string value) { _value = value; }
                    public static explicit operator Foo(string s) => new Foo(s);
                    public override bool Equals(object? obj) => Equals(obj as Foo);
                    public bool Equals(Foo? other) => other is not null && _value.Equals(other._value);
                    public override int GetHashCode() => HashCode.Combine(_value);
                }

                [TestMethod]
                public void Compliant()
                {
                    // User-defined conversion operator should not be treated as a constant
                    Assert.AreEqual(new Foo("Hello"), (Foo)"Hello");
                    Assert.AreNotEqual(new Foo("Hello"), (Foo)"World");
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task UserDefinedImplicitConversionOperator_ShouldNotFlag()
    {
        string code = """
            #nullable enable
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            [TestClass]
            public class MyTestClass
            {
                private sealed class Bar : IEquatable<Bar>
                {
                    private readonly string _value;
                    public Bar(string value) { _value = value; }
                    public static implicit operator Bar(string s) => new Bar(s);
                    public override bool Equals(object? obj) => Equals(obj as Bar);
                    public bool Equals(Bar? other) => other is not null && _value.Equals(other._value);
                    public override int GetHashCode() => HashCode.Combine(_value);
                }

                [TestMethod]
                public void Compliant()
                {
                    // Implicit user-defined conversion should not be treated as a constant
                    Bar b = "Hello";
                    Assert.AreEqual(new Bar("Hello"), b);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task BuiltInConversionWrappingUserDefined_ShouldNotFlag()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;
            using System;

            [TestClass]
            public class MyTestClass
            {
                private sealed class Foo
                {
                    private readonly string _value;
                    public Foo(string value) { _value = value; }
                    public static explicit operator Foo(string s) => new Foo(s);
                }

                [TestMethod]
                public void Compliant()
                {
                    // A built-in conversion wrapping a user-defined conversion should still stop
                    Assert.AreEqual(new Foo("Hello"), (object)(Foo)"Hello");
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, code);
    }

    [TestMethod]
    public async Task BuiltInCastWithLiteral_ShouldStillFlag()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    long x = 42;

                    // Built-in cast on a literal should still be walked through and flagged
                    [|Assert.AreEqual(x, (long)42)|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    long x = 42;

                    // Built-in cast on a literal should still be walked through and flagged
                    Assert.AreEqual((long)42, x);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(code, fixedCode);
    }

    [TestMethod]
    public async Task WhenUsingLiterals_MultiLineWithDifferentIndentation()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";

                    [|Assert.AreEqual(
                        s,
                        "",
                        "values should match")|];
                }
            }
            """;

        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void NonCompliant()
                {
                    string s = "";

                    Assert.AreEqual(
                        "", s, "values should match");
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            fixedCode);
    }

    [TestMethod]
    public async Task UnsupportedAssertMethodWithExpectedAndActualParameters_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            [TestClass]
            public class MyTestClass
            {
                [TestMethod]
                public void Compliant()
                {
                    int[] actual = new[] { 1 };
                    int[] other = new[] { 1 };
                    Assert.AreSequenceEqual(actual, other);
                    Assert.AreNotSequenceEqual(actual, other);
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }
}
