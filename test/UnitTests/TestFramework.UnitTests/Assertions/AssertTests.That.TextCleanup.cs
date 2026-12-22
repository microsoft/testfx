// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;
using System.Runtime.ExceptionServices;

using AwesomeAssertions;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

/// <summary>
/// Pins the exact output of the private text cleanup helpers used to render Assert.That failure messages.
/// The inputs mimic <see cref="System.Linq.Expressions.Expression.ToString"/> output, including edge cases that
/// are hard to reach through a compiled lambda.
/// </summary>
public partial class AssertTests : TestContainer
{
    public void ThatHelpers_HasSubstringAt_ChecksBoundsAndOrdinalMatch()
    {
        InvokeThatHelper("HasSubstringAt", "abc", 0, "abc").Should().Be(true);
        InvokeThatHelper("HasSubstringAt", "abc", 1, "bc").Should().Be(true);
        InvokeThatHelper("HasSubstringAt", "abc", 1, "bd").Should().Be(false);
        InvokeThatHelper("HasSubstringAt", "abc", -1, "a").Should().Be(false);
        InvokeThatHelper("HasSubstringAt", "abc", 2, "bc").Should().Be(false);
        InvokeThatHelper("HasSubstringAt", "ab", 3, "x").Should().Be(false);
        InvokeThatHelper("HasSubstringAt", "abc", 3, string.Empty).Should().Be(true);
    }

    public void ThatHelpers_RemoveOuterParentheses_OnlyRemovesWrappingPair()
    {
        InvokeThatHelper("RemoveOuterParentheses", "(a + b)").Should().Be("a + b");
        InvokeThatHelper("RemoveOuterParentheses", "( a )").Should().Be("a");
        InvokeThatHelper("RemoveOuterParentheses", "()").Should().Be(string.Empty);
        InvokeThatHelper("RemoveOuterParentheses", "(").Should().Be("(");
        InvokeThatHelper("RemoveOuterParentheses", "(a) + (b)").Should().Be("(a) + (b)");
        InvokeThatHelper("RemoveOuterParentheses", "((a)").Should().Be("((a)");
        InvokeThatHelper("RemoveOuterParentheses", "(a").Should().Be("(a");
        InvokeThatHelper("RemoveOuterParentheses", "a)").Should().Be("a)");
        InvokeThatHelper("RemoveOuterParentheses", "a + b").Should().Be("a + b");
    }

    public void ThatHelpers_CleanExcessiveParentheses_KeepsAtMostTwoConsecutive()
    {
        InvokeThatHelper("CleanExcessiveParentheses", "a(((b)))").Should().Be("a((b))");
        InvokeThatHelper("CleanExcessiveParentheses", "((((").Should().Be("((");
        InvokeThatHelper("CleanExcessiveParentheses", "(()(").Should().Be("(()(");
        InvokeThatHelper("CleanExcessiveParentheses", "x").Should().Be("x");
        InvokeThatHelper("CleanExcessiveParentheses", string.Empty).Should().Be(string.Empty);
        InvokeThatHelper("CleanExcessiveParentheses", [null]).Should().BeNull();
    }

    public void ThatHelpers_CleanParentheses_RepeatsUntilStable()
    {
        InvokeThatHelper("CleanParentheses", "  (((x)))  ").Should().Be("x");
        InvokeThatHelper("CleanParentheses", "((x) && (y))").Should().Be("(x) && (y)");
        InvokeThatHelper("CleanParentheses", "f((((a))))").Should().Be("f((a))");
        InvokeThatHelper("CleanParentheses", string.Empty).Should().Be(string.Empty);
        InvokeThatHelper("CleanParentheses", [null]).Should().BeNull();
    }

    public void ThatHelpers_RemoveAnonymousTypeWrappers_RewritesOnlyBalancedConstructors()
    {
        InvokeThatHelper("RemoveAnonymousTypeWrappers", "new <>f__AnonymousType0`1(x = 1)").Should().Be("new { x = 1 }");
        InvokeThatHelper("RemoveAnonymousTypeWrappers", "new <>f__AnonymousType0`1(x = 1) + y").Should().Be("new { x = 1 } + y");
        InvokeThatHelper("RemoveAnonymousTypeWrappers", "a == new <>f__AnonymousType0`1(x = f(1))").Should().Be("a == new { x = f(1) }");
        InvokeThatHelper("RemoveAnonymousTypeWrappers", "new <>f__AnonymousType0`1(a = 1)new <>f__AnonymousType1`1(b = 2)").Should().Be("new { a = 1 }new { b = 2 }");
        InvokeThatHelper("RemoveAnonymousTypeWrappers", "new <>f__AnonymousType0").Should().Be("new <>f__AnonymousType0");
        InvokeThatHelper("RemoveAnonymousTypeWrappers", "new <>f__AnonymousType0(a").Should().Be("new <>f__AnonymousType0(a");
        InvokeThatHelper("RemoveAnonymousTypeWrappers", "new <>f__AnonymousType0)").Should().Be("new <>f__AnonymousType0)");
        InvokeThatHelper("RemoveAnonymousTypeWrappers", "new Foo(a)").Should().Be("new Foo(a)");
        InvokeThatHelper("RemoveAnonymousTypeWrappers", string.Empty).Should().Be(string.Empty);
        InvokeThatHelper("RemoveAnonymousTypeWrappers", [null]).Should().BeNull();
    }

