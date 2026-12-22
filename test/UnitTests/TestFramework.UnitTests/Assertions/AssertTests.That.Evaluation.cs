// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Linq.Expressions;
using System.Reflection;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting.Resources;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

/// <summary>
/// Pins the single-pass evaluation and detail-collection helpers behind Assert.That: which nodes are
/// evaluated, how often side effects run, what is cached, and the exact rendered failure details.
/// </summary>
public partial class AssertTests : TestContainer
{
    private static readonly object ThatFailedToEvaluateSentinel = typeof(AssertExtensions)
        .GetField("FailedToEvaluateSentinel", BindingFlags.NonPublic | BindingFlags.Static)!
        .GetValue(null)!;

    public void That_FailureAfterNestedPassingAssertion_IsAttributedToAssertThat()
    {
        _ = TelemetryCollector.DrainAssertionFailureCounts();

        Action act = () => Assert.That(() => PassNestedAssertionAndReturnFalse());

        act.Should().Throw<AssertFailedException>();
        TelemetryCollector.DrainAssertionFailureCounts().Should().BeEquivalentTo(
            new Dictionary<string, long> { ["Assert.That"] = 1 });
    }

    public void ThatHelpers_RequiresSinglePassEvaluation_OnlyForPotentiallySideEffectingNodes()
    {
        MethodInfo returnsTrue = GetThatTestMethod(nameof(ReturnsTrueForThat));
        MethodInfo returnsOne = GetThatTestMethod(nameof(ReturnsOneForThat));
        var boxProvider = new MutableBoxProvider();

        RequiresSinglePass(Expression.Constant(1)).Should().BeFalse();
        RequiresSinglePass(Expression.Parameter(typeof(int))).Should().BeFalse();
        RequiresSinglePass(Expression.Add(Expression.Constant(1), Expression.Constant(2))).Should().BeFalse();
        RequiresSinglePass(Expression.Add(Expression.Constant(1m), Expression.Constant(2m))).Should().BeTrue();
        RequiresSinglePass(Expression.Negate(Expression.Constant(1))).Should().BeFalse();
        RequiresSinglePass(Expression.Negate(Expression.Constant(1m))).Should().BeTrue();
        RequiresSinglePass(Expression.Field(Expression.Constant(new MutableBox()), nameof(MutableBox.Value))).Should().BeFalse();
        RequiresSinglePass(Expression.Field(null, typeof(string).GetField(nameof(string.Empty))!)).Should().BeFalse();
        RequiresSinglePass(Expression.Field(
            Expression.Call(Expression.Constant(boxProvider), nameof(MutableBoxProvider.GetBox), Type.EmptyTypes),
            nameof(MutableBox.Value))).Should().BeTrue();
        RequiresSinglePass(Expression.Property(Expression.Constant("abc"), nameof(string.Length))).Should().BeTrue();
        RequiresSinglePass(Expression.TypeIs(Expression.Constant("abc"), typeof(string))).Should().BeFalse();
        RequiresSinglePass(Expression.TypeIs(Expression.Call(returnsOne), typeof(int))).Should().BeTrue();

        RequiresSinglePass(Expression.Condition(Expression.Constant(true), Expression.Constant(1), Expression.Constant(2))).Should().BeFalse();
        RequiresSinglePass(Expression.Condition(Expression.Call(returnsTrue), Expression.Constant(1), Expression.Constant(2))).Should().BeTrue();
        RequiresSinglePass(Expression.Condition(Expression.Constant(true), Expression.Call(returnsOne), Expression.Constant(2))).Should().BeTrue();
        RequiresSinglePass(Expression.Condition(Expression.Constant(true), Expression.Constant(1), Expression.Call(returnsOne))).Should().BeTrue();
    }

