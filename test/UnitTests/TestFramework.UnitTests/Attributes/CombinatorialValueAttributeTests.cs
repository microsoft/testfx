// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting.Combinatorial;
using Microsoft.VisualStudio.TestTools.UnitTesting.Resources;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests.Attributes;

public class CombinatorialValueAttributeTests : TestContainer
{
    public void ValuesAttributeTreatsNullParamsArrayAsOneNullValue()
        => new CombinatorialValuesAttribute(null).Values.Should().Equal([null]);

    public void SignedRangeSupportsCountsAndStepsInBothDirections()
    {
        new CombinatorialRangeAttribute(3, 3).GetValues(null!).Should().Equal([3, 4, 5]);
        new CombinatorialRangeAttribute(0, 7, 2).GetValues(null!).Should().Equal([0, 2, 4, 6]);
        new CombinatorialRangeAttribute(7, 0, -2).GetValues(null!).Should().Equal([7, 5, 3, 1]);
    }

    public void UnsignedRangeSupportsStepsInBothDirections()
    {
        new CombinatorialRangeAttribute(0u, 4u).GetValues(null!).Should().Equal([0u, 1u, 2u, 3u]);
        new CombinatorialRangeAttribute(0u, 7u, 2u).GetValues(null!).Should().Equal([0u, 2u, 4u, 6u]);
        new CombinatorialRangeAttribute(7u, 0u, 2u).GetValues(null!).Should().Equal([7u, 5u, 3u, 1u]);
    }

    public void UnsignedDescendingRangeStopsAtLowerBound()
        => new CombinatorialRangeAttribute(10u, 4u, 3u).GetValues(null!).Should().Equal([10u, 7u, 4u]);

    public void RangeRejectsInvalidCountsAndSteps()
    {
        Action signedCount = () => _ = new CombinatorialRangeAttribute(0, 0);
        Action signedOverflow = () => _ = new CombinatorialRangeAttribute(int.MaxValue, 2);
        Action signedStep = () => _ = new CombinatorialRangeAttribute(0, 1, 0);
        Action unsignedCount = () => _ = new CombinatorialRangeAttribute(0u, 0u);
        Action unsignedOverflow = () => _ = new CombinatorialRangeAttribute(uint.MaxValue, 2u);
        Action unsignedStep = () => _ = new CombinatorialRangeAttribute(0u, 1u, 0u);

        signedCount.Should().Throw<ArgumentOutOfRangeException>();
        signedOverflow.Should().Throw<ArgumentOutOfRangeException>();
        signedStep.Should().Throw<ArgumentOutOfRangeException>();
        unsignedCount.Should().Throw<ArgumentOutOfRangeException>();
        unsignedOverflow.Should().Throw<ArgumentOutOfRangeException>();
        unsignedStep.Should().Throw<ArgumentOutOfRangeException>();
    }

    public void SignedCountRangeIncludesSingleValueAndUpperBound()
    {
        new CombinatorialRangeAttribute(5, 1).GetValues(null!).Should().Equal([5]);
        new CombinatorialRangeAttribute(int.MaxValue, 1).GetValues(null!).Should().Equal([int.MaxValue]);
        new CombinatorialRangeAttribute(int.MaxValue - 1, 2).GetValues(null!).Should().Equal([int.MaxValue - 1, int.MaxValue]);
    }

    public void SignedStepRangeIncludesEqualBoundsInBothDirections()
    {
        new CombinatorialRangeAttribute(5, 5, 1).GetValues(null!).Should().Equal([5]);
        new CombinatorialRangeAttribute(5, 5, -1).GetValues(null!).Should().Equal([5]);
    }

    public void SignedStepRangeRejectsBoundsOppositeToStepDirection()
    {
        Action ascending = () => _ = new CombinatorialRangeAttribute(5, 4, 1);
        Action descending = () => _ = new CombinatorialRangeAttribute(4, 5, -1);

        ascending.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("to");
        descending.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("to");
    }

