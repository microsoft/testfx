// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis.Testing;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.UseProperAssertMethodsAnalyzer,
    MSTest.Analyzers.UseProperAssertMethodsFixer>;

namespace MSTest.Analyzers.Test;

/// <summary>
/// Pins the exact API shapes and operand forms that <see cref="UseProperAssertMethodsAnalyzer"/> accepts or rejects
/// for its newer suggestions (type checks, reference equality, regular expressions) and a few collection/equality edge cases.
/// </summary>
[TestClass]
public sealed class UseProperAssertMethodsAnalyzerMutationTests
{
    #region Replacement API shape checks (custom Assert)

    [TestMethod]
    [DataRow("public static void IsNotInstanceOfType<T>(object value, string message = \"\") { }", true, DisplayName = "Generic object/optional message")]
    [DataRow("public void IsNotInstanceOfType<T>(object value, string message = \"\") { }", false, DisplayName = "Instance method")]
    [DataRow("public static void IsNotInstanceOfType(object value, string message = \"\") { }", false, DisplayName = "Non-generic")]
    [DataRow("public static void IsNotInstanceOfType<T>(string value, string message = \"\") { }", false, DisplayName = "String value")]
    [DataRow("public static void IsNotInstanceOfType<T>(object value, object message = null) { }", false, DisplayName = "Object message")]
    [DataRow("public static void IsNotInstanceOfType<T>(object value, string message) { }", false, DisplayName = "Required message")]
    [DataRow("public static void IsNotInstanceOfType<T>(object value) { }", false, DisplayName = "No message")]
    public async Task IsNotInstanceOfType_RequiresStaticGenericObjectOverloadWithOptionalMessage(string member, bool expectDiagnostic)
        => await VerifyCustomAssertAsync(member, "Assert.IsFalse(x is string)", expectDiagnostic ? ("IsNotInstanceOfType", "IsFalse") : null);

    [TestMethod]
    [DataRow("public static void IsInstanceOfType(object value, Type expectedType) { }", "", true, DisplayName = "Two parameters, no message")]
    [DataRow("public static void IsInstanceOfType(object value, Type expectedType) { }", ", \"m\"", false, DisplayName = "Two parameters, message")]
    [DataRow("public void IsInstanceOfType(object value, Type expectedType) { }", "", false, DisplayName = "Instance method")]
    [DataRow("public static void IsInstanceOfType<T>(object value, Type expectedType) { }", "", false, DisplayName = "Generic")]
    [DataRow("public static void IsInstanceOfType(object value, Type expectedType, object message = null) { }", ", \"m\"", false, DisplayName = "Object message")]
    [DataRow("public static void IsInstanceOfType(object value, Type expectedType, string other = null) { }", ", \"m\"", false, DisplayName = "Message parameter misnamed")]
    [DataRow("public static void IsInstanceOfType(object value, Type expectedType, string message) { }", ", \"m\"", true, DisplayName = "Required message, message")]
    [DataRow("public static void IsInstanceOfType(object value, Type expectedType, string message) { }", "", false, DisplayName = "Required message, no message")]
    [DataRow("public static void IsInstanceOfType(object value, Type expectedType, int a = 0) { }", "", true, DisplayName = "Extra optional parameter")]
    [DataRow("public static void IsInstanceOfType(object value, Type expectedType, int a = 0, params int[] rest) { }", "", false, DisplayName = "Trailing params parameter")]
    [DataRow("public static void IsInstanceOfType(object val, Type expectedType) { }", "", false, DisplayName = "Value misnamed")]
    [DataRow("public static void IsInstanceOfType(object value, Type type) { }", "", false, DisplayName = "Type misnamed")]
    [DataRow("public static void IsInstanceOfType(string value, Type expectedType) { }", "", false, DisplayName = "String value")]
    [DataRow("public static void IsInstanceOfType(object value, Version expectedType) { }", "", false, DisplayName = "Type parameter not System.Type")]
    [DataRow("public static void IsInstanceOfType(object value, My.Type expectedType) { }", "", false, DisplayName = "Type outside System")]
    public async Task IsInstanceOfType_RequiresNamedNonGenericOverloadMatchingMessageUsage(string member, string messageArgument, bool expectDiagnostic)
        => await VerifyCustomAssertAsync(member, $"Assert.IsTrue(x is string{messageArgument})", expectDiagnostic ? ("IsInstanceOfType", "IsTrue") : null);