    public void ThatHelpers_ReplaceChildWithConstant_OnlySubstitutesCompatibleCachedValues()
    {
        ParameterExpression missing = Expression.Parameter(typeof(string));
        ParameterExpression failed = Expression.Parameter(typeof(object));
        ParameterExpression nullString = Expression.Parameter(typeof(string));
        ParameterExpression nullInt = Expression.Parameter(typeof(int));
        ParameterExpression nullNullableInt = Expression.Parameter(typeof(int?));
        ParameterExpression mismatched = Expression.Parameter(typeof(int));
        ParameterExpression matching = Expression.Parameter(typeof(int));
        var cache = new Dictionary<Expression, object?>
        {
            [failed] = ThatFailedToEvaluateSentinel,
            [nullString] = null,
            [nullInt] = null,
            [nullNullableInt] = null,
            [mismatched] = "not an int",
            [matching] = 5,
        };

        InvokeThatHelper("ReplaceChildWithConstant", missing, cache).Should().BeSameAs(missing);
        InvokeThatHelper("ReplaceChildWithConstant", failed, cache).Should().BeSameAs(failed);
        InvokeThatHelper("ReplaceChildWithConstant", nullInt, cache).Should().BeSameAs(nullInt);
        InvokeThatHelper("ReplaceChildWithConstant", mismatched, cache).Should().BeSameAs(mismatched);
        AssertConstant(InvokeThatHelper("ReplaceChildWithConstant", nullString, cache), typeof(string), null);
        AssertConstant(InvokeThatHelper("ReplaceChildWithConstant", nullNullableInt, cache), typeof(int?), null);
        AssertConstant(InvokeThatHelper("ReplaceChildWithConstant", matching, cache), typeof(int), 5);

        static void AssertConstant(object? actual, Type expectedType, object? expectedValue)
        {
            ConstantExpression constant = actual.Should().BeAssignableTo<ConstantExpression>().Which;
            constant.Type.Should().Be(expectedType);
            constant.Value.Should().Be(expectedValue);
        }
    }

    public void ThatHelpers_TryAddExpressionValue_SkipsFailuresAndNumbersDistinctValues()
    {
        ParameterExpression failed = Expression.Parameter(typeof(int));
        ParameterExpression first = Expression.Parameter(typeof(int));
        ParameterExpression second = Expression.Parameter(typeof(int));
        ParameterExpression third = Expression.Parameter(typeof(int));
        ParameterExpression uncached = Expression.Parameter(typeof(int));
        var cache = new Dictionary<Expression, object?>
        {
            [failed] = ThatFailedToEvaluateSentinel,
            [first] = 1,
            [second] = 2,
            [third] = 3,
        };
        var details = new Dictionary<string, object?>();

        InvokeThatHelper("TryAddExpressionValue", failed, "x", details, cache).Should().Be(false);
        details.Should().BeEmpty();

        InvokeThatHelper("TryAddExpressionValue", first, "x", details, cache).Should().Be(true);
        InvokeThatHelper("TryAddExpressionValue", first, "x", details, cache).Should().Be(false);
        InvokeThatHelper("TryAddExpressionValue", second, "x", details, cache).Should().Be(true);
        InvokeThatHelper("TryAddExpressionValue", third, "x", details, cache).Should().Be(true);
        InvokeThatHelper("TryAddExpressionValue", uncached, "x", details, cache).Should().Be(false);
        InvokeThatHelper("TryAddExpressionValue", uncached, "y", details, cache).Should().Be(true);

        details.Should().BeEquivalentTo(new Dictionary<string, object?>
        {
            ["x"] = 1,
            ["x (2)"] = 2,
            ["x (3)"] = 3,
            ["y"] = FrameworkMessages.AssertThatFailedToEvaluate,
        });
    }

    public void ThatHelpers_TryEvaluateShortCircuitBinary_HonorsShortCircuitAndFailures()
    {
        MethodInfo throwingBool = GetThatTestMethod(nameof(ThrowingBoolForThat));
        var counter = new SideEffectCounter();
        MethodCallExpression countingBool = Expression.Call(GetThatTestMethod(nameof(CountAndReturnTrueForThat)), Expression.Constant(counter));

        var throwingLeftCache = new Dictionary<Expression, object?>();
        BinaryExpression throwingLeft = Expression.AndAlso(Expression.Call(throwingBool), Expression.Constant(true));
        InvokeThatHelper("TryEvaluateShortCircuitBinary", throwingLeft, throwingLeftCache).Should().Be(false);
        throwingLeftCache.Should().NotContainKey(throwingLeft);

        var shortCircuitCache = new Dictionary<Expression, object?>();
        BinaryExpression shortCircuit = Expression.AndAlso(Expression.Constant(false), countingBool);
        InvokeThatHelper("TryEvaluateShortCircuitBinary", shortCircuit, shortCircuitCache).Should().Be(true);
        shortCircuitCache[shortCircuit].Should().Be(false);
        counter.Count.Should().Be(0);

        var throwingRightCache = new Dictionary<Expression, object?>();
        BinaryExpression throwingRight = Expression.AndAlso(Expression.Constant(true), Expression.Call(throwingBool));
        InvokeThatHelper("TryEvaluateShortCircuitBinary", throwingRight, throwingRightCache).Should().Be(false);
        throwingRightCache.Should().NotContainKey(throwingRight);

        var orElseCache = new Dictionary<Expression, object?>();
        BinaryExpression orElse = Expression.OrElse(Expression.Constant(false), countingBool);
        InvokeThatHelper("TryEvaluateShortCircuitBinary", orElse, orElseCache).Should().Be(true);
        orElseCache[orElse].Should().Be(true);
        counter.Count.Should().Be(1);
    }

