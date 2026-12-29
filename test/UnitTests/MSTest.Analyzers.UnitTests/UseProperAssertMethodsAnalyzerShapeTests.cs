// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Testing;

using VerifyCS = MSTest.Analyzers.Test.CSharpCodeFixVerifier<
    MSTest.Analyzers.UseProperAssertMethodsAnalyzer,
    MSTest.Analyzers.UseProperAssertMethodsFixer>;

namespace MSTest.Analyzers.Test;

/// <summary>
/// Tests the assertion shape checks and less common operand shapes of <see cref="UseProperAssertMethodsAnalyzer"/>,
/// using source-defined <c>Assert</c> types where a specific overload set is required.
/// </summary>
[TestClass]
public sealed class UseProperAssertMethodsAnalyzerShapeTests
{
    [TestMethod]
    public void RuleIsAnEnabledUsageSuggestion()
    {
        DiagnosticDescriptor rule = new UseProperAssertMethodsAnalyzer().SupportedDiagnostics.Single();

        Assert.AreEqual("MSTEST0037", rule.Id);
        Assert.AreEqual(DiagnosticSeverity.Info, rule.DefaultSeverity);
        Assert.AreEqual("Usage", rule.Category);
        Assert.IsTrue(rule.IsEnabledByDefault);
    }