    public void ThatHelpers_RemoveCompilerGeneratedWrappers_UnwrapsValueAndArrayLength()
    {
        InvokeThatHelper("RemoveCompilerGeneratedWrappers", "value(a)").Should().Be("a");
        InvokeThatHelper("RemoveCompilerGeneratedWrappers", "value(a)value(b)").Should().Be("ab");
        InvokeThatHelper("RemoveCompilerGeneratedWrappers", "f(value(x).y)").Should().Be("f(x.y)");
        InvokeThatHelper("RemoveCompilerGeneratedWrappers", "value(g(h(1)))").Should().Be("g(h(1))");
        InvokeThatHelper("RemoveCompilerGeneratedWrappers", "ArrayLength(value(arr)) > 0").Should().Be("arr.Length > 0");
        InvokeThatHelper("RemoveCompilerGeneratedWrappers", "value(a").Should().Be("value(a");
        InvokeThatHelper("RemoveCompilerGeneratedWrappers", "ArrayLength(a").Should().Be("ArrayLength(a");
        InvokeThatHelper("RemoveCompilerGeneratedWrappers", string.Empty).Should().Be(string.Empty);
    }

    public void ThatHelpers_CleanListInitializers_RewritesAddCalls()
    {
        InvokeThatHelper("CleanListInitializers", "new List`1() {Void Add(Int32)(1), Void Add(Int32)(2)}").Should().Be("new List<int> { 1, 2 }");
        InvokeThatHelper("CleanListInitializers", "x == new List`1() {Void Add(Int32)(1)}.Count").Should().Be("x == new List<int> { 1 }.Count");
        InvokeThatHelper("CleanListInitializers", "new  List`1()  {Void Add(String)(\"a\")}").Should().Be("new List<string> { \"a\" }");
        InvokeThatHelper("CleanListInitializers", "new IList`1() {Void Add(Int32)(1)}").Should().Be("new IList<int> { 1 }");
        InvokeThatHelper("CleanListInitializers", "new ICollection`1() {Void Add(Int32)(1)}").Should().Be("new ICollection<int> { 1 }");
        InvokeThatHelper("CleanListInitializers", "new IEnumerable`1() {Void Add(Int32)(1)}").Should().Be("new IEnumerable<int> { 1 }");
        InvokeThatHelper("CleanListInitializers", "new List`1() {Void Add(System.Object)(1)}").Should().Be("new List<object> { 1 }");
        InvokeThatHelper("CleanListInitializers", "new List`1() {Void Add(Char)({), Void Add(Char)(})}").Should().Be("new List<char> { '{', '}' }");
        InvokeThatHelper("CleanListInitializers", "new List`1() {Void Add(String)(\"}\")}").Should().Be("new List<string> { \"}\" }");
        InvokeThatHelper("CleanListInitializers", "new List`1() {Void Add(Foo)(1)}").Should().Be("new List<Foo> { 1 }");
    }

    public void ThatHelpers_CleanListInitializers_LeavesNonMatchingTextUnchanged()
    {
        InvokeThatHelper("CleanListInitializers", "new List`1() {}").Should().Be("new List`1() {}");
        InvokeThatHelper("CleanListInitializers", "new List`1() {Void Add(Int32)(1)").Should().Be("new List`1() {Void Add(Int32)(1)");
        InvokeThatHelper("CleanListInitializers", "new List`1() x").Should().Be("new List`1() x");
        InvokeThatHelper("CleanListInitializers", "new List`1()").Should().Be("new List`1()");
        InvokeThatHelper("CleanListInitializers", "new List`1 {Void Add(Int32)(1)}").Should().Be("new List`1 {Void Add(Int32)(1)}");
        InvokeThatHelper("CleanListInitializers", "new Dictionary`2() {Void Add(Int32)(1)}").Should().Be("new Dictionary`2() {Void Add(Int32)(1)}");
        InvokeThatHelper("CleanListInitializers", "new List`1() {a}").Should().Be("new List`1() {a}");
        InvokeThatHelper("CleanListInitializers", string.Empty).Should().Be(string.Empty);
        InvokeThatHelper("CleanListInitializers", [null]).Should().BeNull();
    }

    public void ThatHelpers_CleanTypeName_MapsBuiltInTypesToKeywords()
    {
        string[] names = ["Int32", "Int64", "Int16", "Byte", "SByte", "UInt32", "UInt64", "UInt16", "Single", "Double", "Decimal", "Boolean", "String", "Char", "Object"];
        string[] keywords = ["int", "long", "short", "byte", "sbyte", "uint", "ulong", "ushort", "float", "double", "decimal", "bool", "string", "char", "object"];

        for (int i = 0; i < names.Length; i++)
        {
            InvokeThatHelper("CleanTypeName", names[i]).Should().Be(keywords[i]);
            InvokeThatHelper("CleanTypeName", "System." + names[i]).Should().Be(keywords[i]);
        }

        InvokeThatHelper("CleanTypeName", "Guid").Should().Be("Guid");
        InvokeThatHelper("CleanTypeName", string.Empty).Should().Be(string.Empty);
    }