    public void ThatHelpers_TryEvaluateCoalesce_CachesTheSelectedOperand()
    {
        var throwingCache = new Dictionary<Expression, object?>();
        BinaryExpression throwingLeft = Expression.Coalesce(Expression.Call(GetThatTestMethod(nameof(ThrowingStringForThat))), Expression.Constant("b"));
        InvokeThatHelper("TryEvaluateCoalesce", throwingLeft, throwingCache).Should().Be(false);
        throwingCache.Should().NotContainKey(throwingLeft);

        var nonNullCache = new Dictionary<Expression, object?>();
        BinaryExpression nonNullLeft = Expression.Coalesce(Expression.Constant("a", typeof(string)), Expression.Constant("b"));
        InvokeThatHelper("TryEvaluateCoalesce", nonNullLeft, nonNullCache).Should().Be(true);
        nonNullCache[nonNullLeft].Should().Be("a");

        var nullCache = new Dictionary<Expression, object?>();
        BinaryExpression nullLeft = Expression.Coalesce(Expression.Constant(null, typeof(string)), Expression.Constant("b"));
        InvokeThatHelper("TryEvaluateCoalesce", nullLeft, nullCache).Should().Be(true);
        nullCache[nullLeft].Should().Be("b");
    }

    public void ThatHelpers_TryEvaluateConditional_EvaluatesTheChosenBranchOnce()
    {
        var throwingCache = new Dictionary<Expression, object?>();
        ConditionalExpression throwingTest = Expression.Condition(Expression.Call(GetThatTestMethod(nameof(ThrowingBoolForThat))), Expression.Constant(1), Expression.Constant(2));
        InvokeThatHelper("TryEvaluateConditional", throwingTest, throwingCache).Should().Be(false);
        throwingCache.Should().NotContainKey(throwingTest);

        var counter = new SideEffectCounter();
        MethodCallExpression increment = Expression.Call(Expression.Constant(counter), nameof(SideEffectCounter.Increment), Type.EmptyTypes);
        var cache = new Dictionary<Expression, object?>();
        ConditionalExpression conditional = Expression.Condition(Expression.Constant(true), increment, Expression.Constant(0));
        InvokeThatHelper("TryEvaluateConditional", conditional, cache).Should().Be(true);
        cache[conditional].Should().Be(1);
        cache[increment].Should().Be(1);
        counter.Count.Should().Be(1);
    }

