// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public partial class AssertTests : TestContainer
{
    public void AreNotEqualShouldFailWhenNotEqualType()
    {
        Action action = () => Assert.AreNotEqual(1, 1);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenNotEqualTypeWithMessage()
    {
        Action action = () => Assert.AreNotEqual(1, 1, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreNotEqualShouldFailWhenNotEqualString()
    {
        Action action = () => Assert.AreNotEqual("A", "A");
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenNotEqualStringWithMessage()
    {
        Action action = () => Assert.AreNotEqual("A", "A", "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    [SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Testing the API without the culture")]
    public void AreNotEqualShouldFailWhenNotEqualStringAndCaseIgnored()
    {
        Action action = () => Assert.AreNotEqual("A", "a", true);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenNotEqualInt()
    {
        Action action = () => Assert.AreNotEqual(1, 1);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenNotEqualIntWithMessage()
    {
        Action action = () => Assert.AreNotEqual(1, 1, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreNotEqualShouldFailWhenNotEqualLong()
    {
        Action action = () => Assert.AreNotEqual(1L, 1L);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenNotEqualLongWithMessage()
    {
        Action action = () => Assert.AreNotEqual(1L, 1L, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreNotEqualShouldFailWhenNotEqualLongWithDelta()
    {
        Action action = () => Assert.AreNotEqual(1L, 2L, 1L);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenNotEqualDecimal()
    {
        Action action = () => Assert.AreNotEqual(0.1M, 0.1M);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenNotEqualDecimalWithMessage()
    {
        Action action = () => Assert.AreNotEqual(0.1M, 0.1M, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreNotEqualShouldFailWhenNotEqualDecimalWithDelta()
    {
        Action action = () => Assert.AreNotEqual(0.1M, 0.2M, 0.1M);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenNotEqualDouble()
    {
        Action action = () => Assert.AreNotEqual(0.1, 0.1);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenNotEqualDoubleWithMessage()
    {
        Action action = () => Assert.AreNotEqual(0.1, 0.1, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreNotEqualShouldFailWhenNotEqualDoubleWithDelta()
    {
        Action action = () => Assert.AreNotEqual(0.1, 0.2, 0.1);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenFloatDouble()
    {
        Action action = () => Assert.AreNotEqual(100E-2, 100E-2);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreNotEqualShouldFailWhenFloatDoubleWithMessage()
    {
        Action action = () => Assert.AreNotEqual(100E-2, 100E-2, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreNotEqualShouldFailWhenNotEqualFloatWithDelta()
    {
        Action action = () => Assert.AreNotEqual(100E-2, 200E-2, 100E-2);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenNotEqualType()
    {
        Action action = () => Assert.AreEqual(null, "string");
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenNotEqualTypeWithMessage()
    {
        Action action = () => Assert.AreEqual(null, "string", "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreEqual_WithTurkishCultureAndIgnoreCase_Throws()
    {
        string expected = "i";
        string actual = "I";
        var turkishCulture = new CultureInfo("tr-TR");

        // In the tr-TR culture, "i" and "I" are not considered equal when doing a case-insensitive comparison.
        Action action = () => Assert.AreEqual(expected, actual, true, turkishCulture);
        action.Should().Throw<Exception>();
    }

    public void AreEqual_WithEnglishCultureAndIgnoreCase_DoesNotThrow()
    {
        string expected = "i";
        string actual = "I";
        var englishCulture = new CultureInfo("en-EN");

        // Will ignore case and won't make exception.
        Assert.AreEqual(expected, actual, true, englishCulture);
    }

    public void AreEqual_WithEnglishCultureAndDoesNotIgnoreCase_Throws()
    {
        string expected = "i";
        string actual = "I";
        var englishCulture = new CultureInfo("en-EN");

        // Won't ignore case.
        Action action = () => Assert.AreEqual(expected, actual, false, englishCulture);
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings differ only in case.
                Strings have same length (1) and differ at 1 location(s). First difference at index 0.

                expected:   "i"
                actual:     "I"
                difference: -^
                culture:    en-EN

                Assert.AreEqual(expected, actual)
                """);
    }

    public void AreEqual_WithTurkishCultureAndDoesNotIgnoreCase_Throws()
    {
        string expected = "i";
        string actual = "I";
        var turkishCulture = new CultureInfo("tr-TR");

        // Won't ignore case.
        Action action = () => Assert.AreEqual(expected, actual, false, turkishCulture);
        action.Should().Throw<Exception>();
    }

    public void AreEqualShouldFailWhenNotEqualStringWithMessage()
    {
        Action action = () => Assert.AreEqual("A", "a", "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    [SuppressMessage("Globalization", "CA1304:Specify CultureInfo", Justification = "Testing the API without the culture")]
    public void AreEqualShouldFailWhenNotEqualStringAndCaseIgnored()
    {
        Action action = () => Assert.AreEqual("A", "a", false);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenNotEqualInt()
    {
        Action action = () => Assert.AreEqual(1, 2);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenNotEqualIntWithMessage()
    {
        Action action = () => Assert.AreEqual(1, 2, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreEqualShouldFailWhenNotEqualLong()
    {
        Action action = () => Assert.AreEqual(1L, 2L);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenNotEqualLongWithMessage()
    {
        Action action = () => Assert.AreEqual(1L, 2L, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreEqualShouldFailWhenNotEqualLongWithDelta()
    {
        Action action = () => Assert.AreEqual(10L, 20L, 5L);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenNotEqualDouble()
    {
        Action action = () => Assert.AreEqual(0.1, 0.2);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenNotEqualDoubleWithMessage()
    {
        Action action = () => Assert.AreEqual(0.1, 0.2, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreEqualShouldFailWhenNotEqualDoubleWithDelta()
    {
        Action action = () => Assert.AreEqual(0.1, 0.2, 0.05);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenNotEqualDecimal()
    {
        static void Action() => Assert.AreEqual(0.1M, 0.2M);
        Action action = Action;
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenNotEqualDecimalWithMessage()
    {
        Action action = () => Assert.AreEqual(0.1M, 0.2M, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreEqualShouldFailWhenNotEqualDecimalWithDelta()
    {
        Action action = () => Assert.AreEqual(0.1M, 0.2M, 0.05M);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenFloatDouble()
    {
        Action action = () => Assert.AreEqual(100E-2, 200E-2);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualShouldFailWhenFloatDoubleWithMessage()
    {
        Action action = () => Assert.AreEqual(100E-2, 200E-2, "A Message");
        action.Should().Throw<Exception>()
            .And.Message.Should().Contain("A Message");
    }

    public void AreEqualShouldFailWhenNotEqualFloatWithDelta()
    {
        Action action = () => Assert.AreEqual(100E-2, 200E-2, 50E-2);
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualFloatingPoint_DeltaBoundaryAndZeroDelta_ShouldPass()
    {
        Assert.AreEqual(1.0f, 1.5f, 0.5f);
        Assert.AreEqual(1.0f, 1.0f, 0.0f);
        Assert.AreEqual(1.0d, 1.5d, 0.5d);
        Assert.AreEqual(1.0d, 1.0d, 0.0d);
    }

    public void AreNotEqualFloatingPoint_DeltaBoundaryAndZeroDelta_ShouldFail()
    {
        Action floatAtBoundary = () => Assert.AreNotEqual(1.0f, 2.0f, 1.0f);
        floatAtBoundary.Should().ThrowExactly<AssertFailedException>();
        Action floatAtZero = () => Assert.AreNotEqual(1.0f, 1.0f, 0.0f);
        floatAtZero.Should().ThrowExactly<AssertFailedException>();

        Action doubleAtBoundary = () => Assert.AreNotEqual(1.0d, 2.0d, 1.0d);
        doubleAtBoundary.Should().ThrowExactly<AssertFailedException>();
        Action doubleAtZero = () => Assert.AreNotEqual(1.0d, 1.0d, 0.0d);
        doubleAtZero.Should().ThrowExactly<AssertFailedException>();
    }

    public void AreEqualIntegralAndDecimal_NegativeDelta_ShouldThrowArgumentOutOfRangeException()
    {
        Action longDelta = () => Assert.AreEqual(1L, 1L, -1L);
        longDelta.Should().ThrowExactly<ArgumentOutOfRangeException>();

        Action decimalDelta = () => Assert.AreEqual(1.0M, 1.0M, -1.0M);
        decimalDelta.Should().ThrowExactly<ArgumentOutOfRangeException>();
    }

    public void AreEqualTwoObjectsShouldFail()
    {
        Action action = () => Assert.AreEqual(new object(), new object());
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualTwoObjectsDifferentTypeShouldFail()
    {
        Action action = () => Assert.AreEqual(new object(), 1);
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected values to be equal, but they are of different types.

                expected:      System.Object
                expected type: System.Object
                actual:        1
                actual type:   System.Int32

                Assert.AreEqual(new object(), 1)
                """);
    }

    public void AreNotEqual_PopulatesExpectedAndActualTextWithNotPrefix()
    {
        Action action = () => Assert.AreNotEqual(0, 0);
        AssertFailedException ex = action.Should().Throw<AssertFailedException>().Which;
        ex.ExpectedText.Should().Be("not 0");
        ex.ActualText.Should().Be("0");
        ex.Data["assert.expected"].Should().Be("not 0");
        ex.Data["assert.actual"].Should().Be("0");
    }

    public void AreEqualWithDelta_PopulatesExpectedAndActualText()
    {
        Action action = () => Assert.AreEqual(5.0f, 2.0f, 2.0f);
        AssertFailedException ex = action.Should().Throw<AssertFailedException>().Which;
        ex.ExpectedText.Should().Be("5");
        ex.ActualText.Should().Be("2");
        ex.Data["assert.expected"].Should().Be("5");
        ex.Data["assert.actual"].Should().Be("2");
    }

    public void AreNotEqualWithDelta_PopulatesExpectedAndActualTextWithNotPrefix()
    {
        Action action = () => Assert.AreNotEqual(5.0f, 4.0f, 2.0f);
        AssertFailedException ex = action.Should().Throw<AssertFailedException>().Which;
        ex.ExpectedText.Should().Be("not 5");
        ex.ActualText.Should().Be("4");
        ex.Data["assert.expected"].Should().Be("not 5");
        ex.Data["assert.actual"].Should().Be("4");
    }

    public void AreNotEqual_FailsWithStructuredMessage()
    {
        Action action = () => Assert.AreNotEqual(0, 0);
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected values to differ.

                notExpected: 0
                actual:      0

                Assert.AreNotEqual(0, 0)
                """);
    }

    public void AreEqual_MultilineExpectedExpression_UsesPlaceholderInCallSite()
    {
        Action action = () => Assert.AreEqual(
            """
            line1
            line2
            """,
            "different");
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().EndWith("Assert.AreEqual(<expected>, \"different\")");
    }

    public void AreEqual_MultilineActualExpression_UsesPlaceholderInCallSite()
    {
        Action action = () => Assert.AreEqual(
            "different",
            """
            line1
            line2
            """);
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().EndWith("Assert.AreEqual(\"different\", <actual>)");
    }

    public void AreNotEqual_MultilineNotExpectedExpression_UsesPlaceholderInCallSite()
    {
        string value = "x";
        Action action = () => Assert.AreNotEqual(
            """
            x
            """,
            value);
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().EndWith("Assert.AreNotEqual(<notExpected>, value)");
    }

    public void AreEqualWithTypeOverridingEqualsShouldWork()
    {
        var a = new TypeOverridesEquals();
        var b = new TypeOverridesEquals();
        Assert.AreEqual(a, b);
    }

    public void AreEqualWithTypeImplementingIEquatableShouldWork()
    {
        var a = new EquatableType();
        var b = new EquatableType();
        Assert.AreEqual(a, b);
    }

    public void AreEqualWithTypeOverridingEqualsUsingCustomerComparerShouldFail()
    {
        static void Action()
        {
            var a = new TypeOverridesEquals();
            var b = new TypeOverridesEquals();
            Assert.AreEqual(a, b, new TypeOverridesEqualsEqualityComparer());
        }

        Action action = Action;
        action.Should().Throw<AssertFailedException>();
    }

    public void AreEqualUsingCustomIEquatable()
    {
        var instanceOfA = new A { Id = "SomeId" };
        var instanceOfB = new B { Id = "SomeId" };

        // This call works because we call the Equals override of "expected".
        // The Equals override of 'B' will return true.
        Assert.AreEqual<object>(instanceOfB, instanceOfA);

        // This one doesn't work, because we call the Equals override of "expected".
        // The Equals override of 'A' will return false.
        Action action = () => Assert.AreEqual<object>(instanceOfA, instanceOfB);
        action.Should().Throw<Exception>();
    }

#pragma warning disable IDE0004

    // IDE0004: at least on param needs to be cast to dynamic so it is more readable if both are cast to dynamic
    public void AreEqualUsingDynamicsDoesNotFail()
    {
        // Assert.AreEqual<dynamic>((dynamic?)null, (dynamic?)null);
        // Assert.AreEqual<dynamic>((dynamic)1, (dynamic)1);
        // Assert.AreEqual<dynamic>((dynamic)"a", (dynamic)"a");
        // Assert.AreEqual<dynamic>((dynamic)'a', (dynamic)'a');
    }

#pragma warning restore IDE0004

    public void GenericAreEqual_InterpolatedString_EqualValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreEqual(o, o, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task GenericAreEqual_InterpolatedString_DifferentValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreEqual(0, 1, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(
                $"""
                Assertion failed. Expected values to be equal.
                User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}

                expected: 0
                actual:   1

                Assert.AreEqual(0, 1)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void GenericAreNotEqual_InterpolatedString_DifferentValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreNotEqual(0, 1, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task GenericAreNotEqual_InterpolatedString_SameValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreNotEqual(0, 0, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(
                $"""
                Assertion failed. Expected values to differ.
                User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}

                notExpected: 0
                actual:      0

                Assert.AreNotEqual(0, 0)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void FloatAreEqual_InterpolatedString_EqualValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreEqual(1.0f, 1.1f, delta: 0.2f, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task FloatAreEqual_InterpolatedString_DifferentValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreEqual(1.0f, 1.1f, 0.001f, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage(
                "1",
                "1.1",
                "0.001",
                "Assert.AreEqual(1.0f, 1.1f, <delta>)",
                $"User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void FloatAreNotEqual_InterpolatedString_DifferentValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreNotEqual(1.0f, 1.1f, 0.001f, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task FloatAreNotEqual_InterpolatedString_SameValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreNotEqual(1.0f, 1.1f, 0.2f, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage(
                "1",
                "1.1",
                "0.2",
                "Assert.AreNotEqual(1.0f, 1.1f, <delta>)",
                $"User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void DecimalAreEqual_InterpolatedString_EqualValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreEqual(1.0m, 1.1m, delta: 0.2m, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task DecimalAreEqual_InterpolatedString_DifferentValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreEqual(1.0m, 1.1m, 0.001m, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage(
                "1.0",
                "1.1",
                "0.001",
                "Assert.AreEqual(1.0m, 1.1m, <delta>)",
                $"User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void DecimalAreNotEqual_InterpolatedString_DifferentValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreNotEqual(1.0m, 1.1m, 0.001m, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task DecimalAreNotEqual_InterpolatedString_SameValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreNotEqual(1.0m, 1.1m, 0.2m, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage(
                "1.0",
                "1.1",
                "0.2",
                "Assert.AreNotEqual(1.0m, 1.1m, <delta>)",
                $"User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void LongAreEqual_InterpolatedString_EqualValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreEqual(1L, 2L, delta: 1L, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task LongAreEqual_InterpolatedString_DifferentValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreEqual(1L, 2L, 0L, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage(
                "1",
                "2",
                "0",
                "Assert.AreEqual(1L, 2L, <delta>)",
                $"User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void LongAreNotEqual_InterpolatedString_DifferentValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreNotEqual(1L, 2L, 0L, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task LongAreNotEqual_InterpolatedString_SameValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreNotEqual(1L, 2L, 1L, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage(
                "1",
                "2",
                "1",
                "Assert.AreNotEqual(1L, 2L, <delta>)",
                $"User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void DoubleAreEqual_InterpolatedString_EqualValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreEqual(1.0d, 1.1d, delta: 0.2d, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task DoubleAreEqual_InterpolatedString_DifferentValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreEqual(1.0d, 1.1d, 0.001d, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage(
                "1",
                "1.1",
                "0.001",
                "Assert.AreEqual(1.0d, 1.1d, <delta>)",
                $"User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void DoubleAreNotEqual_InterpolatedString_DifferentValues_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.AreNotEqual(1.0d, 1.1d, 0.001d, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task DoubleAreNotEqual_InterpolatedString_SameValues_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.AreNotEqual(1.0d, 1.1d, 0.2d, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage(
                "1",
                "1.1",
                "0.2",
                "Assert.AreNotEqual(1.0d, 1.1d, <delta>)",
                $"User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0f, 2.0f, float.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0f, 1.0f, float.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(float.NaN, 1.0f, float.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(float.NaN, float.NaN, float.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0f, float.NaN, float.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0f, 2.0f, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0f, 1.0f, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(float.NaN, 1.0f, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(float.NaN, float.NaN, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0f, float.NaN, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0f, 2.0f, float.NegativeInfinity);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0f, 1.0f, float.NegativeInfinity);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(float.NaN, 1.0f, float.NegativeInfinity);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(float.NaN, float.NaN, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0f, float.NaN, float.NegativeInfinity);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceGreaterThanDeltaPositive_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreEqual(5.0f, 2.0f, 2.0f); // difference is 3. Delta is 2
        action.Should().Throw<Exception>().Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage("5", "2", "2", "Assert.AreEqual(5.0f, 2.0f, <delta>)"));
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceGreaterThanDeltaNegative_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreEqual(2.0f, 5.0f, 2.0f); // difference is -3. Delta is 2
        action.Should().Throw<Exception>().Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage("2", "5", "2", "Assert.AreEqual(2.0f, 5.0f, <delta>)"));
    }

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceLessThanDeltaPositive_DeltaIsNumeric_ShouldPass()
        => Assert.AreEqual(5.0f, 4.0f, 2.0f); // difference is 1. Delta is 2

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceLessThanDeltaNegative_DeltaIsNumeric_ShouldFail()
        => Assert.AreEqual(4.0f, 5.0f, 2.0f); // difference is -1. Delta is 2

    public void FloatAreEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreEqual(5.0f, float.NaN, 2.0f);
        action.Should().Throw<Exception>().Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage("5", "NaN", "2", "Assert.AreEqual(5.0f, float.NaN, <delta>)"));
    }

    public void FloatAreEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreEqual(float.NaN, 5.0f, 2.0f);
        action.Should().Throw<Exception>().Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage("NaN", "5", "2", "Assert.AreEqual(float.NaN, 5.0f, <delta>)"));
    }

    public void FloatAreEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNumeric_ShouldPass()
        => Assert.AreEqual(float.NaN, float.NaN, 2.0f);

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0f, 2.0f, float.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0f, 1.0f, float.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(float.NaN, 1.0f, float.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(float.NaN, float.NaN, float.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0f, float.NaN, float.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0f, 2.0f, -1.0f);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0f, 1.0f, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(float.NaN, 1.0f, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(float.NaN, float.NaN, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0f, float.NaN, -1.0f);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0f, 2.0f, -1.0f);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0f, 1.0f, float.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(float.NaN, 1.0f, float.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(float.NaN, float.NaN, float.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0f, float.NaN, float.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceGreaterThanDeltaPositive_DeltaIsNumeric_ShouldPass()
        => Assert.AreNotEqual(5.0f, 2.0f, 2.0f); // difference is 3. Delta is 2

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceGreaterThanDeltaNegative_DeltaIsNumeric_ShouldPass()
        => Assert.AreNotEqual(2.0f, 5.0f, 2.0f); // difference is -3. Delta is 2

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceLessThanDeltaPositive_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(5.0f, 4.0f, 2.0f); // difference is 1. Delta is 2
        action.Should().Throw<Exception>().Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage("5", "4", "2", "Assert.AreNotEqual(5.0f, 4.0f, <delta>)"));
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceLessThanDeltaNegative_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(4.0f, 5.0f, 2.0f); // difference is -1. Delta is 2
        action.Should().Throw<Exception>().Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage("4", "5", "2", "Assert.AreNotEqual(4.0f, 5.0f, <delta>)"));
    }

    public void FloatAreNotEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNumeric_ShouldPass() => Assert.AreNotEqual(5.0f, float.NaN, 2.0f);

    public void FloatAreNotEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNumeric_ShouldPass()
        => Assert.AreNotEqual(float.NaN, 5.0f, 2.0f);

    public void FloatAreNotEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(float.NaN, float.NaN, 2.0f);
        action.Should().Throw<Exception>().Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage("NaN", "NaN", "2", "Assert.AreNotEqual(float.NaN, float.NaN, <delta>)"));
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0d, 2.0d, double.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0d, 1.0d, double.NaN);
        action.Should().Throw<Exception>().And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(double.NaN, 1.0d, double.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(double.NaN, double.NaN, double.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0d, double.NaN, double.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0d, 2.0d, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0d, 1.0d, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(double.NaN, 1.0d, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(double.NaN, double.NaN, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0d, double.NaN, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0d, 2.0d, double.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0d, 1.0d, double.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(double.NaN, 1.0d, double.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(double.NaN, double.NaN, double.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """, "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreEqual(1.0d, double.NaN, double.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceGreaterThanDeltaPositive_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreEqual(5.0d, 2.0d, 2.0d); // difference is 3. Delta is 2
        action.Should().Throw<Exception>()
            .Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage("5", "2", "2", "Assert.AreEqual(5.0d, 2.0d, <delta>)"));
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceGreaterThanDeltaNegative_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreEqual(2.0d, 5.0d, 2.0d); // difference is -3. Delta is 2
        action.Should().Throw<Exception>()
            .Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage("2", "5", "2", "Assert.AreEqual(2.0d, 5.0d, <delta>)"));
    }

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceLessThanDeltaPositive_DeltaIsNumeric_ShouldPass()
        => Assert.AreEqual(5.0d, 4.0d, 2.0d); // difference is 1. Delta is 2

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceLessThanDeltaNegative_DeltaIsNumeric_ShouldFail()
        => Assert.AreEqual(4.0d, 5.0d, 2.0d); // difference is -1. Delta is 2

    public void DoubleAreEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreEqual(5.0d, double.NaN, 2.0d);
        action.Should().Throw<Exception>()
            .Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage("5", "NaN", "2", "Assert.AreEqual(5.0d, double.NaN, <delta>)"));
    }

    public void DoubleAreEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreEqual(double.NaN, 5.0d, 2.0d);
        action.Should().Throw<Exception>()
            .Which.Message.Should().Be(CreateDeltaAreEqualFailureMessage("NaN", "5", "2", "Assert.AreEqual(double.NaN, 5.0d, <delta>)"));
    }

    public void DoubleAreEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNumeric_ShouldPass()
        => Assert.AreEqual(double.NaN, double.NaN, 2.0d);

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0d, 2.0d, double.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0d, 1.0d, double.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(double.NaN, 1.0d, double.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(double.NaN, double.NaN, double.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNaN_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0d, double.NaN, double.NaN);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0d, 2.0d, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0d, 1.0d, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(double.NaN, 1.0d, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(double.NaN, double.NaN, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNegative_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0d, double.NaN, -1.0d);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualNotEquals_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0d, 2.0d, double.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualEquals_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0d, 1.0d, double.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(double.NaN, 1.0d, double.NegativeInfinity);
        action.Should().Throw<Exception>()
            .And.Message.Should().BeOneOf(
            """
            Specified argument was out of the range of valid values.
            Parameter name: delta
            """,
            "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(double.NaN, double.NaN, double.NegativeInfinity);
        action.Should().Throw<Exception>().And
            .Message.Should().BeOneOf(
                """
                Specified argument was out of the range of valid values.
                Parameter name: delta
                """,
                "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNegativeInf_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(1.0d, double.NaN, double.NegativeInfinity);
        action.Should().Throw<Exception>().And
            .Message.Should().BeOneOf(
                """
                Specified argument was out of the range of valid values.
                Parameter name: delta
                """,
                "Specified argument was out of the range of valid values. (Parameter 'delta')");
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceGreaterThanDeltaPositive_DeltaIsNumeric_ShouldPass()
        => Assert.AreNotEqual(5.0d, 2.0d, 2.0d); // difference is 3. Delta is 2

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceGreaterThanDeltaNegative_DeltaIsNumeric_ShouldPass()
        => Assert.AreNotEqual(2.0d, 5.0d, 2.0d); // difference is -3. Delta is 2

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceLessThanDeltaPositive_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(5.0d, 4.0d, 2.0d); // difference is 1. Delta is 2
        action.Should().Throw<Exception>()
            .Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage("5", "4", "2", "Assert.AreNotEqual(5.0d, 4.0d, <delta>)"));
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNumeric_ExpectedAndActualDifferenceLessThanDeltaNegative_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(4.0d, 5.0d, 2.0d); // difference is -1. Delta is 2
        action.Should().Throw<Exception>()
            .Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage("4", "5", "2", "Assert.AreNotEqual(4.0d, 5.0d, <delta>)"));
    }

    public void DoubleAreNotEqual_ExpectedIsNumeric_ActualIsNaN_DeltaIsNumeric_ShouldPass() => Assert.AreNotEqual(5.0d, double.NaN, 2.0d);

    public void DoubleAreNotEqual_ExpectedIsNaN_ActualIsNumeric_DeltaIsNumeric_ShouldPass()
        => Assert.AreNotEqual(double.NaN, 5.0d, 2.0d);

    public void DoubleAreNotEqual_ExpectedIsNaN_ActualIsNaN_DeltaIsNumeric_ShouldFail()
    {
        Action action = () => Assert.AreNotEqual(double.NaN, double.NaN, 2.0d);
        action.Should().Throw<Exception>()
            .Which.Message.Should().Be(CreateDeltaAreNotEqualFailureMessage("NaN", "NaN", "2", "Assert.AreNotEqual(double.NaN, double.NaN, <delta>)"));
    }

    private static string CreateDeltaAreEqualFailureMessage(string expected, string actual, string delta, string callSite, string? userMessage = null)
    {
        string[] lines = userMessage is null
            ?
            [
                "Assertion failed. Expected values to be equal within tolerance.",
                string.Empty,
                $"expected: {expected}",
                $"actual:   {actual}",
                $"delta:    {delta}",
                string.Empty,
                callSite,
            ]
            :
            [
                "Assertion failed. Expected values to be equal within tolerance.",
                userMessage,
                string.Empty,
                $"expected: {expected}",
                $"actual:   {actual}",
                $"delta:    {delta}",
                string.Empty,
                callSite,
            ];
        return string.Join(Environment.NewLine, lines);
    }

    private static string CreateDeltaAreNotEqualFailureMessage(string notExpected, string actual, string delta, string callSite, string? userMessage = null)
    {
        string[] lines = userMessage is null
            ?
            [
                "Assertion failed. Expected values to differ beyond tolerance.",
                string.Empty,
                $"not expected: {notExpected}",
                $"actual:       {actual}",
                $"delta:        {delta}",
                string.Empty,
                callSite,
            ]
            :
            [
                "Assertion failed. Expected values to differ beyond tolerance.",
                userMessage,
                string.Empty,
                $"not expected: {notExpected}",
                $"actual:       {actual}",
                $"delta:        {delta}",
                string.Empty,
                callSite,
            ];
        return string.Join(Environment.NewLine, lines);
    }

    private class TypeOverridesEquals
    {
        public override bool Equals(object? obj) => true;

        public override int GetHashCode() => throw new NotImplementedException();
    }

    private sealed class EquatableType : IEquatable<EquatableType>
    {
        public bool Equals(EquatableType? other) => true;

        public override bool Equals(object? obj) => Equals(obj as EquatableType);

        public override int GetHashCode() => 0;
    }

    private sealed class TypeOverridesEqualsEqualityComparer : EqualityComparer<TypeOverridesEquals>
    {
        public override bool Equals(TypeOverridesEquals? x, TypeOverridesEquals? y) => false;

        public override int GetHashCode(TypeOverridesEquals obj) => throw new NotImplementedException();
    }

    private class A : IEquatable<A>
    {
        public string Id { get; set; } = string.Empty;

        public bool Equals(A? other)
            => other?.Id == Id;

        public override bool Equals(object? obj)
            => Equals(obj as A);

        public override int GetHashCode()
            => Id.GetHashCode() + 123;
    }

    private class B : IEquatable<A>
    {
        public string Id { get; set; } = string.Empty;

        public override bool Equals(object? obj)
            => Equals(obj as A);

        public bool Equals(A? other)
            => other?.Id == Id;

        public override int GetHashCode()
            => Id.GetHashCode() + 1234;
    }

    public void AreEqualStringDifferenceAtBeginning()
    {
        Action action = () => Assert.AreEqual("baaa", "aaaa");
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have same length (4) and differ at 1 location(s). First difference at index 0.

                expected:   "baaa"
                actual:     "aaaa"
                difference: -^

                Assert.AreEqual("baaa", "aaaa")
                """);
    }

    public void AreEqualStringDifferenceAtEnd()
    {
        Action action = () => Assert.AreEqual("aaaa", "aaab");
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have same length (4) and differ at 1 location(s). First difference at index 3.

                expected:   "aaaa"
                actual:     "aaab"
                difference: ----^

                Assert.AreEqual("aaaa", "aaab")
                """);
    }

    public void AreEqualStringWithSpecialCharactersShouldEscape()
    {
        Action action = () => Assert.AreEqual("aa\ta", "aa a");
        AssertFailedException ex = action.Should().Throw<AssertFailedException>().Which;

        ex.Message.Should().Be(
            """
            Assertion failed. Expected strings to be equal.
            Strings have same length (4) and differ at 1 location(s). First difference at index 2.

            expected:   "aa\ta"
            actual:     "aa a"
            difference: expected [[\t]]; actual [[<space>]]

            Assert.AreEqual("aa\ta", "aa a")
            """);
    }

    public void AreEqualStringDifferenceInMiddle()
    {
        Action action = () => Assert.AreEqual("aaXa", "aaba");
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have same length (4) and differ at 1 location(s). First difference at index 2.

                expected:   "aaXa"
                actual:     "aaba"
                difference: ---^

                Assert.AreEqual("aaXa", "aaba")
                """);
    }

    public void AreEqualLongStringsShowsFullStrings()
    {
        string expected = new string('a', 100) + "b" + new string('c', 100);
        string actual = new string('a', 100) + "d" + new string('c', 100);

        Action action = () => Assert.AreEqual(expected, actual);
        AssertFailedException exception = action.Should().Throw<AssertFailedException>().Which;

        string expectedPreview = $"\"...{new string('a', 46)}b{new string('c', 46)}...\"";
        string actualPreview = $"\"...{new string('a', 46)}d{new string('c', 46)}...\"";
        string difference = new string('-', 50) + "^";
        exception.Message.Should().Be(
            $"""
            Assertion failed. Expected strings to be equal.
            Strings have same length (201) and differ at 1 location(s). First difference at index 100.

            expected near: {expectedPreview}
            actual near:   {actualPreview}
            difference:    {difference}

            expected: "{expected}"
            actual:   "{actual}"

            Assert.AreEqual(expected, actual)
            """);
        exception.ExpectedText.Should().Be($"\"{expected}\"");
        exception.ActualText.Should().Be($"\"{actual}\"");
        exception.Data["assert.expected"].Should().Be($"\"{expected}\"");
        exception.Data["assert.actual"].Should().Be($"\"{actual}\"");
    }

    public void AreEqualStringWithCultureShouldUseEnhancedMessage()
    {
        Action action = () => Assert.AreEqual("aaaa", "aaab", false, CultureInfo.InvariantCulture);
        AssertFailedException ex = action.Should().Throw<AssertFailedException>().Which;

        string expectedMessage = string.Join(
            Environment.NewLine,
            [
                "Assertion failed. Expected strings to be equal.",
                "Strings have same length (4) and differ at 1 location(s). First difference at index 3.",
                string.Empty,
                "expected:   \"aaaa\"",
                "actual:     \"aaab\"",
                "difference: ----^",
                "culture:    ",
                string.Empty,
                "Assert.AreEqual(\"aaaa\", \"aaab\")",
            ]);
        ex.Message.Should().Be(expectedMessage);
    }

    public void AreEqualStringWithDifferentLength()
    {
        Action action = () => Assert.AreEqual("aaaa", "aaa");
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have different lengths (expected: 4, actual: 3) and differ at 1 location(s). First difference at index 3.

                expected:    "aaaa"
                actual:      "aaa"
                difference:  ----^
                code points: expected U+0061; actual <end>

                Assert.AreEqual("aaaa", "aaa")
                """);
    }

    public void AreEqualShorterExpectedString()
    {
        Action action = () => Assert.AreEqual("aaa", "aaab");
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have different lengths (expected: 3, actual: 4) and differ at 1 location(s). First difference at index 3.

                expected:    "aaa"
                actual:      "aaab"
                difference:  ----^
                code points: expected <end>; actual U+0062

                Assert.AreEqual("aaa", "aaab")
                """);
    }

    public void AreEqualStringWithUserMessage()
    {
        Action action = () => Assert.AreEqual("aaaa", "aaab", "My custom message");
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have same length (4) and differ at 1 location(s). First difference at index 3.
                My custom message

                expected:   "aaaa"
                actual:     "aaab"
                difference: ----^

                Assert.AreEqual("aaaa", "aaab")
                """);
    }

    public void AreEqualStringWithEmojis()
    {
        Action action = () => Assert.AreEqual("🥰", "aaab");
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have different lengths (expected: 2, actual: 4) and differ at 1 location(s). First difference at index 0.

                expected:    "🥰"
                actual:      "aaab"
                difference:  -^
                code points: expected U+1F970; actual U+0061

                Assert.AreEqual("🥰", "aaab")
                """);
    }

    public void AreEqualStringSpecificWithIgnoreCaseAndCultureUsesComparisonAwareDiffIndex()
    {
        Action action = () => Assert.AreEqual("straße", "STRAẞE!", true, new CultureInfo("de-DE"));
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have different lengths (expected: 6, actual: 7) and differ at 1 location(s). First difference at index 6.

                expected:    "straße"
                actual:      "STRAẞE!"
                difference:  expected [[<end>]]; actual [[!]]
                code points: expected <end>; actual U+0021
                ignore case: true
                culture:     de-DE

                Assert.AreEqual("straße", "STRAẞE!")
                """);
    }

    public void AreEqualStringSpecificWithNullExpectedUsesStructuredMessage()
    {
        string? expected = null;
        string actual = "string";

        Action action = () => Assert.AreEqual(expected, actual, false);
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.

                expected: null
                actual:   "string"

                Assert.AreEqual(expected, actual)
                """);
    }

    public void AreEqualStringSpecificWithMultilineStringsUsesStructuredMessage()
    {
        string expected = "line one\nline two\nline three";
        string actual = "line one\nLINE TWO\nline three";

        Action action = () => Assert.AreEqual(expected, actual, false);
        AssertFailedException ex = action.Should().Throw<AssertFailedException>().Which;

        ex.Message.Should().Contain("Assertion failed. Expected strings to be equal.");
        ex.Message.Should().Contain("line one");
        ex.Message.Should().Contain("LINE TWO");
        ex.Message.Should().Contain("Assert.AreEqual(expected, actual)");
    }

    public void AreEqualStringSpecificWhenEqualDoesNotThrow()
        => FluentActions.Invoking(() => Assert.AreEqual("Straße", "STRAẞE", true, new CultureInfo("de-DE"))).Should().NotThrow();

    public void AreNotEqualStringSpecificShowsStructuredMessage()
    {
        string notExpected = "A";
        string actual = "A";

        Action action = () => Assert.AreNotEqual(notExpected, actual, false);
        AssertFailedException ex = action.Should().Throw<AssertFailedException>().Which;

        ex.Message.Should().Be(
            """
            Assertion failed. Expected strings to differ.

            not expected: "A"
            actual:       "A"

            Assert.AreNotEqual(notExpected, actual)
            """);
        ex.ExpectedText.Should().Be("not \"A\"");
        ex.ActualText.Should().Be("\"A\"");
        ex.Data["assert.expected"].Should().Be("not \"A\"");
        ex.Data["assert.actual"].Should().Be("\"A\"");
    }

    public void AreNotEqualStringSpecificWithIgnoreCaseAndCultureShowsEvidence()
    {
        Action action = () => Assert.AreNotEqual("Straße", "STRAẞE", true, new CultureInfo("de-DE"));
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to differ (case-insensitive).

                not expected: "Straße"
                actual:       "STRAẞE"
                ignore case:  true
                culture:      de-DE

                Assert.AreNotEqual("Straße", "STRAẞE")
                """);
    }

    public void AreNotEqualStringSpecificWithBothNullShowsStructuredMessage()
    {
        string? notExpected = null;
        string? actual = null;

        Action action = () => Assert.AreNotEqual(notExpected, actual, false);
        action.Should().Throw<AssertFailedException>()
            .Which.Message.Should().Be(
                """
                Assertion failed. Expected strings to differ.

                not expected: null
                actual:       null

                Assert.AreNotEqual(notExpected, actual)
                """);
    }

    public void AreNotEqualStringSpecificWhenDifferentDoesNotThrow()
        => FluentActions.Invoking(() => Assert.AreNotEqual("Straße", "STRASSE!", true, new CultureInfo("de-DE"))).Should().NotThrow();

    public void AreEqualStringDifferenceEscapesMapToRenderedColumns()
    {
        (string Expected, string Actual, string Summary, string ExpectedRendered, string ActualRendered, string Difference)[] cases =
        [
            ("a\tX", "a\tY", "Strings have same length (3) and differ at 1 location(s). First difference at index 2.", "\"a\\tX\"", "\"a\\tY\"", "----^"),
            ("a\nX", "a\nY", "Strings have same length (3) and differ at 1 location(s). First difference at index 2.", "\"a\\nX\"", "\"a\\nY\"", "----^"),
            ("a\r\nX", "a\r\nY", "Strings have same length (4) and differ at 1 location(s). First difference at index 3.", "\"a\\r\\nX\"", "\"a\\r\\nY\"", "------^"),
            ("a\"X", "a\"Y", "Strings have same length (3) and differ at 1 location(s). First difference at index 2.", "\"a\\\"X\"", "\"a\\\"Y\"", "----^"),
            ("a\\X", "a\\Y", "Strings have same length (3) and differ at 1 location(s). First difference at index 2.", "\"a\\\\X\"", "\"a\\\\Y\"", "----^"),
            ("a\u0001X", "a\u0001Y", "Strings have same length (3) and differ at 1 location(s). First difference at index 2.", "\"a\\u0001X\"", "\"a\\u0001Y\"", "--------^"),
            ("a\"", "a\\", "Strings have same length (2) and differ at 1 location(s). First difference at index 1.", "\"a\\\"\"", "\"a\\\\\"", "--^"),
            ("aX", "a\t", "Strings have same length (2) and differ at 1 location(s). First difference at index 1.", "\"aX\"", "\"a\\t\"", "--^"),
        ];

        foreach ((string expected, string actual, string summary, string expectedRendered, string actualRendered, string difference) in cases)
        {
            AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));

            exception.Message.Should().Be(
                $"""
                Assertion failed. Expected strings to be equal.
                {summary}

                expected:   {expectedRendered}
                actual:     {actualRendered}
                difference: {difference}

                Assert.AreEqual(expected, actual)
                """);
        }
    }

    public void AreEqualStringDifferenceEmojiWithAsciiPrefixUsesCaretAndCodePoints()
    {
        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual("abc🌍", "abc🌎"));

        exception.Message.Should().Be(
            """
            Assertion failed. Expected strings to be equal.
            Strings have same length (5) and differ at 1 location(s). First difference at index 4.

            expected:    "abc🌍"
            actual:      "abc🌎"
            difference:  ----^
            code points: expected U+1F30D; actual U+1F30E

            Assert.AreEqual("abc🌍", "abc🌎")
            """);
    }

    public void AreEqualStringDifferenceComposedAndDecomposedTextUsesScalarDiagnostics()
    {
        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual("café", "café"));

        exception.Message.Should().Be(
            """
            Assertion failed. Expected strings to be equal.
            Strings have different lengths (expected: 4, actual: 5) and differ at 1 location(s). First difference at index 3.

            expected:    "café"
            actual:      "café"
            difference:  ----^
            code points: expected U+00E9; actual U+0065 U+0301

            Assert.AreEqual("café", "café")
            """);
    }

    public void AreEqualStringDifferenceUnpairedSurrogatesAreDeterministic()
    {
        string expected = "a\uD800b";
        string actual = "a\uD801b";
        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));

        exception.Message.Should().Be(
            $"""
            Assertion failed. Expected strings to be equal.
            Strings have same length (3) and differ at 1 location(s). First difference at index 1.

            expected:    "{expected}"
            actual:      "{actual}"
            difference:  --^
            code points: expected U+D800; actual U+D801

            Assert.AreEqual(expected, actual)
            """);
        exception.ExpectedText.Should().Be($"\"{expected}\"");
        exception.ActualText.Should().Be($"\"{actual}\"");
    }

    public void AreEqualStringDifferenceUnsafeUnicodePrefixesUseInlineMarkers()
    {
        (string UnsafePrefix, int ExpectedLength, int DifferenceIndex, int BeforeCount, int AfterCount)[] cases =
        [
            ("🌍", 123, 62, 43, 43),
            ("é", 123, 62, 43, 43),
            ("界", 122, 61, 43, 44),
            ("👩‍💻", 126, 65, 41, 42),
            ("👍🏽", 125, 64, 42, 42),
            ("\U0001F3F4\U000E0067\U000E0062\U000E0065\U000E006E\U000E0067\U000E007F", 135, 74, 37, 37),
        ];

        foreach ((string unsafePrefix, int expectedLength, int differenceIndex, int beforeCount, int afterCount) in cases)
        {
            string commonPrefix = new string('a', 60) + unsafePrefix;
            string expected = commonPrefix + "X" + new string('z', 60);
            string actual = commonPrefix + "Y" + new string('z', 60);
            AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));

            string expectedPreview = $"\"...{new string('a', beforeCount)}{unsafePrefix}[[X]]{new string('z', afterCount)}...\"";
            string actualPreview = $"\"...{new string('a', beforeCount)}{unsafePrefix}[[Y]]{new string('z', afterCount)}...\"";
            exception.Message.Should().Be(
                $"""
                Assertion failed. Expected strings to be equal.
                Strings have same length ({expectedLength}) and differ at 1 location(s). First difference at index {differenceIndex}.

                expected near: {expectedPreview}
                actual near:   {actualPreview}
                difference:    mismatch marked with [[...]]

                expected: "{expected}"
                actual:   "{actual}"

                Assert.AreEqual(expected, actual)
                """);
        }
    }

    public void AreEqualStringDifferenceUsesPreviewWhenOnlyOneSideExceedsBudget()
    {
        string longValue = "abc" + new string('z', 120);
        const string shortValue = "abd";

        AssertFailedException longExpected = CaptureAreEqualFailure(() => Assert.AreEqual(longValue, shortValue));
        AssertFailedException longActual = CaptureAreEqualFailure(() => Assert.AreEqual(shortValue, longValue));

        // Only one side exceeds the inline budget, yet both sides switch to the preview layout.
        string longPreview = $"\"abc{new string('z', 93)}...\"";
        longExpected.Message.Should().Be(
            $"""
            Assertion failed. Expected strings to be equal.
            Strings have different lengths (expected: 123, actual: 3) and differ at 1 location(s). First difference at index 2.

            expected near: {longPreview}
            actual near:   "abd"
            difference:    ---^

            expected: "{longValue}"
            actual:   "abd"

            Assert.AreEqual(longValue, shortValue)
            """);
        longActual.Message.Should().Be(
            $"""
            Assertion failed. Expected strings to be equal.
            Strings have different lengths (expected: 3, actual: 123) and differ at 1 location(s). First difference at index 2.

            expected near: "abd"
            actual near:   {longPreview}
            difference:    ---^

            expected: "abd"
            actual:   "{longValue}"

            Assert.AreEqual(shortValue, longValue)
            """);
    }

    public void AreEqualStringDifferenceWhitespaceInLongValueUsesVisibleInlineMarkers()
    {
        string expected = """
                       Assertion failed. Expected strings to be equal.

                       expected: "Entity should not be null.'"
                       actual:   "Entity should not be null."
                       """;
        string actual = """
                     Assertion failed. Expected strings to be equal.

                     expected:    "Entity should not be null.'"
                     actual:      "Entity should not be null."
                     """;

        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));

        exception.Message.Should().Contain("[[<space>]]");
        exception.Message.Should().NotContain("[[ ]]");
        exception.Message.Should().Contain("difference:    mismatch marked with [[...]]");
    }

    public void AreEqualStringDifferenceWhitespaceCharactersRenderUnambiguously()
    {
        (string Expected, string Actual, string Marker)[] cases =
        [
            (new string('a', 120) + " " + "z", new string('a', 120) + "  " + "z", "[[<space>]]"),
            (new string('a', 120) + "\t" + "z", new string('a', 120) + " " + "z", "[[\\t]]"),
            (new string('a', 120) + "\r\n" + "z", new string('a', 120) + " " + "z", "[[\\r\\n]]"),
            (new string('a', 120) + "\u00A0" + "z", new string('a', 120) + " " + "z", "[[\\u00A0]]"),
            (new string('a', 120) + "\u2009" + "z", new string('a', 120) + " " + "z", "[[\\u2009]]"),
        ];

        foreach ((string expected, string actual, string marker) in cases)
        {
            AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));

            exception.Message.Should().Contain(marker);
            exception.Message.Should().NotContain("[[ ]]");
        }
    }

    public void AreEqualStringDifferenceEscapedLengthPreviewAccountsForUnpairedSurrogates()
    {
        string prefix = string.Concat(Enumerable.Repeat("\uD800a", 16));
        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(prefix + "X", prefix + "Y"));
        string renderedContext = string.Concat(Enumerable.Repeat("\\uD800a", 13));

        GetEvidenceValue(exception.Message, "expected near:")
            .Should().Be($"\"...{renderedContext}[[X]]\"");
    }

    public void AreEqualStringDifferenceEscapedLengthPreviewUsesInclusiveBudgetBoundary()
    {
        string prefix = "\uD800" + new string('a', 93);
        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(prefix + "\uD801", prefix + "\uD802"));

        GetEvidenceValue(exception.Message, "expected near:").Should().Contain("\\uD801");
        GetEvidenceValue(exception.Message, "actual near:").Should().Contain("\\uD802");
    }

    public void AreEqualStringDifferenceRenderedLengthHandlesValidAndUnpairedSurrogates()
    {
        string validPairPrefix = string.Concat(Enumerable.Repeat("🌍", 13));
        AssertFailedException validPairException = CaptureAreEqualFailure(
            () => Assert.AreEqual(validPairPrefix + "X", validPairPrefix + "Y"));

        GetEvidenceValue(validPairException.Message, "difference:")
            .Should().Be("expected [[X]]; actual [[Y]]");
        validPairException.Message.Should().NotContain("expected near:");

        string unpairedPrefix = string.Concat(Enumerable.Repeat("\uD800a", 13)) + "aa\uDC00";
        AssertFailedException unpairedException = CaptureAreEqualFailure(
            () => Assert.AreEqual(unpairedPrefix + "X", unpairedPrefix + "Y"));

        GetEvidenceValue(unpairedException.Message, "expected near:").Should().Contain("\\uD800");
    }

    public void AreEqualStringDifferenceTrailingUnpairedHighSurrogatesDoNotReadPastTheEnd()
    {
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual("a\uD800", "a\uD801"));

        exception.Message.Should().Contain("First difference at index 1.");
        exception.Message.Should().Contain("code points: expected U+D800; actual U+D801");
    }

    public void AreEqualStringDifferenceEmptyExpectedStringReportsTheFirstMissingCharacter()
    {
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(string.Empty, "x"));

        exception.Message.Should().Contain("Strings have different lengths (expected: 0, actual: 1)");
        exception.Message.Should().Contain("First difference at index 0.");
        GetEvidenceValue(exception.Message, "expected:").Should().Be("\"\"");
        GetEvidenceValue(exception.Message, "actual:").Should().Be("\"x\"");
    }

    public void AreEqualStringDifferenceLoneCarriageReturnDoesNotMergeWithFollowingText()
    {
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual("a\rX", "a\rY"));

        exception.Message.Should().Contain("First difference at index 2.");
        GetEvidenceValue(exception.Message, "difference:")
            .Should().Be("----^");
    }

    public void AreEqualStringDifferenceCrLfAndLfMismatchPreservesNewlineBoundaries()
    {
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual("a\r\nX", "a\nY"));

        exception.Message.Should().Contain("First difference at index 1.");
        GetEvidenceValue(exception.Message, "difference:")
            .Should().Be("--^");
    }

    public void AreEqualStringDifferenceRegionalIndicatorPrefixDoesNotConsumeAsciiMismatch()
    {
        string flag = "\U0001F1FA\U0001F1F8";
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(flag + "a", flag + "b"));

        exception.Message.Should().Contain("First difference at index 4.");
        GetEvidenceValue(exception.Message, "difference:")
            .Should().Be("expected [[a]]; actual [[b]]");
    }

    public void AreEqualStringDifferenceRegionalIndicatorTripletPairsOnlyTheFirstTwoScalars()
    {
        string firstFlag = "\U0001F1FA\U0001F1F8";
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(firstFlag + "\U0001F1E6", firstFlag + "\U0001F1E7"));

        exception.Message.Should().Contain("First difference at index 5.");
        GetEvidenceValue(exception.Message, "code points:")
            .Should().Be("expected U+1F1E6; actual U+1F1E7");
    }

    public void AreEqualStringDifferenceExtendersAfterLineFeedJoinTheMismatchedTextElement()
    {
        // Grapheme segmentation breaks after a line feed, so these scalars only stay with it through the explicit extender rules.
        (string Extender, string CodePoint)[] cases =
        [
            ("\U0001F3FB", "U+1F3FB"),
            ("\U0001F3FF", "U+1F3FF"),
            ("\U000E0020", "U+E0020"),
            ("\U000E007F", "U+E007F"),
            ("\u0301", "U+0301"),
            ("\u0903", "U+0903"),
            ("\u20DD", "U+20DD"),
            ("\U0001D165", "U+1D165"),
        ];

        foreach ((string extender, string codePoint) in cases)
        {
            AssertFailedException exception = CaptureAreEqualFailure(
                () => Assert.AreEqual("\n" + extender, "\nx"));

            GetEvidenceValue(exception.Message, "code points:")
                .Should().Be($"expected U+000A {codePoint}; actual U+0078", codePoint);
        }
    }

    public void AreEqualStringDifferenceScalarsOutsideJoiningRangesStaySeparateTextElements()
    {
        (string Prefix, string ExpectedScalar, string ActualScalar, string ExpectedCodePoints, string ActualCodePoints)[] cases =
        [
            ("a", "\U000F0000", "\U000F0001", "U+F0000", "U+F0001"),
            ("a", "\U0001F1E6", "\U0001F1E7", "U+1F1E6", "U+1F1E7"),
            ("\U0001F600", "\U0001F600", "\U0001F601", "U+1F600", "U+1F601"),
        ];

        foreach ((string prefix, string expectedScalar, string actualScalar, string expectedCodePoints, string actualCodePoints) in cases)
        {
            AssertFailedException exception = CaptureAreEqualFailure(
                () => Assert.AreEqual(prefix + expectedScalar, prefix + actualScalar));

            GetEvidenceValue(exception.Message, "code points:")
                .Should().Be($"expected {expectedCodePoints}; actual {actualCodePoints}", expectedCodePoints);
        }
    }

    public void AreEqualStringDifferenceShortValueWithOversizedTextElementOnOneSideUsesFragments()
    {
        string expected = "a" + new string('\u0301', 50);

        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, "b"));

        GetEvidenceValue(exception.Message, "difference:")
            .Should().Be("expected [[<text element>]]; actual [[b]]");
        exception.Message.Should().NotContain("expected near:");
    }

    public void AreEqualStringDifferenceRenderedLengthAtPreviewBudgetUsesShortDiagnostic()
    {
        // 99 characters plus the surrounding quotes render to exactly the 101-character preview budget.
        string prefix = new('a', 98);

        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(prefix + "X", prefix + "Y"));

        GetEvidenceValue(exception.Message, "difference:").Should().Be(new string('-', 99) + "^");
        exception.Message.Should().NotContain("expected near:");
    }

    public void AreEqualStringDifferenceFormatterChangingOnlyOneValueSuppressesLocatorDiagnostics()
    {
        using (Assert.AddValueFormatter<string>(value => value == "secret" ? "<redacted>" : null))
        {
            AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual("secret", "public"));

            exception.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have same length (6) and differ at 1 location(s). First difference at index 0.

                expected: <redacted>
                actual:   "public"

                Assert.AreEqual("secret", "public")
                """);
        }

        using (Assert.AddValueFormatter<string>(value => value == "public" ? "<redacted>" : null))
        {
            AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual("secret", "public"));

            GetEvidenceValue(exception.Message, "actual:").Should().Be("<redacted>");
            exception.Message.Should().NotContain("difference:");
        }
    }

    public void AreEqualStringDifferenceLeadingUnpairedLowSurrogateKeepsFollowingMismatchSafe()
    {
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual("\uDC00x", "\uDC00y"));

        exception.Message.Should().Contain("First difference at index 1.");
        GetEvidenceValue(exception.Message, "difference:")
            .Should().Be("expected [[x]]; actual [[y]]");
    }

    public void AreEqualStringDifferenceUnpairedLowSurrogateAfterJoinerHasStableMismatchEvidence()
    {
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual("\u200D\uDC00", "\u200D\uDC01"));

        exception.Message.Should().Contain("First difference at index 1.");
        GetEvidenceValue(exception.Message, "code points:")
            .Should().Be("expected U+200D U+DC00; actual U+200D U+DC01");
    }

    public void AreEqualStringDifferenceUnpairedLowSurrogateDoesNotJoinFollowingEmoji()
    {
        string prefix = "\u200D\uDC00";
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(prefix + "🌍", prefix + "🌎"));

        exception.Message.Should().Contain("First difference at index 3.");
        GetEvidenceValue(exception.Message, "code points:")
            .Should().Be("expected U+1F30D; actual U+1F30E");
    }

    public void AreEqualStringDifferencePreviewPreservesSpecialEscapesInContext()
    {
        string prefix = new string('a', 60) + "\uD800\u0007";
        string suffix = "\u0008\uD801" + new string('b', 60);
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(prefix + "X" + suffix, prefix + "Y" + suffix));

        GetEvidenceValue(exception.Message, "expected near:")
            .Should().Contain("\\uD800\\u0007[[X]]\\u0008\\uD801");
    }

    public void AreEqualStringDifferencePreviewEscapesUnpairedSurrogateMismatches()
    {
        string prefix = new string('a', 60);
        string suffix = new string('b', 60);
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(prefix + "\uD800" + suffix, prefix + "\uD801" + suffix));

        GetEvidenceValue(exception.Message, "expected near:").Should().Contain("\\uD800");
        GetEvidenceValue(exception.Message, "actual near:").Should().Contain("\\uD801");
    }

    public void AreEqualStringDifferencePreviewUsesBasicEscapesForControlMismatches()
    {
        string prefix = new string('a', 60);
        string suffix = new string('b', 60);
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(prefix + "\u0007" + suffix, prefix + "\u0008" + suffix));

        GetEvidenceValue(exception.Message, "expected near:").Should().Contain("\\u0007");
        GetEvidenceValue(exception.Message, "actual near:").Should().Contain("\\u0008");
    }

    public void AreEqualStringDifferencePreviewDoesNotMarkAnIncludedBeginningAsOmitted()
    {
        string prefix = "0123456789";
        string suffix = new string('b', 100);
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(prefix + "X" + suffix, prefix + "Y" + suffix));

        GetEvidenceValue(exception.Message, "expected near:").Should().StartWith($"\"{prefix}X");
        GetEvidenceValue(exception.Message, "actual near:").Should().StartWith($"\"{prefix}Y");
    }

    public void AreEqualStringDifferencePreviewMarksAnOmittedSuffixWhenNoFollowingTokenFits()
    {
        string oversizedTextElement = "a" + new string('\u0301', 120);
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual("X" + oversizedTextElement, "Y" + oversizedTextElement));

        GetEvidenceValue(exception.Message, "expected near:").Should().Be("\"X...\"");
        GetEvidenceValue(exception.Message, "actual near:").Should().Be("\"Y...\"");
    }

    public void AreEqualStringDifferenceTextElementAtPlaceholderThresholdIsRendered()
    {
        string combiningTextElement = "a" + new string('\u0301', 49);
        string actualTextElement = "b" + new string('\u0301', 49);
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(combiningTextElement + new string('z', 60), actualTextElement + new string('z', 60)));

        GetEvidenceValue(exception.Message, "expected near:").Should().Contain(combiningTextElement);
        GetEvidenceValue(exception.Message, "expected near:").Should().NotContain("<text element>");
        GetEvidenceValue(exception.Message, "difference:").Should().Be("-^");
    }

    public void AreEqualStringDifferenceOversizedTextElementsUsePlaceholder()
    {
        string expected = "a" + new string('\u0301', 60) + new string('z', 100);
        string actual = "b" + new string('\u0301', 60) + new string('z', 100);
        string preview = $"\"[[<text element>]]{new string('z', 78)}...\"";
        const string ExpectedCodePoints = "U+0061 U+0301 U+0301 U+0301 U+0301 U+0301 U+0301 U+0301 ... (+53 code points)";
        const string ActualCodePoints = "U+0062 U+0301 U+0301 U+0301 U+0301 U+0301 U+0301 U+0301 ... (+53 code points)";

        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));

        exception.Message.Should().Be(
            $"""
            Assertion failed. Expected strings to be equal.
            Strings have same length (161) and differ at 1 location(s). First difference at index 0.

            expected near: {preview}
            actual near:   {preview}
            difference:    mismatch marked with [[...]]
            code points:   expected {ExpectedCodePoints}; actual {ActualCodePoints}

            expected: "{expected}"
            actual:   "{actual}"

            Assert.AreEqual(expected, actual)
            """);
    }

    public void AreEqualStringSpecificCultureComparisonPreservesUnequalDifferenceCursors()
    {
        string expected = "aﬁX";
        string actual = "AFIY";
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(expected, actual, true, new CultureInfo("en-US")));

        exception.Message.Should().Be(
            """
            Assertion failed. Expected strings to be equal.
            Strings have different lengths (expected: 3, actual: 4) and differ at 1 location(s). First difference at index 2.

            expected:    "aﬁX"
            actual:      "AFIY"
            difference:  expected [[X]]; actual [[Y]]
            ignore case: true
            culture:     en-US

            Assert.AreEqual(expected, actual)
            """);
    }

    public void AreEqualStringSpecificCultureComparisonContinuesAfterMatchingWindow()
    {
        string expected = "aﬁbcX";
        string actual = "AFIbcY";
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(expected, actual, true, new CultureInfo("en-US")));

        exception.Message.Should().Be(
            """
            Assertion failed. Expected strings to be equal.
            Strings have different lengths (expected: 5, actual: 6) and differ at 1 location(s). First difference at index 4.

            expected:    "aﬁbcX"
            actual:      "AFIbcY"
            difference:  expected [[X]]; actual [[Y]]
            ignore case: true
            culture:     en-US

            Assert.AreEqual(expected, actual)
            """);
    }

    public void AreEqualStringSpecificInvariantCultureIgnoreCase_UsesComparisonAwareDiffIndex()
    {
        string expected = "aﬁbcX";
        string actual = "AFIbcY";
        AssertFailedException exception = CaptureAreEqualFailure(
            () => Assert.AreEqual(expected, actual, true, CultureInfo.InvariantCulture));

        exception.Message.Should().Contain("Strings have different lengths (expected: 5, actual: 6) and differ at 1 location(s). First difference at index 4.")
            .And.Contain("difference:  expected [[X]]; actual [[Y]]");
    }

    public void AreEqualStringSpecificCaseSensitiveDifferentCharacters_DoesNotReportCaseOnlyDifference()
    {
        string expected = "a";
        string actual = "b";
        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual, false));

        exception.Message.Should().NotContain("Strings differ only in case.");
    }

    public void AreEqualStringSpecificNullOperand_DoesNotReadCultureCompareInfoAgainWhileFormatting()
    {
        AssertFailedException expectedNull = CaptureAreEqualFailure(
            () => Assert.AreEqual(null, "x", false, new SingleCompareInfoReadCulture()));
        AssertFailedException actualNull = CaptureAreEqualFailure(
            () => Assert.AreEqual("x", null, false, new SingleCompareInfoReadCulture()));

        expectedNull.Message.Should().NotContain("Strings differ only in case.");
        actualNull.Message.Should().NotContain("Strings differ only in case.");
    }

    public void AreEqualStringSpecificInvariantCultureCaseSensitive_ReportsOrdinalDifferenceBeforeCanonicalForm()
    {
        string expected = "caféX";
        string actual = "cafe\u0301Y";
        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual, false));

        exception.Message.Should().Contain("First difference at index 3.")
            .And.Contain("code points: expected U+00E9; actual U+0065 U+0301");
    }

    public void AreEqualStringSpecificCultureComparisonAlignsThreeCharacterWindowsAtStringBoundaries()
    {
        AssertFailedException expectedEnd = CaptureAreEqualFailure(
            () => Assert.AreEqual("AFFI", "AﬃX", true, new CultureInfo("en-US")));
        expectedEnd.Message.Should().Be(
            """
            Assertion failed. Expected strings to be equal.
            Strings have different lengths (expected: 4, actual: 3) and differ at 1 location(s). First difference at index 2.

            expected:    "AFFI"
            actual:      "AﬃX"
            difference:  expected [[<end>]]; actual [[X]]
            code points: expected <end>; actual U+0058
            ignore case: true
            culture:     en-US

            Assert.AreEqual("AFFI", "AﬃX")
            """);

        AssertFailedException actualEnd = CaptureAreEqualFailure(
            () => Assert.AreEqual("AﬃX", "AFFI", true, new CultureInfo("en-US")));
        actualEnd.Message.Should().Be(
            """
            Assertion failed. Expected strings to be equal.
            Strings have different lengths (expected: 3, actual: 4) and differ at 1 location(s). First difference at index 2.

            expected:    "AﬃX"
            actual:      "AFFI"
            difference:  expected [[X]]; actual [[<end>]]
            code points: expected U+0058; actual <end>
            ignore case: true
            culture:     en-US

            Assert.AreEqual("AﬃX", "AFFI")
            """);
    }

    public void AreEqualStringSpecificCultureOverloads_NullCulture_ReportParameterFailure()
    {
        Action areEqual = () => Assert.AreEqual("A", "B", true, (CultureInfo)null!);
        areEqual.Should().ThrowExactly<AssertFailedException>()
            .WithMessage("Assert.AreEqual failed. The parameter 'culture' is invalid. The value cannot be null.");

        Action areNotEqual = () => Assert.AreNotEqual("A", "A", true, (CultureInfo)null!);
        areNotEqual.Should().ThrowExactly<AssertFailedException>()
            .WithMessage("Assert.AreNotEqual failed. The parameter 'culture' is invalid. The value cannot be null.");

        Action areEqualWithDefaultHandler = InvokeAreEqualCultureOverloadWithNullCultureAndDefaultHandler;
        areEqualWithDefaultHandler.Should().ThrowExactly<AssertFailedException>()
            .WithMessage("Assert.AreEqual failed. The parameter 'culture' is invalid. The value cannot be null.");

        Action areNotEqualWithDefaultHandler = InvokeAreNotEqualCultureOverloadWithNullCultureAndDefaultHandler;
        areNotEqualWithDefaultHandler.Should().ThrowExactly<AssertFailedException>()
            .WithMessage("Assert.AreNotEqual failed. The parameter 'culture' is invalid. The value cannot be null.");
    }

    private static void InvokeAreEqualCultureOverloadWithNullCultureAndDefaultHandler()
    {
        Assert.AssertNonGenericAreEqualInterpolatedStringHandler message = default;
        Assert.AreEqual("A", "B", true, null!, ref message);
    }

    private static void InvokeAreNotEqualCultureOverloadWithNullCultureAndDefaultHandler()
    {
        Assert.AssertNonGenericAreNotEqualInterpolatedStringHandler message = default;
        Assert.AreNotEqual("A", "A", true, null!, ref message);
    }

    public void AreEqualStringSpecificEmptyArgumentExpressionsUseDiagnosticPlaceholders()
    {
        AssertFailedException areEqualExpectedPlaceholder = CaptureAreEqualFailure(
            () => Assert.AreEqual("A", "B", false, expectedExpression: string.Empty, actualExpression: "actual"));
        areEqualExpectedPlaceholder.Message.Should().EndWith("Assert.AreEqual(<expected>, actual)");

        AssertFailedException areEqualActualPlaceholder = CaptureAreEqualFailure(
            () => Assert.AreEqual("A", "B", false, expectedExpression: "expected", actualExpression: string.Empty));
        areEqualActualPlaceholder.Message.Should().EndWith("Assert.AreEqual(expected, <actual>)");

        AssertFailedException areNotEqualExpectedPlaceholder = CaptureAreEqualFailure(
            () => Assert.AreNotEqual("A", "A", false, notExpectedExpression: string.Empty, actualExpression: "actual"));
        areNotEqualExpectedPlaceholder.Message.Should().EndWith("Assert.AreNotEqual(<notExpected>, actual)");

        AssertFailedException areNotEqualActualPlaceholder = CaptureAreEqualFailure(
            () => Assert.AreNotEqual("A", "A", false, notExpectedExpression: "notExpected", actualExpression: string.Empty));
        areNotEqualActualPlaceholder.Message.Should().EndWith("Assert.AreNotEqual(notExpected, <actual>)");
    }

    public void AreEqualStringDifferenceAsciiDeleteInPreviewUsesEscapedCaretWithoutCodePointDiagnostic()
    {
        string prefix = new string('a', 150) + '\u007F';
        string expected = prefix + '\u007F' + new string('z', 60);
        string actual = prefix + '\u0001' + new string('z', 60);

        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));

        exception.Message.Should().Contain($"expected near: \"...{new string('a', 40)}\\u007F\\u007F{new string('z', 41)}...\"");
        exception.Message.Should().Contain($"actual near:   \"...{new string('a', 40)}\\u007F\\u0001{new string('z', 41)}...\"");
        exception.Message.Should().Contain($"difference:    {new string('-', 50)}^");
        exception.Message.Should().NotContain("code points:");
    }

    public void AreEqualGenericAndStringSpecificOverloadsHaveMatchingDiagnostics()
    {
        string expected = "aaXa";
        string actual = "aaba";

        AssertFailedException generic = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));
        AssertFailedException stringSpecific = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual, false));

        stringSpecific.Message.Should().Be(generic.Message);
        stringSpecific.ExpectedText.Should().Be(generic.ExpectedText);
        stringSpecific.ActualText.Should().Be(generic.ActualText);
    }

    public void AreEqualStringDifferenceWithRedactingFormatterSuppressesRawLocatorDiagnostics()
    {
        string expected = new string('x', 200) + "A";
        string actual = new string('x', 200) + "B";

        using (Assert.AddValueFormatter<string>(_ => "<redacted>"))
        {
            AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));

            exception.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have same length (201) and differ at 1 location(s). First difference at index 200.

                expected: <redacted>
                actual:   <redacted>

                Assert.AreEqual(expected, actual)
                """);
            exception.ExpectedText.Should().Be("<redacted>");
            exception.ActualText.Should().Be("<redacted>");
            exception.Data["assert.expected"].Should().Be("<redacted>");
            exception.Data["assert.actual"].Should().Be("<redacted>");
        }
    }

    public void AreEqualStringDifferenceWithUnrelatedFormatterPreservesCaret()
    {
        using (Assert.AddValueFormatter<DateTime>(_ => "<date>"))
        {
            AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual("aaXa", "aaba"));

            exception.Message.Should().Be(
                """
                Assertion failed. Expected strings to be equal.
                Strings have same length (4) and differ at 1 location(s). First difference at index 2.

                expected:   "aaXa"
                actual:     "aaba"
                difference: ---^

                Assert.AreEqual("aaXa", "aaba")
                """);
        }
    }

    public void AreEqualHundredThousandCharacterStringsHaveBoundedMiddlePreview()
        => AssertHundredThousandCharacterPreviewIsBounded(50_000);

    public void AreEqualHundredThousandCharacterStringsHaveBoundedNearEndPreview()
        => AssertHundredThousandCharacterPreviewIsBounded(99_998);

    private static void AssertHundredThousandCharacterPreviewIsBounded(int differenceIndex)
    {
        const int InputLength = 100_000;
        string expected = new('a', InputLength);
        char[] actualCharacters = expected.ToCharArray();
        actualCharacters[differenceIndex] = 'b';
        string actual = new(actualCharacters);

        AssertFailedException exception = CaptureAreEqualFailure(() => Assert.AreEqual(expected, actual));
        (string expectedPreview, string actualPreview, string difference) = differenceIndex switch
        {
            50_000 => (
                $"\"...{new string('a', 93)}...\"",
                $"\"...{new string('a', 46)}b{new string('a', 46)}...\"",
                new string('-', 50) + "^"),
            99_998 => (
                $"\"...{new string('a', 96)}\"",
                $"\"...{new string('a', 94)}ba\"",
                new string('-', 98) + "^"),
            _ => throw new InvalidOperationException($"Unexpected difference index: {differenceIndex}."),
        };

        exception.Message.Should().Be(
            $"""
            Assertion failed. Expected strings to be equal.
            Strings have same length (100000) and differ at 1 location(s). First difference at index {differenceIndex}.

            expected near: {expectedPreview}
            actual near:   {actualPreview}
            difference:    {difference}

            expected: "{expected}"
            actual:   "{actual}"

            Assert.AreEqual(expected, actual)
            """);

        string renderedExpectedPreview = GetEvidenceValue(exception.Message, "expected near:");
        string renderedActualPreview = GetEvidenceValue(exception.Message, "actual near:");
        string renderedDifference = GetEvidenceValue(exception.Message, "difference:");

        renderedExpectedPreview.Length.Should().BeLessThanOrEqualTo(101);
        renderedActualPreview.Length.Should().BeLessThanOrEqualTo(101);
        renderedDifference.Length.Should().BeLessThanOrEqualTo(102);
        renderedDifference.Count(character => character == '^').Should().Be(1);
        exception.Message.IndexOf("expected near:", StringComparison.Ordinal)
            .Should().BeLessThan(exception.Message.IndexOf($"{Environment.NewLine}{Environment.NewLine}expected:", StringComparison.Ordinal));
        exception.ExpectedText.Should().Be($"\"{expected}\"");
        exception.ActualText.Should().Be($"\"{actual}\"");
        exception.Data["assert.expected"].Should().Be($"\"{expected}\"");
        exception.Data["assert.actual"].Should().Be($"\"{actual}\"");
    }

    private static AssertFailedException CaptureAreEqualFailure(Action action)
        => action.Should().Throw<AssertFailedException>().Which;

    private static string GetEvidenceValue(string message, string label)
    {
        string line = message.Split([Environment.NewLine], StringSplitOptions.None)
            .Single(line => line.StartsWith(label, StringComparison.Ordinal));
        return line.Substring(label.Length).TrimStart();
    }

    public void Equality_ReferenceComparerInterpolatedMessages_AreLazyAndKeepEqualTextOperands()
    {
        string expected = new(['s', 'a', 'm', 'e']);
        string actual = new(['s', 'a', 'm', 'e']);
        var comparer = new IdentityStringComparer();
        int formatCalls = 0;
        string Format()
        {
            formatCalls++;
            return "comparer context";
        }

        Assert.AreEqual(expected, expected, comparer, $"{Format()}");
        Assert.AreNotEqual(expected, actual, comparer, $"{Format()}");
        formatCalls.Should().Be(0);

        Action equal = () => Assert.AreEqual(expected, actual, comparer, $"{Format()}");
        AssertFailedException equalFailure = equal.Should().ThrowExactly<AssertFailedException>().Which;
        equalFailure.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected strings to be equal.
            comparer context

            expected: "same"
            actual:   "same"

            Assert.AreEqual(expected, actual)
            """.Replace("\r\n", "\n"));
        equalFailure.ExpectedText.Should().Be("\"same\"");
        equalFailure.ActualText.Should().Be("\"same\"");
        formatCalls.Should().Be(1);

        Action notEqual = () => Assert.AreNotEqual(expected, expected, comparer, $"{Format()}");
        notEqual.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to differ.
            comparer context

            notExpected: "same"
            actual:      "same"

            Assert.AreNotEqual(expected, expected)
            """);
        formatCalls.Should().Be(2);
    }

    public void StringEquality_InterpolatedOverloads_RespectCaseCultureAndLazyMessages()
    {
        (bool ExplicitCulture, bool IgnoreCase, string Equivalent)[] cases =
        [
            (false, false, "i"),
            (false, true, "I"),
            (true, false, "i"),
            (true, true, "İ"),
        ];
        foreach ((bool explicitCulture, bool ignoreCase, string equivalent) in cases)
        {
            int formatCalls = 0;
            string expected = "i";
            var culture = new CultureInfo("tr-TR");
            string Format()
            {
                formatCalls++;
                return "string context";
            }

            if (explicitCulture)
            {
                Assert.AreEqual(expected, equivalent, ignoreCase, culture, "unused");
                Assert.AreNotEqual(expected, "x", ignoreCase, culture, "unused");
            }
            else
            {
                Assert.AreEqual(expected, equivalent, ignoreCase, "unused");
                Assert.AreNotEqual(expected, "x", ignoreCase, "unused");
            }

            InvokeEqual(equivalent);
            InvokeNotEqual("x");
            formatCalls.Should().Be(0);

            Action equal = () => InvokeEqual(null);
            AssertFailedException equalFailure = equal.Should().ThrowExactly<AssertFailedException>().Which;
            string equalRows = ignoreCase
                ? "expected:    \"i\"\nactual:      null\nignore case: true"
                : "expected: \"i\"\nactual:   null";
            if (explicitCulture)
            {
                equalRows += ignoreCase ? "\nculture:     tr-TR" : "\nculture:  tr-TR";
            }

            string equalMessage = $"""
                Assertion failed. Expected strings to be equal.
                string context

                {equalRows}

                Assert.AreEqual(expected, actual)
                """;
            equalFailure.Message.Replace("\r\n", "\n").Should().Be(equalMessage.Replace("\r\n", "\n"));
            equalFailure.ExpectedText.Should().Be("\"i\"");
            equalFailure.ActualText.Should().Be("null");
            formatCalls.Should().Be(1);

            Action notEqual = () => InvokeNotEqual(equivalent);
            AssertFailedException notEqualFailure = notEqual.Should().ThrowExactly<AssertFailedException>().Which;
            string notEqualRows = $"not expected: \"i\"\nactual:       \"{equivalent}\"";
            if (ignoreCase)
            {
                notEqualRows += "\nignore case:  true";
            }

            if (explicitCulture)
            {
                notEqualRows += "\nculture:      tr-TR";
            }

            string summary = ignoreCase ? "Expected strings to differ (case-insensitive)." : "Expected strings to differ.";
            string notEqualMessage = $"""
                Assertion failed. {summary}
                string context

                {notEqualRows}

                Assert.AreNotEqual(expected, actual)
                """;
            notEqualFailure.Message.Replace("\r\n", "\n").Should().Be(notEqualMessage.Replace("\r\n", "\n"));
            notEqualFailure.ExpectedText.Should().Be("not \"i\"");
            notEqualFailure.ActualText.Should().Be($"\"{equivalent}\"");
            formatCalls.Should().Be(2);

            void InvokeEqual(string? actual)
            {
                if (explicitCulture)
                {
                    Assert.AreEqual(expected, actual, ignoreCase, culture, $"{Format()}");
                }
                else
                {
                    Assert.AreEqual(expected, actual, ignoreCase, $"{Format()}");
                }
            }

            void InvokeNotEqual(string? actual)
            {
                if (explicitCulture)
                {
                    Assert.AreNotEqual(expected, actual, ignoreCase, culture, $"{Format()}");
                }
                else
                {
                    Assert.AreNotEqual(expected, actual, ignoreCase, $"{Format()}");
                }
            }
        }
    }

    public void StringEquality_InterpolatedNullCulture_RejectsBeforeFormatting()
    {
        int formatCalls = 0;
        string Format()
        {
            formatCalls++;
            return "must not evaluate";
        }

        Action equal = () => Assert.AreEqual("a", "b", false, null!, $"{Format()}");
        Action notEqual = () => Assert.AreNotEqual("a", "b", false, null!, $"{Format()}");
        foreach (Action action in new[] { equal, notEqual })
        {
            action.Should().ThrowExactly<ArgumentNullException>().Which.ParamName.Should().Be("culture");
        }

        formatCalls.Should().Be(0);
    }

    public void NumericDelta_ScopedFailureContinuesForDecimalAndLong()
    {
        (Action Accepted, Action Rejected, string Message)[] cases =
        [
            (() => Assert.AreEqual(10m, 11m, 1m), () => Assert.AreEqual(10m, 12m, 1m),
                CreateDeltaAreEqualFailureMessage("10", "12", "1", "Assert.AreEqual(10m, 12m, <delta>)")),
            (() => Assert.AreNotEqual(10m, 12m, 1m), () => Assert.AreNotEqual(10m, 11m, 1m),
                CreateDeltaAreNotEqualFailureMessage("10", "11", "1", "Assert.AreNotEqual(10m, 11m, <delta>)")),
            (() => Assert.AreEqual(10L, 11L, 1L), () => Assert.AreEqual(10L, 12L, 1L),
                CreateDeltaAreEqualFailureMessage("10", "12", "1", "Assert.AreEqual(10L, 12L, <delta>)")),
            (() => Assert.AreNotEqual(10L, 12L, 1L), () => Assert.AreNotEqual(10L, 11L, 1L),
                CreateDeltaAreNotEqualFailureMessage("10", "11", "1", "Assert.AreNotEqual(10L, 11L, <delta>)")),
        ];
        foreach ((Action accepted, Action rejected, string message) in cases)
        {
            accepted.Should().NotThrow();
            int continued = 0;
            Action scoped = () =>
            {
                using (Assert.Scope())
                {
                    rejected();
                    continued++;
                }
            };
            scoped.Should().ThrowExactly<AssertFailedException>().WithMessage(message);
            continued.Should().Be(1);
        }
    }

    public void AreEqual_DoubleDeltaWithMultilineExpressions_UsesParameterPlaceholders()
    {
        Action actualMultiline = () => Assert.AreEqual(1.0, 2.0, 0.1, string.Empty, string.Empty, "a");
        actualMultiline.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to be equal within tolerance.

            expected: 1
            actual:   2
            delta:    0.1

            Assert.AreEqual(<expected>, a, <delta>)
            """);

        Action expectedOnly = () => Assert.AreEqual(1.0, 2.0, 0.1, string.Empty, "e", string.Empty);
        expectedOnly.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to be equal within tolerance.

            expected: 1
            actual:   2
            delta:    0.1

            Assert.AreEqual(e, <actual>, <delta>)
            """);

        Action notEqualActual = () => Assert.AreNotEqual(1.0, 1.0, 0.1, string.Empty, string.Empty, "a");
        notEqualActual.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to differ beyond tolerance.

            not expected: 1
            actual:       1
            delta:        0.1

            Assert.AreNotEqual(<notExpected>, a, <delta>)
            """);

        Action notEqualExpected = () => Assert.AreNotEqual(1.0, 1.0, 0.1, string.Empty, "e", string.Empty);
        notEqualExpected.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to differ beyond tolerance.

            not expected: 1
            actual:       1
            delta:        0.1

            Assert.AreNotEqual(e, <actual>, <delta>)
            """);
    }

    public void AreEqual_DeltaHandlersWithFailingValues_FormatMessage()
    {
        string note = "note";

        Action floatValues = () => Assert.AreEqual(1f, 2f, 0.1f, $"{note}");
        floatValues.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to be equal within tolerance.
            note

            expected: 1
            actual:   2
            delta:    0.1

            Assert.AreEqual(1f, 2f, <delta>)
            """);

        Action decimalValues = () => Assert.AreEqual(1m, 2m, 0.1m, $"{note}");
        decimalValues.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to be equal within tolerance.
            note

            expected: 1
            actual:   2
            delta:    0.1

            Assert.AreEqual(1m, 2m, <delta>)
            """);

        Action doubleValues = () => Assert.AreEqual(1d, 2d, 0.1d, $"{note}");
        doubleValues.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to be equal within tolerance.
            note

            expected: 1
            actual:   2
            delta:    0.1

            Assert.AreEqual(1d, 2d, <delta>)
            """);

        Action longValues = () => Assert.AreEqual(1L, 5L, 1L, $"{note}");
        longValues.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to be equal within tolerance.
            note

            expected: 1
            actual:   5
            delta:    1

            Assert.AreEqual(1L, 5L, <delta>)
            """);
    }

    public void AreNotEqual_DeltaHandlersWithFailingValues_FormatMessage()
    {
        string note = "note";

        Action floatValues = () => Assert.AreNotEqual(1f, 1f, 0.1f, $"{note}");
        floatValues.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to differ beyond tolerance.
            note

            not expected: 1
            actual:       1
            delta:        0.1

            Assert.AreNotEqual(1f, 1f, <delta>)
            """);

        Action decimalValues = () => Assert.AreNotEqual(1m, 1m, 0.1m, $"{note}");
        decimalValues.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to differ beyond tolerance.
            note

            not expected: 1
            actual:       1
            delta:        0.1

            Assert.AreNotEqual(1m, 1m, <delta>)
            """);

        Action doubleValues = () => Assert.AreNotEqual(1d, 1d, 0.1d, $"{note}");
        doubleValues.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to differ beyond tolerance.
            note

            not expected: 1
            actual:       1
            delta:        0.1

            Assert.AreNotEqual(1d, 1d, <delta>)
            """);

        Action longValues = () => Assert.AreNotEqual(1L, 1L, 1L, $"{note}");
        longValues.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected values to differ beyond tolerance.
            note

            not expected: 1
            actual:       1
            delta:        1

            Assert.AreNotEqual(1L, 1L, <delta>)
            """);
    }

    private sealed class IdentityStringComparer : IEqualityComparer<string>
    {
        public bool Equals(string? x, string? y) => ReferenceEquals(x, y);

        public int GetHashCode(string obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }

    private sealed class SingleCompareInfoReadCulture : CultureInfo
    {
        private int _compareInfoReads;

        public SingleCompareInfoReadCulture()
            : base("en-US")
        {
        }

        public override CompareInfo CompareInfo
            => ++_compareInfoReads == 1
                ? base.CompareInfo
                : throw new InvalidOperationException("CompareInfo was read more than once.");
    }
}