    public void SignedStepRangeRejectsZeroStepRegardlessOfBounds()
    {
        Action increasingBounds = () => _ = new CombinatorialRangeAttribute(0, 1, 0);
        Action equalBounds = () => _ = new CombinatorialRangeAttribute(0, 0, 0);

        increasingBounds.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("step");
        equalBounds.Should().Throw<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("step");
    }

    public void SignedStepRangeRejectsMoreValuesThanAnArrayCanHold()
    {
        Action fullRange = () => _ = new CombinatorialRangeAttribute(int.MinValue, int.MaxValue, 1);

        ArgumentOutOfRangeException exception = fullRange.Should().Throw<ArgumentOutOfRangeException>().Which;
        exception.ParamName.Should().Be("to");
        exception.Message.Should().StartWith(FrameworkMessages.CombinatorialRangeTooManyValues);
    }

    public void UnsignedCountRangeIncludesSingleValueAndUpperBound()
    {
        new CombinatorialRangeAttribute(0u, 1u).GetValues(null!).Should().Equal([0u]);
        new CombinatorialRangeAttribute(uint.MaxValue, 1u).GetValues(null!).Should().Equal([uint.MaxValue]);
        new CombinatorialRangeAttribute(uint.MaxValue - 1, 2u).GetValues(null!).Should().Equal([uint.MaxValue - 1, uint.MaxValue]);
    }

    public void UnsignedCountRangeRejectsZeroCountWithoutOverflowMessage()
    {
        Action zeroCount = () => _ = new CombinatorialRangeAttribute(0u, 0u);

        ArgumentOutOfRangeException exception = zeroCount.Should().Throw<ArgumentOutOfRangeException>().Which;
        exception.ParamName.Should().Be("count");
        exception.Message.Should().Be(new ArgumentOutOfRangeException("count").Message);
    }

    public void UnsignedCountRangeRejectsMoreValuesThanAnArrayCanHold()
    {
        Action tooMany = () => _ = new CombinatorialRangeAttribute(0u, (uint)int.MaxValue + 1);

        ArgumentOutOfRangeException exception = tooMany.Should().Throw<ArgumentOutOfRangeException>().Which;
        exception.ParamName.Should().Be("count");
        exception.Message.Should().StartWith(FrameworkMessages.CombinatorialRangeTooManyValues);
    }

    public void UnsignedStepRangeUsesDistanceBetweenBounds()
        => new CombinatorialRangeAttribute(2u, 6u, 2u).GetValues(null!).Should().Equal([2u, 4u, 6u]);

    public void UnsignedStepRangeRejectsMoreValuesThanAnArrayCanHold()
    {
        Action fullRange = () => _ = new CombinatorialRangeAttribute(0u, uint.MaxValue, 1u);

        ArgumentOutOfRangeException exception = fullRange.Should().Throw<ArgumentOutOfRangeException>().Which;
        exception.ParamName.Should().Be("to");
        exception.Message.Should().StartWith(FrameworkMessages.CombinatorialRangeTooManyValues);
    }

    public void RangeAllowsExactlyIntMaxValueValuesPastTheCountGuard()
    {
        // The count guard rejects only counts above int.MaxValue, so exactly int.MaxValue values reaches the array allocation,
        // which rejects it with OutOfMemoryException before allocating any memory.
        Action signedStep = () => _ = new CombinatorialRangeAttribute(0, int.MaxValue - 1, 1);
        Action unsignedCount = () => _ = new CombinatorialRangeAttribute(0u, int.MaxValue);
        Action unsignedStep = () => _ = new CombinatorialRangeAttribute(0u, (uint)int.MaxValue - 1, 1u);

        signedStep.Should().ThrowExactly<OutOfMemoryException>();
        unsignedCount.Should().ThrowExactly<OutOfMemoryException>();
        unsignedStep.Should().ThrowExactly<OutOfMemoryException>();
    }

    public void RangeHandlesBoundaryArithmeticWithoutWrapping()
    {
        new CombinatorialRangeAttribute(int.MinValue, int.MaxValue, int.MaxValue)
            .GetValues(null!).Should().Equal([int.MinValue, -1, int.MaxValue - 1]);
        new CombinatorialRangeAttribute(0u, uint.MaxValue, uint.MaxValue)
            .GetValues(null!).Should().Equal([0u, uint.MaxValue]);
        new CombinatorialRangeAttribute(uint.MaxValue - 1, uint.MaxValue, 2u)
            .GetValues(null!).Should().Equal([uint.MaxValue - 1]);
    }

