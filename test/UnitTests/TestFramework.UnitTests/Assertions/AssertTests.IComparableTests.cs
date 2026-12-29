// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public partial class AssertTests : TestContainer
{
    #region IsGreaterThan tests

    public void IsGreaterThanShouldNotThrowWhenActualIsGreater() =>
        Assert.IsGreaterThan(5, 10);

    public void IsGreaterThanShouldWorkWithReferenceTypes() =>
        Assert.IsGreaterThan("a", "b");

    public void IsGreaterThanShouldThrowWhenActualIsNotGreater()
    {
        // Act
        Action action = () => Assert.IsGreaterThan(10, 5);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsGreaterThanShouldThrowWhenBothAreEqual()
    {
        // Act
        Action action = () => Assert.IsGreaterThan(5, 5);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsGreaterThanShouldThrowWithMessage()
    {
        // Act
        Action action = () => Assert.IsGreaterThan(10, 5, "A Message");

        // Assert
        action.Should().Throw<AssertFailedException>()
            .WithMessage(
                """
                Assertion failed. Expected value to be greater than the lower bound.
                A Message

                lower bound: 10
                actual:      5

                Assert.IsGreaterThan(10, 5)
                """);
    }

    public void IsGreaterThanShouldWorkWithDoubles() =>
        Assert.IsGreaterThan(5.0, 5.5);

    public void IsGreaterThanShouldThrowWithDoubles()
    {
        // Act
        Action action = () => Assert.IsGreaterThan(5.5, 5.0);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    #endregion

    #region IsGreaterThanOrEqualTo tests

    public void IsGreaterThanOrEqualToShouldNotThrowWhenActualIsGreater() =>
        Assert.IsGreaterThanOrEqualTo(5, 10);

    public void IsGreaterThanOrEqualToShouldWorkWithReferenceTypes() =>
        Assert.IsGreaterThanOrEqualTo("a", "b");

    public void IsGreaterThanOrEqualToShouldNotThrowWhenBothAreEqual() =>
        Assert.IsGreaterThanOrEqualTo(5, 5);

    public void IsGreaterThanOrEqualToShouldThrowWhenActualIsLess()
    {
        // Act
        Action action = () => Assert.IsGreaterThanOrEqualTo(10, 5);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsGreaterThanOrEqualToShouldThrowWithMessage()
    {
        // Act
        Action action = () => Assert.IsGreaterThanOrEqualTo(10, 5, "A Message");

        // Assert
        action.Should().Throw<AssertFailedException>()
            .WithMessage(
                """
                Assertion failed. Expected value to be greater than or equal to the lower bound.
                A Message

                lower bound: 10
                actual:      5

                Assert.IsGreaterThanOrEqualTo(10, 5)
                """);
    }

    public void IsGreaterThanOrEqualToShouldWorkWithDoubles() =>
        Assert.IsGreaterThanOrEqualTo(5.0, 5.5);

    public void IsGreaterThanOrEqualToShouldWorkWithEqualDoubles() =>
        Assert.IsGreaterThanOrEqualTo(5.5, 5.5);

    #endregion

    #region IsLessThan tests

    public void IsLessThanShouldNotThrowWhenActualIsLess() =>
        Assert.IsLessThan(10, 5);

    public void IsLessThanShouldWorkWithReferenceTypes() =>
        Assert.IsLessThan("b", "a");

    public void IsLessThanShouldThrowWhenActualIsNotLess()
    {
        // Act
        Action action = () => Assert.IsLessThan(5, 10);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsLessThanShouldThrowWhenBothAreEqual()
    {
        // Act
        Action action = () => Assert.IsLessThan(5, 5);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsLessThanShouldThrowWithMessage()
    {
        // Act
        Action action = () => Assert.IsLessThan(5, 10, "A Message");

        // Assert
        action.Should().Throw<AssertFailedException>()
            .WithMessage(
                """
                Assertion failed. Expected value to be less than the upper bound.
                A Message

                upper bound: 5
                actual:      10

                Assert.IsLessThan(5, 10)
                """);
    }

    public void IsLessThanShouldWorkWithDoubles() =>
        Assert.IsLessThan(5.5, 5.0);

    public void IsLessThanShouldThrowWithDoubles()
    {
        // Act
        Action action = () => Assert.IsLessThan(5.0, 5.5);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    #endregion

    #region IsLessThanOrEqualTo tests

    public void IsLessThanOrEqualToShouldNotThrowWhenActualIsLess() =>
        Assert.IsLessThanOrEqualTo(10, 5);

    public void IsLessThanOrEqualToShouldWorkWithReferenceTypes() =>
        Assert.IsLessThanOrEqualTo("b", "a");

    public void IsLessThanOrEqualToShouldNotThrowWhenBothAreEqual() =>
        Assert.IsLessThanOrEqualTo(5, 5);

    public void IsLessThanOrEqualToShouldThrowWhenActualIsGreater()
    {
        // Act
        Action action = () => Assert.IsLessThanOrEqualTo(5, 10);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsLessThanOrEqualToShouldThrowWithMessage()
    {
        // Act
        Action action = () => Assert.IsLessThanOrEqualTo(5, 10, "A Message");

        // Assert
        action.Should().Throw<AssertFailedException>()
            .WithMessage(
                """
                Assertion failed. Expected value to be less than or equal to the upper bound.
                A Message

                upper bound: 5
                actual:      10

                Assert.IsLessThanOrEqualTo(5, 10)
                """);
    }

    public void IsLessThanOrEqualToShouldWorkWithDoubles() =>
        Assert.IsLessThanOrEqualTo(5.5, 5.0);

    public void IsLessThanOrEqualToShouldWorkWithEqualDoubles() =>
        Assert.IsLessThanOrEqualTo(5.5, 5.5);

    #endregion

    #region IsPositive tests

    public void IsPositiveShouldNotThrowForPositiveNumber() =>
        Assert.IsPositive(5);

    public void IsPositiveShouldThrowForZero()
    {
        // Act
        Action action = () => Assert.IsPositive(0);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsPositiveShouldThrowForNegativeNumber()
    {
        // Act
        Action action = () => Assert.IsPositive(-5);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsPositiveShouldThrowForNaN()
    {
        // Act
        Action action = () => Assert.IsPositive(float.NaN);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsPositiveShouldThrowForDoubleNaN()
    {
        // Act
        Action action = () => Assert.IsPositive(double.NaN);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsPositiveShouldThrowWithMessage()
    {
        // Act
        Action action = () => Assert.IsPositive(-5, "A Message");

        // Assert
        action.Should().Throw<AssertFailedException>()
            .WithMessage(
                """
                Assertion failed. Expected value to be positive.
                A Message

                expected: > 0
                actual:   -5

                Assert.IsPositive(-5)
                """);
    }

    public void IsPositiveShouldWorkWithDoubles() =>
        Assert.IsPositive(5.5);

    public void IsPositiveShouldThrowForZeroDouble()
    {
        // Act
        Action action = () => Assert.IsPositive(0.0);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    #endregion

    #region IsNegative tests

    public void IsNegativeShouldNotThrowForNegativeNumber() =>
        Assert.IsNegative(-5);

    public void IsNegativeShouldThrowForZero()
    {
        // Act
        Action action = () => Assert.IsNegative(0);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsNegativeShouldThrowForPositiveNumber()
    {
        // Act
        Action action = () => Assert.IsNegative(5);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsNegativeShouldThrowForNaN()
    {
        // Act
        Action action = () => Assert.IsNegative(float.NaN);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsNegativeShouldThrowForDoubleNaN()
    {
        // Act
        Action action = () => Assert.IsNegative(double.NaN);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    public void IsNegativeShouldThrowWithMessage()
    {
        // Act
        Action action = () => Assert.IsNegative(5, "A Message");

        // Assert
        action.Should().Throw<AssertFailedException>()
            .WithMessage(
                """
                Assertion failed. Expected value to be negative.
                A Message

                expected: < 0
                actual:   5

                Assert.IsNegative(5)
                """);
    }

    public void IsNegativeShouldWorkWithDoubles() =>
        Assert.IsNegative(-5.5);

    public void IsNegativeShouldThrowForZeroDouble()
    {
        // Act
        Action action = () => Assert.IsNegative(0.0);

        // Assert
        action.Should().Throw<AssertFailedException>();
    }

    #endregion

    public void ComparisonAssertions_ScopedFailureContinuesAndPreservesStructuredValues()
    {
        (Action Accepted, Action Rejected, string Expected, string Actual)[] cases =
        [
            (() => Assert.IsGreaterThan(5, 6), () => Assert.IsGreaterThan(5, 5), "5", "5"),
            (() => Assert.IsGreaterThanOrEqualTo(5, 5), () => Assert.IsGreaterThanOrEqualTo(5, 4), "5", "4"),
            (() => Assert.IsLessThan(5, 4), () => Assert.IsLessThan(5, 5), "5", "5"),
            (() => Assert.IsLessThanOrEqualTo(5, 5), () => Assert.IsLessThanOrEqualTo(5, 6), "5", "6"),
            (() => Assert.IsPositive(1), () => Assert.IsPositive(0), "> 0", "0"),
            (() => Assert.IsNegative(-1), () => Assert.IsNegative(0), "< 0", "0"),
            (() => Assert.IsPositive(1f), () => Assert.IsPositive(float.NaN), "> 0", "NaN"),
            (() => Assert.IsPositive(1d), () => Assert.IsPositive(double.NaN), "> 0", "NaN"),
            (() => Assert.IsNegative(-1f), () => Assert.IsNegative(float.NaN), "< 0", "NaN"),
            (() => Assert.IsNegative(-1d), () => Assert.IsNegative(double.NaN), "< 0", "NaN"),
        ];
        foreach ((Action accepted, Action rejected, string expected, string actual) in cases)
        {
            int continued = 0;
            accepted.Should().NotThrow();
            Action scoped = () =>
            {
                using (Assert.Scope())
                {
                    rejected();
                    continued++;
                }
            };

            AssertFailedException failure = scoped.Should().ThrowExactly<AssertFailedException>().Which;
            continued.Should().Be(1);
            failure.ExpectedText.Should().Be(expected);
            failure.ActualText.Should().Be(actual);
            failure.InnerException.Should().BeNull();
        }
    }

    public void ComparisonAssertions_WithMultilineExpressions_UseParameterPlaceholders()
    {
        Action greaterThan = () => Assert.IsGreaterThan(5, 1, string.Empty, "a\nb", "v");
        greaterThan.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected value to be greater than the lower bound.

            lower bound: 5
            actual:      1

            Assert.IsGreaterThan(<lowerBound>, v)
            """);

        Action greaterThanOrEqualTo = () => Assert.IsGreaterThanOrEqualTo(5, 1, string.Empty, "a\nb", "v");
        greaterThanOrEqualTo.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected value to be greater than or equal to the lower bound.

            lower bound: 5
            actual:      1

            Assert.IsGreaterThanOrEqualTo(<lowerBound>, v)
            """);

        Action lessThan = () => Assert.IsLessThan(1, 5, string.Empty, "a\nb", "v");
        lessThan.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected value to be less than the upper bound.

            upper bound: 1
            actual:      5

            Assert.IsLessThan(<upperBound>, v)
            """);

        Action lessThanOrEqualTo = () => Assert.IsLessThanOrEqualTo(1, 5, string.Empty, "a\nb", "v");
        lessThanOrEqualTo.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected value to be less than or equal to the upper bound.

            upper bound: 1
            actual:      5

            Assert.IsLessThanOrEqualTo(<upperBound>, v)
            """);

        Action multilineValue = () => Assert.IsLessThan(1, 5, string.Empty, "u", "a\nb");
        multilineValue.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected value to be less than the upper bound.

            upper bound: 1
            actual:      5

            Assert.IsLessThan(u, <value>)
            """);
    }
}