    public void ThatHelpers_EvaluateAllSubExpressions_ReusesCachedChildrenInsteadOfReevaluating()
    {
        var provider = new MutableBoxProvider();
        MethodCallExpression getBox = Expression.Call(Expression.Constant(provider), nameof(MutableBoxProvider.GetBox), Type.EmptyTypes);
        MethodCallExpression objectOnlyCall = Expression.Call(getBox, nameof(ToString), Type.EmptyTypes);
        var objectOnlyCache = new Dictionary<Expression, object?>();
        InvokeThatHelper("EvaluateAllSubExpressions", objectOnlyCall, objectOnlyCache);
        objectOnlyCache[objectOnlyCall].Should().Be(typeof(MutableBox).ToString());
        provider.Calls.Should().Be(1);

        var counter = new SideEffectCounter();
        MethodCallExpression increment = Expression.Call(Expression.Constant(counter), nameof(SideEffectCounter.Increment), Type.EmptyTypes);
        MethodCallExpression staticCall = Expression.Call(typeof(Math).GetMethod(nameof(Math.Max), [typeof(int), typeof(int)])!, increment, Expression.Constant(0));
        var staticCache = new Dictionary<Expression, object?>();
        InvokeThatHelper("EvaluateAllSubExpressions", staticCall, staticCache);
        staticCache[staticCall].Should().Be(1);
        counter.Count.Should().Be(1);

        var conditionalCounter = new SideEffectCounter();
        MethodCallExpression conditionalIncrement = Expression.Call(Expression.Constant(conditionalCounter), nameof(SideEffectCounter.Increment), Type.EmptyTypes);
        ConditionalExpression conditional = Expression.Condition(Expression.Constant(true), conditionalIncrement, Expression.Constant(0));
        var conditionalCache = new Dictionary<Expression, object?>();
        InvokeThatHelper("EvaluateAllSubExpressions", conditional, conditionalCache);
        conditionalCache[conditional].Should().Be(1);
        conditionalCounter.Count.Should().Be(1);

        var typeTestProvider = new MutableBoxProvider();
        TypeBinaryExpression typeTest = Expression.TypeIs(
            Expression.Call(Expression.Constant(typeTestProvider), nameof(MutableBoxProvider.GetBox), Type.EmptyTypes),
            typeof(MutableBox));
        var typeTestCache = new Dictionary<Expression, object?>();
        InvokeThatHelper("EvaluateAllSubExpressions", typeTest, typeTestCache);
        typeTestCache[typeTest].Should().Be(true);
        typeTestProvider.Calls.Should().Be(1);
    }

    public void ThatHelpers_EvaluateAllSubExpressions_CachesIndexerReceiverAndArguments()
    {
        var list = new List<int> { 10, 20 };
        PropertyInfo indexer = typeof(List<int>).GetProperty("Item")!;
        ConstantExpression receiver = Expression.Constant(list);
        var counter = new SideEffectCounter();
        MethodCallExpression index = Expression.Call(Expression.Constant(counter), nameof(SideEffectCounter.Increment), Type.EmptyTypes);
        IndexExpression indexExpr = Expression.MakeIndex(receiver, indexer, [index]);
        var cache = new Dictionary<Expression, object?>();

        InvokeThatHelper("EvaluateAllSubExpressions", indexExpr, cache);

        cache[indexExpr].Should().Be(20);
        cache[receiver].Should().BeSameAs(list);
        cache[index].Should().Be(1);
        counter.Count.Should().Be(1);
    }

    public void ThatHelpers_EvaluateAllSubExpressions_CachesAssignmentTargetReceiverAndValue()
    {
        var provider = new MutableBoxProvider();
        MethodCallExpression getBox = Expression.Call(Expression.Constant(provider), nameof(MutableBoxProvider.GetBox), Type.EmptyTypes);
        MemberExpression target = Expression.Field(getBox, nameof(MutableBox.Value));
        var counter = new SideEffectCounter();
        MethodCallExpression value = Expression.Call(Expression.Constant(counter), nameof(SideEffectCounter.Increment), Type.EmptyTypes);
        BinaryExpression assign = Expression.Assign(target, value);
        var cache = new Dictionary<Expression, object?>();

        InvokeThatHelper("EvaluateAllSubExpressions", assign, cache);

        cache[assign].Should().Be(1);
        cache[target].Should().Be(1);
        cache[getBox].Should().BeSameAs(provider.Box);
        cache[value].Should().Be(1);
        provider.Calls.Should().Be(1);
        counter.Count.Should().Be(1);
        provider.Box.Value.Should().Be(1);
    }

    public void ThatHelpers_EvaluateAllSubExpressions_CachesIncrementTargetReceiver()
    {
        var provider = new MutableBoxProvider();
        provider.Box.Value = 41;
        MethodCallExpression getBox = Expression.Call(Expression.Constant(provider), nameof(MutableBoxProvider.GetBox), Type.EmptyTypes);
        MemberExpression target = Expression.Field(getBox, nameof(MutableBox.Value));
        UnaryExpression increment = Expression.PreIncrementAssign(target);
        var cache = new Dictionary<Expression, object?>();

        InvokeThatHelper("EvaluateAllSubExpressions", increment, cache);

        cache[increment].Should().Be(42);
        cache[target].Should().Be(42);
        cache[getBox].Should().BeSameAs(provider.Box);
        provider.Calls.Should().Be(1);
    }