    [TestMethod]
    [DataRow("public static void AreSame(object expected, object actual, string message = \"\") { }", true, DisplayName = "Object overload")]
    [DataRow("public static void AreSame<T>(T expected, T actual, string message = \"\") { }", true, DisplayName = "Generic overload")]
    [DataRow("public void AreSame(object expected, object actual, string message = \"\") { }", false, DisplayName = "Instance method")]
    [DataRow("public static void AreSame<T>(object expected, T actual, string message = \"\") { }", false, DisplayName = "Generic, first not T")]
    [DataRow("public static void AreSame<T>(T expected, object actual, string message = \"\") { }", false, DisplayName = "Generic, second not T")]
    [DataRow("public static void AreSame<T>(object expected, object actual, string message = \"\") { }", false, DisplayName = "Generic, no T parameter")]
    [DataRow("public static void AreSame(string expected, object actual, string message = \"\") { }", false, DisplayName = "First not object")]
    [DataRow("public static void AreSame(object expected, string actual, string message = \"\") { }", false, DisplayName = "Second not object")]
    [DataRow("public static void AreSame(object expected, object actual, string message) { }", false, DisplayName = "Required message")]
    [DataRow("public static void AreSame(object expected, object actual, int message = 0) { }", false, DisplayName = "Message not string")]
    [DataRow("public static void AreSame(object expected, object actual) { }", false, DisplayName = "No message")]
    public async Task AreSame_RequiresStaticObjectOrSingleTypeParameterOverloadWithOptionalMessage(string member, bool expectDiagnostic)
        => await VerifyCustomAssertAsync(member, "Assert.IsTrue(object.ReferenceEquals(x, y))", expectDiagnostic ? ("AreSame", "IsTrue") : null);

    [TestMethod]
    [DataRow("public static void MatchesRegex(string pattern, string value, string message = \"\") { }", "Regex.IsMatch(s, \"a\")", true, DisplayName = "String pattern, static IsMatch")]
    [DataRow("public static void MatchesRegex(string pattern, string value, string message = \"\") { }", "regex.IsMatch(s)", false, DisplayName = "String pattern, instance IsMatch")]
    [DataRow("public static void MatchesRegex(Regex pattern, string value, string message = \"\") { }", "Regex.IsMatch(s, \"a\")", false, DisplayName = "Regex pattern, static IsMatch")]
    [DataRow("public static void MatchesRegex(Regex pattern, string value, string message = \"\") { }", "regex.IsMatch(s)", true, DisplayName = "Regex pattern, instance IsMatch")]
    [DataRow("public void MatchesRegex(string pattern, string value, string message = \"\") { }", "Regex.IsMatch(s, \"a\")", false, DisplayName = "Instance method")]
    [DataRow("public static void MatchesRegex<T>(string pattern, string value, string message = \"\") { }", "Regex.IsMatch(s, \"a\")", false, DisplayName = "Generic")]
    [DataRow("public static void MatchesRegex(string pattern, string value) { }", "Regex.IsMatch(s, \"a\")", false, DisplayName = "No message")]
    [DataRow("public static void MatchesRegex(string pattern, object value, string message = \"\") { }", "Regex.IsMatch(s, \"a\")", false, DisplayName = "Value not string")]
    [DataRow("public static void MatchesRegex(string pattern, string value, object message = null) { }", "Regex.IsMatch(s, \"a\")", false, DisplayName = "Message not string")]
    [DataRow("public static void MatchesRegex(string pattern, string value, string message) { }", "Regex.IsMatch(s, \"a\")", false, DisplayName = "Required message")]
    public async Task MatchesRegex_RequiresStaticOverloadMatchingIsMatchShape(string member, string condition, bool expectDiagnostic)
        => await VerifyCustomAssertAsync(member, $"Assert.IsTrue({condition})", expectDiagnostic ? ("MatchesRegex", "IsTrue") : null);