    public void ThatHelpers_IsAddOperandStart_RequiresOperandOfAddCall()
    {
        const string input = "Void Add(Int32)(1)";
        int operandIndex = input.IndexOf("(1", StringComparison.Ordinal) + 1;

        InvokeThatHelper("IsAddOperandStart", input, operandIndex).Should().Be(true);
        InvokeThatHelper("IsAddOperandStart", input, operandIndex - 1).Should().Be(false);
        InvokeThatHelper("IsAddOperandStart", "x Void Add(Int32)(1)", operandIndex + 2).Should().Be(true);
        InvokeThatHelper("IsAddOperandStart", "Foo(Int32)(1)", 11).Should().Be(false);
        InvokeThatHelper("IsAddOperandStart", "Void Add(Int32) g(1)", 18).Should().Be(false);
        InvokeThatHelper("IsAddOperandStart", "Void Add(a(b))(1)", 15).Should().Be(false);
        InvokeThatHelper("IsAddOperandStart", ")(", 1).Should().Be(false);
        InvokeThatHelper("IsAddOperandStart", ")(x", 2).Should().Be(false);
    }

    public void ThatHelpers_IsSingleCharacterOperand_RequiresClosingParenAndSeparator()
    {
        InvokeThatHelper("IsSingleCharacterOperand", "({),", 1).Should().Be(true);
        InvokeThatHelper("IsSingleCharacterOperand", "(})}", 1).Should().Be(true);
        InvokeThatHelper("IsSingleCharacterOperand", "(}) ", 1).Should().Be(false);
        InvokeThatHelper("IsSingleCharacterOperand", "(}x}", 1).Should().Be(false);
        InvokeThatHelper("IsSingleCharacterOperand", "(})", 1).Should().Be(false);
    }

    public void ThatHelpers_TryFindStringOperandEnd_StopsAtQuoteParenFollowedBySeparator()
    {
        object?[] args = ["(\"a\")b\"),", 1, null];
        InvokeThatHelper("TryFindStringOperandEnd", args).Should().Be(true);
        args[2].Should().Be(8);

        args = ["(\"a\")}", 1, null];
        InvokeThatHelper("TryFindStringOperandEnd", args).Should().Be(true);
        args[2].Should().Be(5);

        args = ["(\"a\")", 1, null];
        InvokeThatHelper("TryFindStringOperandEnd", args).Should().Be(false);
        args[2].Should().Be(1);

        args = ["\")}", 0, null];
        InvokeThatHelper("TryFindStringOperandEnd", args).Should().Be(false);
        args[2].Should().Be(0);
    }

    public void ThatHelpers_SkipRenderedStringConstant_SkipsMatchedOrSingleQuote()
    {
        InvokeThatHelper("SkipRenderedStringConstant", "a\"bc\"d", 1).Should().Be(5);
        InvokeThatHelper("SkipRenderedStringConstant", "a\"bcd", 1).Should().Be(2);
        InvokeThatHelper("SkipRenderedStringConstant", "\"\"", 0).Should().Be(2);
    }

    public void ThatHelpers_TryFindInitializerEnd_HonorsQuotesOnlyWhenRequested()
    {
        const string input = "{\"}\"}";

        object?[] args = [input, 0, true, null];
        InvokeThatHelper("TryFindInitializerEnd", args).Should().Be(true);
        args[3].Should().Be(5);

        args = [input, 0, false, null];
        InvokeThatHelper("TryFindInitializerEnd", args).Should().Be(true);
        args[3].Should().Be(3);

        args = ["{{}", 0, false, null];
        InvokeThatHelper("TryFindInitializerEnd", args).Should().Be(false);
        args[3].Should().Be(3);

        args = ["x{a}}", 1, false, null];
        InvokeThatHelper("TryFindInitializerEnd", args).Should().Be(true);
        args[3].Should().Be(4);
    }

    public void ThatHelpers_TryMatchListInitPattern_RequiresKnownCollectionGenericMarkerAndBrace()
    {
        object?[] args = ["x new  IList`1()  {", 2, null, null];
        InvokeThatHelper("TryMatchListInitPattern", args).Should().Be(true);
        args[2].Should().Be("IList");
        args[3].Should().Be(18);

        foreach (string input in new[] { "new ", "new Foo`1() {", "new `1() {", "new ListIEnumerable`1() {", "new List() {", "new List`1() x", "new List`1()" })
        {
            args = [input, 0, null, null];
            InvokeThatHelper("TryMatchListInitPattern", args).Should().Be(false, input);
            args[2].Should().Be(string.Empty, input);
            args[3].Should().Be(0, input);
        }
    }

    private static object? InvokeThatHelper(string name, params object?[] args)
    {
        MethodInfo method = typeof(AssertExtensions).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;
        try
        {
            return method.Invoke(null, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