    public void ThatHelpers_EvaluateAllSubExpressions_CachesIndexedAssignmentTargetReceiverAndArguments()
    {
        var list = new List<int> { 10, 20 };
        PropertyInfo indexer = typeof(List<int>).GetProperty("Item")!;
        ConstantExpression receiver = Expression.Constant(list);
        ConstantExpression index = Expression.Constant(1);
        IndexExpression target = Expression.MakeIndex(receiver, indexer, [index]);
        BinaryExpression assign = Expression.Assign(target, Expression.Constant(7));
        var cache = new Dictionary<Expression, object?>();

        InvokeThatHelper("EvaluateAllSubExpressions", assign, cache);

        cache[assign].Should().Be(7);
        cache[receiver].Should().BeSameAs(list);
        cache[index].Should().Be(1);
        list.Should().Equal(10, 7);
    }

    public void ThatHelpers_IsFuncOrActionType_RecognizesOnlyDelegateFamilies()
    {
        InvokeThatHelper("IsFuncOrActionType", typeof(Action)).Should().Be(true);
        InvokeThatHelper("IsFuncOrActionType", typeof(Action<int>)).Should().Be(true);
        InvokeThatHelper("IsFuncOrActionType", typeof(Func<int>)).Should().Be(true);
        InvokeThatHelper("IsFuncOrActionType", typeof(int)).Should().Be(false);
        InvokeThatHelper("IsFuncOrActionType", typeof(List<int>)).Should().Be(false);
        InvokeThatHelper("IsFuncOrActionType", (object?)null).Should().Be(false);
    }

    public void ThatHelpers_GetCleanMemberName_RendersNullExpressionAsNullMarker()
        => InvokeThatHelper("GetCleanMemberName", (object?)null).Should().Be("<null>");

    public void ThatHelpers_IsCapturedThis_RequiresBothCompilerGeneratedPrefixAndThisSuffix()
    {
        FieldInfo lookalike = typeof(CapturedThisLookalike).GetField(nameof(CapturedThisLookalike.Outer__this))!;
        InvokeThatHelper("IsCapturedThis", Expression.Field(Expression.Constant(new CapturedThisLookalike()), lookalike), typeof(AssertTests)).Should().Be(false);

        FieldInfo singleton = typeof(AssertTests).GetNestedTypes(BindingFlags.NonPublic)
            .Single(t => t.Name == "<>c")
            .GetField("<>9", BindingFlags.Public | BindingFlags.Static)!;
        InvokeThatHelper("IsCapturedThis", Expression.Field(null, singleton), typeof(AssertTests)).Should().Be(false);
    }

    public void ThatHelpers_GetIndexArgumentDisplay_PropagatesAssertionExceptionsFromFormatting()
    {
        Action act = () => InvokeThatHelper("GetIndexArgumentDisplay", Expression.Constant(new AssertFailingFormattable()));

        act.Should().Throw<AssertFailedException>().WithMessage("format failure");
    }

    public void ThatHelpers_GetIndexArgumentDisplay_PropagatesOutOfMemoryFromFormatting()
    {
        Action act = () => InvokeThatHelper("GetIndexArgumentDisplay", Expression.Constant(new OutOfMemoryFormattable()));

        act.Should().Throw<OutOfMemoryException>().WithMessage("format oom");
    }

    public void ThatHelpers_AddMemberExpressionToDetails_KeepsTheFirstValueForAName()
    {
        MemberExpression member = Expression.Field(Expression.Constant(new MutableBox()), nameof(MutableBox.Value));
        string displayName = (string)InvokeThatHelper("GetCleanMemberName", member)!;
        var details = new Dictionary<string, object?> { [displayName] = "first" };
        var cache = new Dictionary<Expression, object?> { [member] = 5 };

        InvokeThatHelper("AddMemberExpressionToDetails", member, details, cache);

        details.Should().BeEquivalentTo(new Dictionary<string, object?> { [displayName] = "first" });
    }

    public void That_StaticNonExtensionMethod_RendersDeclaringTypeAndAllArguments()
    {
        int left = 5;
        int right = 7;
        int expected = 0;

        Action act = () => Assert.That(() => NestedDiagnosticMethods.Combine(left, right) == expected, conditionExpression: "combine");

        act.Should().Throw<AssertFailedException>().WithMessage("""
            Assert.That(combine) failed.
            Details:
              AssertTests.NestedDiagnosticMethods.Combine(left, right) = 12
              expected = 0
              left = 5
              right = 7
            """);
    }