    [TestMethod]
    [DataRow("Assert.IsTrue(object.ReferenceEquals(x, y), \"m\")", true, DisplayName = "Condition and message")]
    [DataRow("Assert.IsTrue(object.ReferenceEquals(x, y), \"m\", 1)", false, DisplayName = "Extra explicit argument")]
    [DataRow("Assert.IsTrue(message: \"m\", condition: object.ReferenceEquals(x, y))", false, DisplayName = "Message evaluated before condition")]
    public async Task NewAssertions_OnlyRewriteConditionAndMessageArguments(string call, bool expectDiagnostic)
        => await VerifyCustomAssertAsync(
            "public static void AreSame(object expected, object actual, string message = \"\") { }",
            call,
            expectDiagnostic ? ("AreSame", "IsTrue") : null,
            isTrueMembers: "public static void IsTrue(bool condition, string message = \"\", object extra = null) { }");

    [TestMethod]
    public async Task HasCountWithTwoParametersAndZero_SuggestsIsEmpty()
        => await VerifyCustomAssertAsync(
            "public static void HasCount<T>(int expected, IEnumerable<T> collection) { }",
            "Assert.HasCount(0, list)",
            ("IsEmpty", "HasCount"));

    #endregion

    #region Operand recognition (real MSTest)

    [TestMethod]
    public async Task ReferenceEqualsWithUnstableArgumentsInSourceOrder_SuggestsAreSame()
        => await VerifyRealAssertAsync(
            "{|#0:Assert.IsTrue(object.ReferenceEquals(GetA(), GetB()))|};",
            ("AreSame", "IsTrue"));

    [TestMethod]
    public async Task ReferenceEqualsWithReorderedStableArguments_SuggestsAreSame()
        => await VerifyRealAssertAsync(
            "{|#0:Assert.IsTrue(object.ReferenceEquals(objB: s, objA: t))|};",
            ("AreSame", "IsTrue"));

    [TestMethod]
    public async Task ReferenceEqualsWithExplicitlyBoxedValue_NoDiagnostic()
        => await VerifyRealAssertAsync("Assert.IsTrue(object.ReferenceEquals((object)1, x));");

    [TestMethod]
    public async Task TypeCheckAgainstUnknownType_NoDiagnostic()
        => await VerifyRealAssertAsync("Assert.IsTrue(x is {|CS0246:Missing|});");

    [TestMethod]
    public async Task RegexIsMatchWithSpanInput_NoDiagnostic()
        => await VerifyRealAssertAsync("Assert.IsTrue(Regex.IsMatch(\"abc\".AsSpan(), \"a\"));");

    [TestMethod]
    public async Task RegexIsMatchWithUserDefinedConversion_NoDiagnostic()
        => await VerifyRealAssertAsync("Assert.IsTrue(Regex.IsMatch(new Wrapper(), \"a\"));");

    [TestMethod]
    public async Task RegexIsMatchOnImplicitThis_NoDiagnostic()
    {
        string code = """
            using System.Text.RegularExpressions;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyRegex : Regex
            {
                public MyRegex() : base("a") { }

                public void Check() => Assert.IsTrue(IsMatch("abc"));
            }
            """;

        await RunAsync(code);
    }

    [TestMethod]
    public async Task RegexIsMatchWithDefaultedPattern_NoDiagnostic()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            namespace System.Text.RegularExpressions
            {
                public class Regex
                {
                    public static bool IsMatch(string input, string pattern = "a") => true;
                }
            }

            public class MyTestClass
            {
                public void MyTestMethod() => Assert.IsTrue(System.Text.RegularExpressions.Regex.IsMatch("abc"));
            }
            """;

        await RunAsync(code);
    }

    [TestMethod]
    public async Task CollectionMutatingMethodWithSingleArgument_NoDiagnostic()
        => await VerifyRealAssertAsync("Assert.IsTrue(list.Remove(1));");

    [TestMethod]
    public async Task NonCountCollectionProperty_NoDiagnostic()
        => await VerifyRealAssertAsync("Assert.AreEqual(0, list.Capacity);");

    [TestMethod]
    public async Task EnumerableAggregateWithPredicate_NoDiagnostic()
        => await VerifyRealAssertAsync("Assert.AreEqual(1, list.Sum(i => i));");

    [TestMethod]
    public async Task UserDefinedEqualityOperatorFromDifferentlySignedFrameworkAssembly_NoDiagnostic()
        => await VerifyRealAssertAsync("Assert.IsTrue(tag == default(System.Formats.Asn1.Asn1Tag));");

    [TestMethod]
    public async Task ConstantPatterns_SuggestAreEqualAndAreNotEqual()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestClass
            {
                public void MyTestMethod(int i)
                {
                    {|#0:Assert.IsTrue(i is 5)|};
                    {|#1:Assert.IsTrue(i is not 5)|};
                }
            }
            """;