    public void RandomDataIsUniqueBoundedSeededAndCached()
    {
        var attribute = new CombinatorialRandomDataAttribute
        {
            Count = 5,
            Minimum = 10,
            Maximum = 20,
            Seed = 42,
        };

        object[] values = attribute.GetValues(null!);

        values.Should().HaveCount(5).And.OnlyHaveUniqueItems();
        values.Cast<int>().Should().OnlyContain(value => value >= 10 && value <= 20);
        attribute.GetValues(null!).Should().BeSameAs(values);
        new CombinatorialRandomDataAttribute
        {
            Count = 5,
            Minimum = 10,
            Maximum = 20,
            Seed = 42,
        }.GetValues(null!).Should().Equal(values);
        new CombinatorialRandomDataAttribute
        {
            Count = 5,
            Minimum = 10,
            Maximum = 20,
            Seed = 43,
        }.GetValues(null!).Should().NotEqual(values);
    }

    public void RandomDataRejectsInvalidConfiguration()
    {
        Action nonPositiveCount = () => _ = new CombinatorialRandomDataAttribute { Count = 0 }.GetValues(null!);
        Action reversedRange = () => _ = new CombinatorialRandomDataAttribute { Minimum = 2, Maximum = 1 }.GetValues(null!);
        Action excessiveCount = () => _ = new CombinatorialRandomDataAttribute { Count = 3, Minimum = 1, Maximum = 2 }.GetValues(null!);

        nonPositiveCount.Should().Throw<InvalidOperationException>();
        reversedRange.Should().Throw<InvalidOperationException>()
            .WithMessage(string.Format(CultureInfo.CurrentCulture, FrameworkMessages.CombinatorialRandomMinimumExceedsMaximum, "Minimum", "Maximum"));
        excessiveCount.Should().Throw<InvalidOperationException>();
    }

    // Golden values pin the sampling algorithm: byte assembly, rejection sampling (the range holds 0xC0000000 values, so
    // seed 7 rejects three samples), and offsetting from the minimum.
    public void RandomDataWithSeedProducesStableValues()
        => new CombinatorialRandomDataAttribute
        {
            Count = 8,
            Minimum = int.MinValue,
            Maximum = 1073741823,
            Seed = 7,
        }.GetValues(null!).Should().Equal([-387882347, 805417503, -1925664415, -134240196, -2077596030, -1808602839, -1319402977, -446718872]);

#if NETCOREAPP
    // .NET Framework seeds new Random() from Environment.TickCount, so two back-to-back unseeded instances can match.
    public void RandomDataWithoutSeedIsNotRepeatable()
    {
        static object[] Generate() => new CombinatorialRandomDataAttribute { Count = 5, Minimum = int.MinValue, Maximum = int.MaxValue }.GetValues(null!);

        Generate().Should().NotEqual(Generate());
    }
#endif

    public void RandomDataSupportsDenseAndFullIntegerRanges()
    {
        object[] denseValues = new CombinatorialRandomDataAttribute
        {
            Count = 1001,
            Minimum = 0,
            Maximum = 1000,
            Seed = 42,
        }.GetValues(null!);
        object[] fullRangeValues = new CombinatorialRandomDataAttribute
        {
            Count = 10,
            Minimum = int.MinValue,
            Maximum = int.MaxValue,
            Seed = 42,
        }.GetValues(null!);
        object[] maximumValue = new CombinatorialRandomDataAttribute
        {
            Count = 1,
            Minimum = int.MaxValue,
            Maximum = int.MaxValue,
            Seed = 42,
        }.GetValues(null!);

        denseValues.Should().HaveCount(1001).And.OnlyHaveUniqueItems();
        fullRangeValues.Should().HaveCount(10).And.OnlyHaveUniqueItems();
        maximumValue.Should().Equal([int.MaxValue]);
    }
}