    public void That_ExtensionMethodOnThis_RendersThisReceiverInDetails()
    {
        string expected = "wrong";

        Action act = () => Assert.That(() => this.GetGreeting() == expected, conditionExpression: "greeting");

        act.Should().Throw<AssertFailedException>().WithMessage("""
            Assert.That(greeting) failed.
            Details:
              expected = "wrong"
              this.GetGreeting() = "hello"
            """);
    }

    public void That_ConditionalExpression_ShowsTheUnselectedBranchValue()
    {
        bool useFirst = false;
        var first = new Wrapper(1);
        var second = new Wrapper(2);

        Action act = () => Assert.That(() => (useFirst ? first.Value : second.Value) == 99, conditionExpression: "conditional");

        act.Should().Throw<AssertFailedException>().WithMessage("""
            Assert.That(conditional) failed.
            Details:
              first.Value = 1
              second.Value = 2
              useFirst = False
            """);
    }

    public void That_InvokedConditionalDelegate_ShowsTheDelegateSelector()
    {
        bool useAdd = true;
        Func<int, int> add = x => x + 1;
        Func<int, int> subtract = x => x - 1;

        Action act = () => Assert.That(() => (useAdd ? add : subtract)(3) == 0, conditionExpression: "invocation");

        act.Should().Throw<AssertFailedException>().WithMessage("""
            Assert.That(invocation) failed.
            Details:
              useAdd = True
            """);
    }

    public void That_DelegateMemberOnArrayElement_OmitsTheDelegateAndItsReceiver()
    {
        HolderWithFuncField[] holders = [new() { Callback = () => 1 }];

#pragma warning disable CSIsNull001 // Preserve the equality expression tree under test.
        Action act = () => Assert.That(() => holders[0].Callback == null, conditionExpression: "delegate member");
#pragma warning restore CSIsNull001

        act.Should().Throw<AssertFailedException>().WithMessage("""
            Assert.That(delegate member) failed.
            """);
    }

    public void That_NonGetMethodOnMultidimensionalArray_RendersAsMethodCall()
    {
        int[,] grid = new int[2, 3];

        Action act = () => Assert.That(() => grid.GetLength(0) == 5, conditionExpression: "grid");

        act.Should().Throw<AssertFailedException>().WithMessage("""
            Assert.That(grid) failed.
            Details:
              grid.GetLength(0) = 2
            """);
    }

    public void That_GetMethodOnNonArrayReceiver_RendersAsMethodCall()
    {
        var box = new GetterBox();

        Action act = () => Assert.That(() => box.Get(1) == 0, conditionExpression: "getter");

        act.Should().Throw<AssertFailedException>().WithMessage("""
            Assert.That(getter) failed.
            Details:
              box.Get(1) = 101
            """);
    }

    private static bool RequiresSinglePass(Expression expression)
        => (bool)InvokeThatHelper("RequiresSinglePassEvaluation", expression)!;

    private static MethodInfo GetThatTestMethod(string name)
        => typeof(AssertTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;

    private static bool PassNestedAssertionAndReturnFalse()
    {
        Assert.IsTrue(true);
        return false;
    }

    private static bool ReturnsTrueForThat() => true;

    private static int ReturnsOneForThat() => 1;

    private static bool ThrowingBoolForThat() => throw new InvalidOperationException("bool failure");

    private static string ThrowingStringForThat() => throw new InvalidOperationException("string failure");

    private static bool CountAndReturnTrueForThat(SideEffectCounter counter)
    {
        counter.Increment();
        return true;
    }

    private sealed class CapturedThisLookalike
    {
#pragma warning disable SA1401, SA1310, IDE1006, CS0649 // Mimics the compiler-generated "<>4__this" suffix without its "<>" prefix.
        public AssertTests? Outer__this;
#pragma warning restore SA1401, SA1310, IDE1006, CS0649
    }

    private sealed class AssertFailingFormattable : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider)
            => throw new AssertFailedException("format failure");

        public override string ToString() => "assert-failing";
    }

    private sealed class OutOfMemoryFormattable : IFormattable
    {
        public string ToString(string? format, IFormatProvider? formatProvider)
            => throw new OutOfMemoryException("format oom");

        public override string ToString() => "oom-failing";
    }
}