        // The code fix currently leaves constant patterns unchanged, so only the diagnostics are pinned here.
        await RunAsync(
            code,
            null,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("AreEqual", "IsTrue"),
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(1).WithArguments("AreNotEqual", "IsTrue"));
    }

    [TestMethod]
    public async Task EnumerableCountWithPredicateCalledStatically_FixesToContainsSingle()
    {
        string code = """
            using System.Collections.Generic;
            using System.Linq;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestClass
            {
                public void MyTestMethod(List<int> list)
                {
                    {|#0:Assert.AreEqual(1, Enumerable.Count(list, x => x == 1), "context")|};
                }
            }
            """;

        string fixedCode = """
            using System.Collections.Generic;
            using System.Linq;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class MyTestClass
            {
                public void MyTestMethod(List<int> list)
                {
                    Assert.ContainsSingle(x => x == 1, list, "context");
                }
            }
            """;

        await RunAsync(code, fixedCode, VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("ContainsSingle", "AreEqual"));
    }

    #endregion

    private static async Task VerifyCustomAssertAsync(
        string member,
        string call,
        (string ProperAssert, string OriginalAssert)? expected,
        string isTrueMembers = "public static void IsTrue(bool condition, string message = \"\") { }")
    {
        string statement = expected is null ? $"{call};" : $"{{|#0:{call}|}};";
        string code = $$"""
            using System;
            using System.Collections.Generic;
            using System.Text.RegularExpressions;

            namespace My
            {
                public class Type { }
            }

            namespace Microsoft.VisualStudio.TestTools.UnitTesting
            {
                public class Assert
                {
                    {{isTrueMembers}}
                    public static void IsFalse(bool condition, string message = "") { }
                    {{member}}
                }

                public class MyTestClass
                {
                    public void MyTestMethod(object x, object y, string s, Regex regex, List<int> list)
                    {
                        {{statement}}
                    }
                }
            }
            """;

        if (expected is { } diagnostic)
        {
            await RunWithoutMSTestAsync(code, VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments(diagnostic.ProperAssert, diagnostic.OriginalAssert));
        }
        else
        {
            await RunWithoutMSTestAsync(code);
        }
    }

    private static async Task VerifyRealAssertAsync(string statement, (string ProperAssert, string OriginalAssert)? expected = null)
    {
        string code = $$"""
            using System;
            using System.Collections.Generic;
            using System.Linq;
            using System.Text.RegularExpressions;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Wrapper
            {
                public static implicit operator string(Wrapper wrapper) => "abc";
            }

            public class MyTestClass
            {
                public void MyTestMethod(object x, string s, string t, List<int> list, System.Formats.Asn1.Asn1Tag tag)
                {
                    {{statement}}
                }

                private static object GetA() => new object();

                private static object GetB() => new object();
            }
            """;

        if (expected is { } diagnostic)
        {
            await RunAsync(code, null, VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments(diagnostic.ProperAssert, diagnostic.OriginalAssert));
        }
        else
        {
            await RunAsync(code);
        }
    }

    private static async Task RunAsync(string code, string? fixedCode = null, params DiagnosticResult[] expected)
        => await RunAsync(new VerifyCS.Test { TestCode = code }, fixedCode, expected);

    private static async Task RunWithoutMSTestAsync(string code, params DiagnosticResult[] expected)
        => await RunAsync(
            new VerifyCS.Test(useMSTestV4: true)
            {
                ReferenceAssemblies = AnalyzerTestReferenceAssemblies.Default,
                TestCode = code,
            },
            null,
            expected);

    private static async Task RunAsync(VerifyCS.Test test, string? fixedCode, DiagnosticResult[] expected)
    {
        if (fixedCode is not null)
        {
            test.FixedCode = fixedCode;
        }

        test.ExpectedDiagnostics.AddRange(expected);
        await test.RunAsync(CancellationToken.None);
    }
}