    [TestMethod]
    [DataRow("public static void IsPositive(int value, string message = \"\") { }", DisplayName = "Non-generic")]
    [DataRow("public void IsPositive<T>(T value, string message = \"\") { }", DisplayName = "Instance")]
    [DataRow("internal static void IsPositive<T>(T value, string message = \"\") { }", DisplayName = "Internal")]
    [DataRow("public static void IsPositive<T>(T value) { }", DisplayName = "No message parameter")]
    [DataRow("public static void IsPositive<T>(int value, string message = \"\") { }", DisplayName = "Value is not the type parameter")]
    [DataRow("public static void IsPositive<T>(T value, int message = 0) { }", DisplayName = "Message is not a string")]
    [DataRow("public static void IsPositive<T>(T value, string message) { }", DisplayName = "Message is not optional")]
    [DataRow("public static void IsPositive<T, U>(T value, string message = \"\") { }", DisplayName = "Two type parameters")]
    public async Task WhenSignAssertionShapeIsIncompatible_SuggestsComparisonAssertion(string isPositiveDeclaration)
        => await VerifyWithCustomAssertAsync(
            isPositiveDeclaration,
            "{|#0:Assert.IsTrue(x > 0)|};",
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsGreaterThan", "IsTrue"));

    [TestMethod]
    public async Task WhenOneSignAssertionOverloadIsCompatible_SuggestsSignAssertion()
        => await VerifyWithCustomAssertAsync(
            """
            public static void IsPositive(int value, string message = "") { }
            public static void IsPositive<T>(T value, string message = "") { }
            """,
            "{|#0:Assert.IsTrue(x > 0)|};",
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsPositive", "IsTrue"));

    [TestMethod]
    public async Task WhenRangeAssertionBoundIsNotTheTypeParameter_DoesNotSuggestIsInRange()
        => await VerifyWithCustomAssertAsync(
            "public static void IsInRange<T>(T minValue, int maxValue, T value, string message = \"\") { }",
            "Assert.IsTrue(1 <= x && x <= 5);");

    [TestMethod]
    public async Task WhenRangeAssertionShapeIsCompatible_SuggestsIsInRange()
        => await VerifyWithCustomAssertAsync(
            "public static void IsInRange<T>(T minValue, T maxValue, T value, string message = \"\") { }",
            "{|#0:Assert.IsTrue(1 <= x && x <= 5)|};",
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsInRange", "IsTrue"));

    [TestMethod]
    public async Task WhenOnlyNonGenericIsInstanceOfTypeExists_SuggestsIsInstanceOfType()
        => await VerifyWithCustomAssertAsync(
            "public static void IsInstanceOfType(object value, Type expectedType, string message = \"\") { }",
            "{|#0:Assert.IsTrue(o is string)|};",
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsInstanceOfType", "IsTrue"));

    [TestMethod]
    public async Task WhenOnlyGenericIsNotInstanceOfTypeExists_SuggestsIsNotInstanceOfType()
        => await VerifyWithCustomAssertAsync(
            "public static void IsNotInstanceOfType<T>(object value, string message = \"\") { }",
            "{|#0:Assert.IsFalse(o is string)|};",
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsNotInstanceOfType", "IsFalse"));

    [TestMethod]
    public async Task WhenIsInstanceOfTypeHasNoMessageParameter_SuggestsItOnlyForAssertionsWithoutMessage()
        => await VerifyWithCustomAssertAsync(
            "public static void IsInstanceOfType(object value, Type expectedType) { }",
            """
            {|#0:Assert.IsTrue(o is string)|};
            Assert.IsTrue(o is string, "message");
            """,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsInstanceOfType", "IsTrue"));

    [TestMethod]
    [DataRow("public void ContainsOnly<T>(Func<T, bool> predicate, IEnumerable<T> collection, string message = \"\") { }", DisplayName = "Instance")]
    [DataRow("internal static void ContainsOnly<T>(Func<T, bool> predicate, IEnumerable<T> collection, string message = \"\") { }", DisplayName = "Internal")]
    [DataRow("public static void ContainsOnly(Func<object, bool> predicate, IEnumerable<object> collection, string message = \"\") { }", DisplayName = "Non-generic")]
    [DataRow("public static void ContainsOnly<T>(Func<T, bool> predicate) { }", DisplayName = "Single parameter")]
    [DataRow("public static void ContainsOnly<T>(Predicate<T> predicate, IEnumerable<T> collection, string message = \"\") { }", DisplayName = "Predicate is not a Func")]
    [DataRow("public static void ContainsOnly<T>(Func<T, int> predicate, IEnumerable<T> collection, string message = \"\") { }", DisplayName = "Predicate does not return bool")]
    [DataRow("public static void ContainsOnly<T>(Func<T, bool> predicate, T[] collection, string message = \"\") { }", DisplayName = "Collection is not IEnumerable<T>")]
    public async Task WhenContainsOnlyShapeIsIncompatible_DoesNotSuggestContainsOnly(string containsOnlyDeclaration)
        => await VerifyWithCustomAssertAsync(
            containsOnlyDeclaration,
            "Assert.IsTrue(arr.All(item => item != null));");

    [TestMethod]
    public async Task WhenContainsOnlyHasNoMessageParameter_SuggestsContainsOnly()
        => await VerifyWithCustomAssertAsync(
            "public static void ContainsOnly<T>(Func<T, bool> predicate, IEnumerable<T> collection) { }",
            "{|#0:Assert.IsTrue(arr.All(item => item != null))|};",
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("ContainsOnly", "IsTrue"));

    [TestMethod]
    public async Task WhenAreAllOfTypeIsMissing_SuggestsContainsOnlyForTypeChecks()
        => await VerifyWithCustomAssertAsync(
            "public static void ContainsOnly<T>(Func<T, bool> predicate, IEnumerable<T> collection, string message = \"\") { }",
            "{|#0:Assert.IsTrue(arr.All(item => item is string))|};",
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("ContainsOnly", "IsTrue"));

    [TestMethod]
    public async Task WhenAssertMethodHasNoArguments_DoesNotReport()
        => await VerifyWithCustomAssertAsync(
            """
            public static void IsTrue() { }

            public static void AreEqual() { }
            """,
            """
            Assert.IsTrue();
            Assert.AreEqual();
            """);

    [TestMethod]
    public async Task WhenAssertTypeIsNotMSTestAssert_DoesNotReport()
    {
        string code = """
            public static class MyAssert
            {
                public static void IsTrue(bool condition) { }
            }

            public class Example
            {
                public void M(object o)
                {
                    MyAssert.IsTrue(o == null);
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("sbyte")]
    [DataRow("byte")]
    [DataRow("short")]
    [DataRow("ushort")]
    public async Task WhenSmallIntegerIsComparedToZero_SuggestsIsPositive(string type)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M({{type}} value)
                {
                    {|#0:Assert.IsTrue(value > 0)|};
                }
            }
            """;
        string fixedCode = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M({{type}} value)
                {
                    Assert.IsPositive(value);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsPositive", "IsTrue"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenRangeValueIsConstant_DoesNotSuggestIsInRange()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M()
                {
                    const int value = 3;
                    Assert.IsTrue(1 <= value && value <= 5);
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("1L <= value && value <= 5u", DisplayName = "Only the minimum type is common")]
    [DataRow("1u <= value && value <= 5L", DisplayName = "Only the maximum type is common")]
    public async Task WhenOnlyOneBoundHasTheCommonType_SuggestsIsInRange(string condition)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(int value)
                {
                    {|#0:Assert.IsTrue({{condition}})|};
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsInRange", "IsTrue"));
    }

    [TestMethod]
    public async Task WhenNoOriginalOperandTypeIsCommon_DoesNotSuggestIsInRange()
    {
        // The bounds are int constants promoted to uint, and neither int nor uint converts implicitly to the other.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(uint value)
                {
                    Assert.IsTrue(1 <= value && value <= 5);
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    public async Task WhenRangeBoundsShareNoInferableTypeWithValue_DoesNotSuggestIsInRange()
    {
        // The value and the maximum are byte, but the sbyte minimum converts to neither byte nor sbyte.
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(byte value)
                {
                    Assert.IsTrue((sbyte)1 <= value && value <= (byte)5);
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(code);
    }

    [TestMethod]
    [DataRow("uint", "u")]
    [DataRow("long", "L")]
    [DataRow("ulong", "UL")]
    [DataRow("decimal", "m")]
    public async Task WhenRangeValueHasWideNumericType_SuggestsIsInRange(string type, string suffix)
    {
        string code = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M({{type}} value)
                {
                    {|#0:Assert.IsTrue(1{{suffix}} <= value && value <= 5{{suffix}})|};
                }
            }
            """;
        string fixedCode = $$"""
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M({{type}} value)
                {
                    Assert.IsInRange(1{{suffix}}, 5{{suffix}}, value);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsInRange", "IsTrue"),
            fixedCode);
    }

    [TestMethod]
    [DataRow("Span<int>", DisplayName = "Ref struct")]
    [DataRow("Math", DisplayName = "Static class")]
    public async Task WhenAllOfTypeCheckUsesUnsupportedType_SuggestsContainsOnly(string type)
    {
        string code = $$"""
            using System;
            using System.Linq;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(object[] items)
                {
                    {|#0:Assert.IsTrue(items.All(item => item is {{type}}))|};
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("ContainsOnly", "IsTrue"));
    }

    [TestMethod]
    public async Task WhenPredicateUsesUserDefinedConversion_SuggestsContainsOnlyOnlyWithoutConversion()
    {
        string code = """
            using System.Linq;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Wrapper
            {
                public static implicit operator System.Func<int, bool>(Wrapper wrapper) => item => item > 0;
            }

            public class Example
            {
                public void M(int[] items, Wrapper wrapper, System.Func<int, bool> predicate)
                {
                    Assert.IsTrue(Enumerable.All(items, wrapper));
                    {|#0:Assert.IsTrue(Enumerable.All(items, predicate))|};
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("ContainsOnly", "IsTrue"));
    }

    [TestMethod]
    public async Task WhenPredicateCollectionIsAField_SuggestsContainsOnlyOnlyForInstanceReadOnlyFields()
    {
        string code = """
            using System.Linq;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                private static readonly int[] s_staticItems = new[] { 1 };
                private readonly int[] _readOnlyItems = new[] { 1 };
                private int[] _mutableItems = new[] { 1 };

                public void M()
                {
                    Assert.IsTrue(s_staticItems.All(item => item > 0));
                    {|#0:Assert.IsTrue(_readOnlyItems.All(item => item > 0))|};
                    Assert.IsTrue(_mutableItems.All(item => item > 0));
                }
            }
            """;

        await VerifyCS.VerifyAnalyzerAsync(
            code,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("ContainsOnly", "IsTrue"));
    }

    [TestMethod]
    public async Task WhenNegativeCheckUsesNamedCondition_FixUsesNamedValue()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(int x)
                {
                    {|#0:Assert.IsTrue(condition: x < 0)|};
                }
            }
            """;
        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(int x)
                {
                    Assert.IsNegative(value: x);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsNegative", "IsTrue"),
            fixedCode);
    }

    [TestMethod]
    public async Task WhenGenericTypeAssertionsUseNamedCondition_FixUsesParameterNames()
    {
        string code = """
            using System.Linq;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(object[] items, object value)
                {
                    {|#0:Assert.IsTrue(condition: items.All(item => item is string))|};
                    {|#1:Assert.IsFalse(condition: value is string)|};
                }
            }
            """;
        string fixedCode = """
            using System.Linq;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(object[] items, object value)
                {
                    Assert.AreAllOfType<string>(collection: items);
                    Assert.IsNotInstanceOfType<string>(value: value);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            [
                VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("AreAllOfType", "IsTrue"),
                VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(1).WithArguments("IsNotInstanceOfType", "IsFalse"),
            ],
            fixedCode);
    }

    [TestMethod]
    public async Task WhenIsInstanceOfTypeFixMixesNamedAndPositionalArguments_FixNamesAllArguments()
    {
        string code = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(object value)
                {
                    {|#0:Assert.IsTrue(condition: value is string, "first")|};
                    {|#1:Assert.IsTrue(value is string, message: "second")|};
                    {|#2:Assert.IsTrue(value is string, "third")|};
                }
            }
            """;
        string fixedCode = """
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(object value)
                {
                    Assert.IsInstanceOfType(value: value, expectedType: typeof(string), message: "first");
                    Assert.IsInstanceOfType(value: value, expectedType: typeof(string), message: "second");
                    Assert.IsInstanceOfType(value, typeof(string), "third");
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            [
                VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsInstanceOfType", "IsTrue"),
                VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(1).WithArguments("IsInstanceOfType", "IsTrue"),
                VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(2).WithArguments("IsInstanceOfType", "IsTrue"),
            ],
            fixedCode);
    }

    [TestMethod]
    public async Task WhenCountCollectionIsAnEntireArgument_FixUsesCollection()
    {
        string code = """
            using System.Linq;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(int[] items)
                {
                    {|#0:Assert.IsTrue(Enumerable.Count(items) > 0)|};
                }
            }
            """;
        string fixedCode = """
            using System.Linq;
            using Microsoft.VisualStudio.TestTools.UnitTesting;

            public class Example
            {
                public void M(int[] items)
                {
                    Assert.IsNotEmpty(items);
                }
            }
            """;

        await VerifyCS.VerifyCodeFixAsync(
            code,
            VerifyCS.DiagnosticIgnoringAdditionalLocations().WithLocation(0).WithArguments("IsNotEmpty", "IsTrue"),
            fixedCode);
    }

    private static async Task VerifyWithCustomAssertAsync(string assertMembers, string statements, params DiagnosticResult[] expected)
    {
        var test = new VerifyCS.Test
        {
            TestCode = $$"""
                using System;
                using System.Collections.Generic;
                using System.Linq;
                using Microsoft.VisualStudio.TestTools.UnitTesting;

                namespace Microsoft.VisualStudio.TestTools.UnitTesting
                {
                    public sealed class Assert
                    {
                        public static void IsTrue(bool condition, string message = "") { }

                        public static void IsFalse(bool condition, string message = "") { }

                {{assertMembers}}
                    }
                }

                public class Example
                {
                    public void M(int x, object o, object[] arr)
                    {
                {{statements}}
                    }
                }
                """,
        };

        // Only the source-defined Assert type must be visible to the analyzer.
        test.TestState.AdditionalReferences.Clear();
        test.ExpectedDiagnostics.AddRange(expected);
        await test.RunAsync();
    }
}
