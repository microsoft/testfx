// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;

using AwesomeAssertions;

using Moq;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public partial class AssertTests
{
    public void Count_WhenCountIsSame_ShouldPass()
    {
        var collection = new List<int> { 1, 2, 3 };
        Assert.HasCount(3, collection);
    }

    public void Count_GenericICollection_ShouldUseCountWithoutEnumerating()
    {
        CountTrackingGenericCollection collection = new(3);

        Assert.HasCount(3, collection);

        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
    }

    public void Count_GenericICollection_InterpolatedString_ShouldUseCountWithoutEnumerating()
    {
        CountTrackingGenericCollection collection = new(3);
        DummyClassTrackingToStringCalls o = new();

        Assert.HasCount(3, collection, $"User-provided message: {o}");

        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
        o.WasToStringCalled.Should().BeFalse();
    }

    public void Count_NonGenericICollection_ShouldUseCountWithoutEnumerating()
    {
        CountTrackingCollection collection = new(3);

        Assert.HasCount(3, collection);

        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
    }

    public void Count_NonGenericIEnumerable_ShouldEnumerate()
    {
        CountTrackingEnumerable collection = new(3);

        Assert.HasCount(3, collection);

        collection.EnumerationCount.Should().Be(1);
    }

    public void Count_NonGenericICollection_WhenCountDiffers_ShouldPreserveFailureMessage()
    {
        CountTrackingCollection collection = new(1);

        Action action = () => Assert.HasCount(3, collection, "custom message", "collection");

        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to contain a specific number of elements.
                custom message

                expected count: 3
                actual count:   1

                Assert.HasCount(3, collection)
                """);
        collection.CountAccessCount.Should().Be(1);

        // The failure attempts one preview enumeration; its exception must not replace the count failure.
        collection.EnumerationCount.Should().Be(1);
    }

    public void Count_NonGenericICollection_WhenCountThrows_ShouldPropagateWithoutEnumerating()
    {
        ThrowingCountCollection collection = new();

        Action action = () => Assert.HasCount(0, collection);

        action.Should().Throw<InvalidOperationException>().WithMessage("count boom");
        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
    }

    public void Count_NonGenericNullCollection_ShouldPreserveException()
    {
        IEnumerable collection = null!;

        Action hasCountAction = () => Assert.HasCount(0, collection);
        Action isEmptyAction = () => Assert.IsEmpty(collection);
        hasCountAction.Should().Throw<ArgumentNullException>().Which.ParamName.Should().Be("source");
        isEmptyAction.Should().Throw<ArgumentNullException>().Which.ParamName.Should().Be("source");
    }

    public void Count_InterpolatedString_WhenCountIsSame_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.HasCount(0, Array.Empty<string>(), $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public void Count_WhenCountIsNotSame_ShouldFail()
    {
        var collection = new List<int> { 1 };
        Action action = () => Assert.HasCount(3, collection);
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to contain a specific number of elements.

                expected count: 3
                actual count:   1
                collection:     [1]

                Assert.HasCount(3, collection)
                """);
    }

    public void Count_WhenCountDiffers_ShowsCollectionElements()
    {
        var minimalSubcommands = new List<string> { "build", "test", "pack", "run", "restore", "clean", "publish" };

        Action action = () => Assert.HasCount(8, minimalSubcommands, "new");

        action.Should().Throw<AssertFailedException>().Which.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain a specific number of elements.
            new

            expected count: 8
            actual count:   7
            collection:     ["build", "test", "pack", "run", "restore", "clean", "publish"]

            Assert.HasCount(8, minimalSubcommands)
            """);
    }

    public void Count_LazySequence_WhenCountDiffers_ShowsCountWithoutReenumerating()
    {
        int enumerationCount = 0;
        IEnumerable<int> Sequence()
        {
            enumerationCount++;
            yield return 4;
            yield return 5;
        }

        IEnumerable<int> sequence = Sequence();
        Action action = () => Assert.HasCount(3, sequence);

        action.Should().Throw<AssertFailedException>().Which.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain a specific number of elements.

            expected count: 3
            actual count:   2

            Assert.HasCount(3, sequence)
            """);
        enumerationCount.Should().Be(1);
    }

    public void Count_WhenCollectionExceedsPreviewLimit_TruncatesElements()
    {
        var materialized = Enumerable.Range(1, 40).ToList();
        string preview = $"[{string.Join(", ", Enumerable.Range(1, 32))}, ... (+8)]";

        Action materializedAction = () => Assert.HasCount(1, materialized);

        materializedAction.Should().Throw<AssertFailedException>().Which.Message.Should().Be(
            $"""
            Assertion failed. Expected collection to contain a specific number of elements.

            expected count: 1
            actual count:   40
            collection:     {preview}

            Assert.HasCount(1, materialized)
            """);
    }

    public void Count_WhenPreviewIsFull_DoesNotRequestNextElement()
    {
        PreviewLimitCollection collection = new();

        Action action = () => Assert.HasCount(1, collection);

        string preview = $"[{string.Join(", ", Enumerable.Range(1, 32))}, ... (+8)]";
        action.Should().Throw<AssertFailedException>().Which.Message.Should().Be(
            $"""
            Assertion failed. Expected collection to contain a specific number of elements.

            expected count: 1
            actual count:   40
            collection:     {preview}

            Assert.HasCount(1, collection)
            """);
        collection.RequestedItemBeyondPreview.Should().BeFalse();
    }

    public void CollectionEvidence_LazySequences_AreShownWithoutReenumerating()
    {
        int enumerationCount = 0;
        IEnumerable<int> Sequence()
        {
            enumerationCount++;
            yield return 4;
            yield return 5;
        }

        Func<int, bool> predicate = value => value > 9;
        IEnumerable<int> sequence = Sequence();
        (Action Assertion, string Expected)[] cases =
        [
            (() => Assert.ContainsSingle(sequence), """
                Assertion failed. Expected collection to contain exactly one element.

                expected count: 1
                actual count:   2
                collection:     [4, 5]

                Assert.ContainsSingle(sequence)
                """),
            (() => Assert.ContainsSingle(predicate, sequence), """
                Assertion failed. Expected collection to contain exactly one element matching the predicate.

                expected matches: 1
                actual matches:   0
                collection:       [4, 5]

                Assert.ContainsSingle(predicate, sequence)
                """),
            (() => Assert.Contains(9, sequence), """
                Assertion failed. Expected collection to contain the specified element.

                expected: 9

                Assert.Contains(9, sequence)
                """),
            (() => Assert.Contains(9, sequence, (IEqualityComparer<int>)null!), """
                Assertion failed. Expected collection to contain the specified element.

                expected:   9
                collection: [4, 5]

                Assert.Contains(9, sequence)
                """),
            (() => Assert.Contains(predicate, sequence), """
                Assertion failed. Expected collection to contain an element matching the predicate.

                collection: [4, 5]

                Assert.Contains(predicate, sequence)
                """),
        ];

        foreach ((Action assertion, string expected) in cases)
        {
            enumerationCount = 0;
            assertion.Should().Throw<AssertFailedException>().Which.Message.Should().Be(expected);
            enumerationCount.Should().Be(1);
        }
    }

    public void DoesNotContain_ShowsCollectionOnlyWhenItCanBeReadAgain()
    {
        int producedCount = 0;
        IEnumerable<int> Sequence()
        {
            foreach (int item in new[] { 1, 2, 3 })
            {
                producedCount++;
                yield return item;
            }
        }

        IEnumerable<int> sequence = Sequence();
        int[] materialized = [1, 2, 3];
        Action lazyAction = () => Assert.DoesNotContain(2, sequence);
        Action materializedAction = () => Assert.DoesNotContain(2, materialized);

        // The lazy sequence stopped at the match; showing it would require enumerating it again.
        lazyAction.Should().Throw<AssertFailedException>().Which.Message.Should().Be(
            """
            Assertion failed. Expected collection to not contain the specified element.

            unexpected: 2

            Assert.DoesNotContain(2, sequence)
            """);
        producedCount.Should().Be(2);
        materializedAction.Should().Throw<AssertFailedException>().Which.Message.Should().Be(
            """
            Assertion failed. Expected collection to not contain the specified element.

            unexpected: 2
            collection: [1, 2, 3]

            Assert.DoesNotContain(2, materialized)
            """);
    }

    public void CollectionEvidence_UsesFormatterRegisteredForCollectionType()
    {
        var items = new List<int> { 1, 2, 3 };
        using IDisposable registration = Assert.AddValueFormatter<List<int>>(list => $"<{list.Count} ints>");

        Action action = () => Assert.ContainsSingle(items);

        action.Should().Throw<AssertFailedException>().Which.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain exactly one element.

            expected count: 1
            actual count:   3
            collection:     <3 ints>

            Assert.ContainsSingle(items)
            """);
    }

    public void CollectionEvidence_BulkAssertions_UseTheSameBoundedPreview()
    {
        var collection = Enumerable.Range(1, 40).Select(value => (object)value).ToList();
        collection[37] = "not an int";
        collection[38] = null!;
        collection[39] = 1;
        Action[] assertions =
        [
            () => Assert.ContainsAll(new object[] { 99 }, collection),
            () => Assert.DoesNotContainAll(new object[] { 1 }, collection),
            () => Assert.AreAllDistinct(collection),
            () => Assert.AreAllNotNull(collection),
            () => Assert.AreAllOfType<int>(collection),
        ];
        string expected = $"[{string.Join(", ", Enumerable.Range(1, 32))}, ... (+8)]";

        foreach (Action assertion in assertions)
        {
            string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
            string line = message.Split('\n').Single(line => line.StartsWith("collection:", StringComparison.Ordinal));
            line.Substring("collection:".Length).Trim().Should().Be(expected);
        }
    }

    public void Contains_OrderedSet_UsesRuntimeLookup()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "present" };
        IEnumerable<string> collection = set.OrderBy(static value => value);
        Action assertion = () => Assert.Contains("PRESENT", collection);

        // The LINQ optimization that forwards lookup to the set is runtime-dependent.
        if (Enumerable.Contains(collection, "PRESENT"))
        {
            assertion.Should().NotThrow();
        }
        else
        {
            assertion.Should().ThrowExactly<AssertFailedException>();
        }
    }

    public void Contains_ExplicitNullComparer_DoesNotUseTheCollectionsComparer()
    {
        IEnumerable<string> collection = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "present" };
        Assert.Contains("PRESENT", collection);

        Action assertion = () => Assert.Contains("PRESENT", collection, (IEqualityComparer<string>)null!);

        assertion.Should().ThrowExactly<AssertFailedException>().Which.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain the specified element.

            expected:   "PRESENT"
            collection: ["present"]

            Assert.Contains("PRESENT", collection)
            """);
    }

    public void Contains_WhenPreviewCountThrows_StillReportsTheAssertion()
    {
        IEnumerable<int> collection = new PreviewLimitCollection(throwOnCount: true);
        Action assertion = () => Assert.Contains(99, collection);

        assertion.Should().ThrowExactly<AssertFailedException>().Which.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain the specified element.

            expected: 99

            Assert.Contains(99, collection)
            """);
    }

    public void Count_CollectionFormatterCanRenderWithoutReadingItems()
    {
        PreviewLimitCollection collection = new();
        using IDisposable registration = Assert.AddValueFormatter<PreviewLimitCollection>(_ => "<formatted>");
        Action assertion = () => Assert.HasCount(1, collection);

        assertion.Should().ThrowExactly<AssertFailedException>().Which.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain a specific number of elements.

            expected count: 1
            actual count:   40
            collection:     <formatted>

            Assert.HasCount(1, collection)
            """);
        collection.EnumerationCount.Should().Be(0);
    }

    public async Task Count_InterpolatedString_WhenCountIsNotSame_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        // Use a List<int> (not an array) so this exercises the IEnumerable<T> overload: arrays now
        // bind to the ReadOnlySpan<T> overload, and a span cannot be preserved across an await.
        var collection = new List<int>();
        Func<Task> action = async () => Assert.HasCount(1, collection, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .WithMessage(
                $$"""
                Assertion failed. Expected collection to contain a specific number of elements.
                User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {{string.Format(null, "{0:tt}", dateTime)}}, {{string.Format(null, "{0,5:tt}", dateTime)}}

                expected count: 1
                actual count:   0

                Assert.HasCount(1, collection)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void Count_WhenCurrentCultureUsesCustomNegativeSign_ShouldUseInvariantCallSiteValue()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        var customCulture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        customCulture.NumberFormat.NegativeSign = "−";

        try
        {
            CultureInfo.CurrentCulture = customCulture;
            var collection = new List<int>();

            Action action = () => Assert.HasCount(-1, collection);
            action.Should().Throw<Exception>()
                .WithMessage(
                    """
                    Assertion failed. Expected collection to contain a specific number of elements.

                    expected count: −1
                    actual count:   0

                    Assert.HasCount(-1, collection)
                    """);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

#if NETCOREAPP3_1_OR_GREATER
    public void Count_ReadOnlySpan_WhenCountIsSame_ShouldPass()
    {
        int[] array = [1, 2, 3];
        ReadOnlySpan<int> span = array;
        Assert.HasCount(3, span);
    }

    public void Count_Span_WhenCountIsSame_ShouldPass()
    {
        int[] array = [1, 2, 3];
        Span<int> span = array;
        Assert.HasCount(3, span);
    }

    public void Count_Memory_WhenCountIsSame_ShouldPass()
    {
        int[] array = [1, 2, 3];
        Memory<int> memory = array;
        Assert.HasCount(3, memory);
    }

    public void Count_ReadOnlyMemory_WhenCountIsSame_ShouldPass()
    {
        int[] array = [1, 2, 3];
        ReadOnlyMemory<int> memory = array;
        Assert.HasCount(3, memory);
    }

    public void Count_ReadOnlySpan_WhenCountIsNotSame_ShouldFail()
    {
        int[] array = [1];
        ReadOnlySpan<int> span = array;
        // ReadOnlySpan cannot be captured by a lambda, so call directly inside a try/catch.
        Exception? exception = null;
        try
        {
            Assert.HasCount(3, span);
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        exception.Should().NotBeNull();
        exception!.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain a specific number of elements.

            expected count: 3
            actual count:   1
            collection:     [1]

            Assert.HasCount(3, span)
            """);
    }

    public void Count_Memory_WhenCountIsNotSame_ShouldFail()
    {
        int[] array = [1];
        Memory<int> memory = array;
        Action action = () => Assert.HasCount(3, memory);
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to contain a specific number of elements.

                expected count: 3
                actual count:   1
                collection:     [1]

                Assert.HasCount(3, memory)
                """);
    }

    public void Count_ReadOnlySpan_InterpolatedString_WhenCountIsSame_ShouldNotEvaluateMessage()
    {
        DummyClassTrackingToStringCalls o = new();
        int[] array = [1, 2, 3];
        ReadOnlySpan<int> span = array;
        Assert.HasCount(3, span, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public void Count_Memory_InterpolatedString_WhenCountIsNotSame_ShouldEvaluateMessageAndFail()
    {
        DummyClassTrackingToStringCalls o = new();
        int[] array = [1];
        Memory<int> memory = array;
        Action action = () => Assert.HasCount(3, memory, $"User-provided message: {o}");
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to contain a specific number of elements.
                User-provided message: DummyClassTrackingToStringCalls

                expected count: 3
                actual count:   1
                collection:     [1]

                Assert.HasCount(3, memory)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void Count_Span_WhenCountIsNotSame_ShouldFail()
    {
        int[] array = [1];
        Span<int> span = array;
        // Span cannot be captured by a lambda, so call directly inside a try/catch.
        Exception? exception = null;
        try
        {
            Assert.HasCount(3, span);
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        exception.Should().NotBeNull();
        exception!.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain a specific number of elements.

            expected count: 3
            actual count:   1
            collection:     [1]

            Assert.HasCount(3, span)
            """);
    }

    public void Count_ReadOnlyMemory_WhenCountIsNotSame_ShouldFail()
    {
        int[] array = [1];
        ReadOnlyMemory<int> memory = array;
        Action action = () => Assert.HasCount(3, memory);
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to contain a specific number of elements.

                expected count: 3
                actual count:   1
                collection:     [1]

                Assert.HasCount(3, memory)
                """);
    }

    public void Count_Span_InterpolatedString_WhenCountIsNotSame_ShouldEvaluateMessageAndFail()
    {
        DummyClassTrackingToStringCalls o = new();
        int[] array = [1];
        Span<int> span = array;
        // Span cannot be captured by a lambda, so call directly inside a try/catch.
        Exception? exception = null;
        try
        {
            Assert.HasCount(3, span, $"User-provided message: {o}");
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        exception.Should().NotBeNull();
        exception!.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain a specific number of elements.
            User-provided message: DummyClassTrackingToStringCalls

            expected count: 3
            actual count:   1
            collection:     [1]

            Assert.HasCount(3, span)
            """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void Count_ReadOnlyMemory_InterpolatedString_WhenCountIsNotSame_ShouldEvaluateMessageAndFail()
    {
        DummyClassTrackingToStringCalls o = new();
        int[] array = [1];
        ReadOnlyMemory<int> memory = array;
        Action action = () => Assert.HasCount(3, memory, $"User-provided message: {o}");
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to contain a specific number of elements.
                User-provided message: DummyClassTrackingToStringCalls

                expected count: 3
                actual count:   1
                collection:     [1]

                Assert.HasCount(3, memory)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void Count_Array_InterpolatedString_WhenCountIsSame_ShouldNotEvaluateMessage()
    {
        // Arrays bind to the ReadOnlySpan<T> overload now that it exists; the interpolated
        // message must still be evaluated lazily (i.e. only when the assertion fails).
        DummyClassTrackingToStringCalls o = new();
        Assert.HasCount(0, Array.Empty<string>(), $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public void IsEmpty_ReadOnlySpan_WhenEmpty_ShouldPass()
    {
        ReadOnlySpan<int> span = [];
        Assert.IsEmpty(span);
    }

    public void IsEmpty_Span_WhenEmpty_ShouldPass()
    {
        Span<int> span = [];
        Assert.IsEmpty(span);
    }

    public void IsEmpty_Memory_WhenEmpty_ShouldPass()
    {
        Memory<int> memory = Array.Empty<int>();
        Assert.IsEmpty(memory);
    }

    public void IsEmpty_ReadOnlyMemory_WhenEmpty_ShouldPass()
    {
        ReadOnlyMemory<int> memory = Array.Empty<int>();
        Assert.IsEmpty(memory);
    }

    public void IsEmpty_ReadOnlySpan_InterpolatedString_WhenEmpty_ShouldNotEvaluateMessage()
    {
        DummyClassTrackingToStringCalls o = new();
        ReadOnlySpan<int> span = [];
        Assert.IsEmpty(span, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public void IsEmpty_ReadOnlySpan_WhenNotEmpty_ShouldFail()
    {
        int[] array = [1];
        ReadOnlySpan<int> span = array;
        // ReadOnlySpan cannot be captured by a lambda, so call directly inside a try/catch.
        Exception? exception = null;
        try
        {
            Assert.IsEmpty(span);
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        exception.Should().NotBeNull();
        exception!.Message.Should().Be(
            """
            Assertion failed. Expected collection to be empty.

            expected count: 0
            actual count:   1
            collection:     [1]

            Assert.IsEmpty(span)
            """);
    }

    public void IsEmpty_Memory_WhenNotEmpty_ShouldFail()
    {
        int[] array = [1];
        Memory<int> memory = array;
        Action action = () => Assert.IsEmpty(memory);
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to be empty.

                expected count: 0
                actual count:   1
                collection:     [1]

                Assert.IsEmpty(memory)
                """);
    }

    public void IsEmpty_Memory_InterpolatedString_WhenNotEmpty_ShouldEvaluateMessageAndFail()
    {
        int[] array = [1];
        Memory<int> memory = array;
        DummyClassTrackingToStringCalls o = new();
        Action action = () => Assert.IsEmpty(memory, $"User-provided message: {o}");
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to be empty.
                User-provided message: DummyClassTrackingToStringCalls

                expected count: 0
                actual count:   1
                collection:     [1]

                Assert.IsEmpty(memory)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void IsNotEmpty_ReadOnlySpan_WhenNotEmpty_ShouldPass()
    {
        int[] array = [1];
        ReadOnlySpan<int> span = array;
        Assert.IsNotEmpty(span);
    }

    public void IsNotEmpty_Span_WhenNotEmpty_ShouldPass()
    {
        int[] array = [1];
        Span<int> span = array;
        Assert.IsNotEmpty(span);
    }

    public void IsNotEmpty_Memory_WhenNotEmpty_ShouldPass()
    {
        int[] array = [1];
        Memory<int> memory = array;
        Assert.IsNotEmpty(memory);
    }

    public void IsNotEmpty_ReadOnlyMemory_WhenNotEmpty_ShouldPass()
    {
        int[] array = [1];
        ReadOnlyMemory<int> memory = array;
        Assert.IsNotEmpty(memory);
    }

    public void IsNotEmpty_ReadOnlySpan_InterpolatedString_WhenNotEmpty_ShouldNotEvaluateMessage()
    {
        DummyClassTrackingToStringCalls o = new();
        int[] array = [1];
        ReadOnlySpan<int> span = array;
        Assert.IsNotEmpty(span, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public void IsNotEmpty_ReadOnlySpan_WhenEmpty_ShouldFail()
    {
        ReadOnlySpan<int> span = [];
        // ReadOnlySpan cannot be captured by a lambda, so call directly inside a try/catch.
        Exception? exception = null;
        try
        {
            Assert.IsNotEmpty(span);
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        exception.Should().NotBeNull();
        exception!.Message.Should().Be(
            """
            Assertion failed. Expected collection to not be empty.

            actual count: 0

            Assert.IsNotEmpty(span)
            """);
    }

    public void IsNotEmpty_Array_InterpolatedString_WhenEmpty_ShouldEvaluateMessageAndFail()
    {
        int[] array = [];
        DummyClassTrackingToStringCalls o = new();
        Action action = () => Assert.IsNotEmpty(array, $"User-provided message: {o}");
        action.Should().ThrowExactly<AssertFailedException>()
            .WithMessage(
                """
                Assertion failed. Expected collection to not be empty.
                User-provided message: DummyClassTrackingToStringCalls

                actual count: 0

                Assert.IsNotEmpty(array)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void IsNotEmpty_ReadOnlySpan_InterpolatedString_WhenEmpty_ShouldEvaluateMessageAndFail()
    {
        ReadOnlySpan<int> span = [];
        DummyClassTrackingToStringCalls o = new();
        Exception? exception = null;
        try
        {
            Assert.IsNotEmpty(span, $"User-provided message: {o}");
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        exception.Should().BeOfType<AssertFailedException>();
        exception!.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected collection to not be empty.
            User-provided message: DummyClassTrackingToStringCalls

            actual count: 0

            Assert.IsNotEmpty(span)
            """.Replace("\r\n", "\n"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void IsNotEmpty_Span_InterpolatedString_WhenEmpty_ShouldEvaluateMessageAndFail()
    {
        Span<int> span = [];
        DummyClassTrackingToStringCalls o = new();
        Exception? exception = null;
        try
        {
            Assert.IsNotEmpty(span, $"User-provided message: {o}");
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        exception.Should().BeOfType<AssertFailedException>();
        exception!.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected collection to not be empty.
            User-provided message: DummyClassTrackingToStringCalls

            actual count: 0

            Assert.IsNotEmpty(span)
            """.Replace("\r\n", "\n"));
        o.WasToStringCalled.Should().BeTrue();
    }

    public void IsNotEmpty_ReadOnlyMemory_InterpolatedString_WhenEmpty_ShouldEvaluateMessageAndFail()
    {
        ReadOnlyMemory<int> memory = Array.Empty<int>();
        DummyClassTrackingToStringCalls o = new();
        Action action = () => Assert.IsNotEmpty(memory, $"User-provided message: {o}");
        action.Should().ThrowExactly<AssertFailedException>()
            .WithMessage(
                """
                Assertion failed. Expected collection to not be empty.
                User-provided message: DummyClassTrackingToStringCalls

                actual count: 0

                Assert.IsNotEmpty(memory)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void IsEmpty_ReadOnlyMemory_InterpolatedString_WhenNotEmpty_ShouldEvaluateMessageAndFail()
    {
        int[] array = [1];
        ReadOnlyMemory<int> memory = array;
        DummyClassTrackingToStringCalls o = new();
        Action action = () => Assert.IsEmpty(memory, $"User-provided message: {o}");
        action.Should().ThrowExactly<AssertFailedException>()
            .WithMessage(
                """
                Assertion failed. Expected collection to be empty.
                User-provided message: DummyClassTrackingToStringCalls

                expected count: 0
                actual count:   1
                collection:     [1]

                Assert.IsEmpty(memory)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void IsNotEmpty_Memory_WhenEmpty_ShouldFail()
    {
        Memory<int> memory = Array.Empty<int>();
        Action action = () => Assert.IsNotEmpty(memory);
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to not be empty.

                actual count: 0

                Assert.IsNotEmpty(memory)
                """);
    }

    public void IsNotEmpty_Memory_InterpolatedString_WhenEmpty_ShouldEvaluateMessageAndFail()
    {
        Memory<int> memory = Array.Empty<int>();
        DummyClassTrackingToStringCalls o = new();
        Action action = () => Assert.IsNotEmpty(memory, $"User-provided message: {o}");
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to not be empty.
                User-provided message: DummyClassTrackingToStringCalls

                actual count: 0

                Assert.IsNotEmpty(memory)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }
#endif

    public void NotAny_WhenEmpty_ShouldPass()
        => Assert.IsEmpty(Array.Empty<int>());

    public void IsEmpty_GenericICollection_ShouldUseCountWithoutEnumerating()
    {
        CountTrackingGenericCollection collection = new(0);

        Assert.IsEmpty(collection);

        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
    }

    public void IsEmpty_GenericICollection_InterpolatedString_ShouldUseCountWithoutEnumerating()
    {
        CountTrackingGenericCollection collection = new(0);
        DummyClassTrackingToStringCalls o = new();

        Assert.IsEmpty(collection, $"User-provided message: {o}");

        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
        o.WasToStringCalled.Should().BeFalse();
    }

    public void IsEmpty_NonGenericICollection_ShouldUseCountWithoutEnumerating()
    {
        CountTrackingCollection collection = new(0);

        Assert.IsEmpty(collection);

        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
    }

    public void IsEmpty_NonGenericIEnumerable_ShouldEnumerate()
    {
        CountTrackingEnumerable collection = new(0);

        Assert.IsEmpty(collection);

        collection.EnumerationCount.Should().Be(1);
    }

    public void NotAny_InterpolatedString_WhenEmpty_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.IsEmpty(Array.Empty<string>(), $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public void NotAny_WhenNotEmpty_ShouldFail()
    {
        var collection = new List<int> { 1 };
        Action action = () => Assert.IsEmpty(collection);
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to be empty.

                expected count: 0
                actual count:   1
                collection:     [1]

                Assert.IsEmpty(collection)
                """);
    }

    public async Task NotAny_InterpolatedString_WhenNotEmpty_ShouldFail()
    {
        var collection = new List<int> { 1 };
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.IsEmpty(collection, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .WithMessage(
                $$"""
                Assertion failed. Expected collection to be empty.
                User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {{string.Format(null, "{0:tt}", dateTime)}}, {{string.Format(null, "{0,5:tt}", dateTime)}}

                expected count: 0
                actual count:   1
                collection:     [1]

                Assert.IsEmpty(collection)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void Single_WhenOneItem_ShouldPass()
    {
        var collection = new List<int> { 1 };
        int first = Assert.ContainsSingle(collection);
        (first == 1).Should().BeTrue();
    }

    public void Single_InterpolatedString_WhenOneItem_ShouldPass()
    {
        var collection = new List<int> { 1 };
        DummyClassTrackingToStringCalls o = new();
        Assert.ContainsSingle(collection, $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public void Single_InterpolatedString_GenericIList_ShouldUseCountAndIndexerWithoutEnumerating()
    {
        Mock<IList<int>> collection = new(MockBehavior.Strict);
        collection.SetupGet(static list => list.Count).Returns(1);
        collection.SetupGet(static list => list[0]).Returns(42);
        DummyClassTrackingToStringCalls o = new();

        int item = Assert.ContainsSingle(collection.Object, $"User-provided message: {o}");

        item.Should().Be(42);
        collection.VerifyGet(static list => list.Count, Times.Once);
        collection.VerifyGet(static list => list[0], Times.Once);
        collection.VerifyNoOtherCalls();
        o.WasToStringCalled.Should().BeFalse();
    }

    public void Single_InterpolatedString_EnumerableWithoutIndexer_ReturnsItemWithoutFormatting()
    {
        static IEnumerable<int> EnumerateOne()
        {
            yield return 37;
        }

        DummyClassTrackingToStringCalls formatter = new();

        int item = Assert.ContainsSingle(EnumerateOne(), $"User-provided message: {formatter}");

        item.Should().Be(37);
        formatter.WasToStringCalled.Should().BeFalse();
    }

    public void Single_WhenNoItems_ShouldFail()
    {
        Action action = () => Assert.ContainsSingle(Array.Empty<int>());
        action.Should().Throw<Exception>()
            .WithMessage("*Expected collection to contain exactly one element.*expected count:*1*actual count:*0*Assert.ContainsSingle(Array.Empty<int>())*");
    }

    public void Single_WhenMultipleItems_ShouldFail()
    {
        Action action = () => Assert.ContainsSingle([1, 2, 3]);
        action.Should().Throw<Exception>()
            .WithMessage("*Expected collection to contain exactly one element.*expected count:*1*actual count:*3*Assert.ContainsSingle([1, 2, 3])*");
    }

    public async Task Single_InterpolatedString_WhenNoItem_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.ContainsSingle(new List<int>(), $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .WithMessage($"*Expected collection to contain exactly one element.*User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}*expected count:*1*actual count:*0*Assert.ContainsSingle(new List<int>())*");
        o.WasToStringCalled.Should().BeTrue();
    }

    public async Task Single_InterpolatedString_WhenMultipleItems_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.ContainsSingle(new List<int> { 1, 2, 3 }, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .WithMessage($"*Expected collection to contain exactly one element.*User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}*expected count:*1*actual count:*3*Assert.ContainsSingle(new List<int>*");
        o.WasToStringCalled.Should().BeTrue();
    }

    public void SinglePredicate_WhenOneItemMatches_ShouldPass()
    {
        var collection = new List<int> { 1, 3, 5 };
        int result = Assert.ContainsSingle(x => x == 3, collection);
        result.Should().Be(3);
    }

    public void SinglePredicate_WithMessage_WhenOneItemMatches_ShouldPass()
    {
        var collection = new List<string> { "apple", "banana", "cherry" };
#pragma warning disable CA1865 // Use char overload - not netfx
        string result = Assert.ContainsSingle(x => x.StartsWith("b", StringComparison.Ordinal), collection, "Expected one item starting with 'b'");
#pragma warning restore CA1865
        result.Should().Be("banana");
    }

    public void SinglePredicate_WhenNoItemMatches_ShouldFail()
    {
        var collection = new List<int> { 1, 3, 5 };
        Action action = () => Assert.ContainsSingle(x => x % 2 == 0, collection);
        action.Should().Throw<Exception>()
            .WithMessage("*Expected collection to contain exactly one element matching the predicate.*expected matches:*1*actual matches:*0*Assert.ContainsSingle(x => x % 2 == 0, collection)*");
    }

    public void SinglePredicate_WhenMultipleItemsMatch_ShouldFail()
    {
        var collection = new List<int> { 2, 4, 6 };
        Action action = () => Assert.ContainsSingle(x => x % 2 == 0, collection);
        action.Should().Throw<Exception>()
            .WithMessage("*Expected collection to contain exactly one element matching the predicate.*expected matches:*1*actual matches:*3*Assert.ContainsSingle(x => x % 2 == 0, collection)*");
    }

    public void SinglePredicate_Message_WhenNoItemMatches_ShouldFail()
    {
        var collection = new List<int> { 1, 3, 5 };
        Action action = () => Assert.ContainsSingle(x => x % 2 == 0, collection, "No even numbers found: test");
        action.Should().Throw<Exception>()
            .WithMessage("*Expected collection to contain exactly one element matching the predicate.*No even numbers found: test*expected matches:*1*actual matches:*0*Assert.ContainsSingle(x => x % 2 == 0, collection)*");
    }

    public void SinglePredicate_Message_WhenMultipleItemsMatch_ShouldFail()
    {
        var collection = new List<int> { 2, 4, 6 };
        Action action = () => Assert.ContainsSingle(x => x % 2 == 0, collection, "Too many even numbers: test");
        action.Should().Throw<Exception>()
            .WithMessage("*Expected collection to contain exactly one element matching the predicate.*Too many even numbers: test*expected matches:*1*actual matches:*3*Assert.ContainsSingle(x => x % 2 == 0, collection)*");
    }

    public void Any_WhenOneItem_ShouldPass()
    {
        var collection = new List<int> { 1 };
        Assert.IsNotEmpty(collection);
    }

    public void Any_WhenMultipleItems_ShouldPass()
    {
        var collection = new List<int> { 1, 2, 3 };
        Assert.IsNotEmpty(collection);
    }

    public void IsNotEmpty_GenericICollection_ShouldUseCountWithoutEnumerating()
    {
        CountTrackingGenericCollection collection = new(1);

        Assert.IsNotEmpty(collection);

        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
    }

    public void IsNotEmpty_GenericICollection_InterpolatedString_ShouldUseCountWithoutEnumerating()
    {
        CountTrackingGenericCollection collection = new(1);
        DummyClassTrackingToStringCalls o = new();

        Assert.IsNotEmpty(collection, $"User-provided message: {o}");

        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
        o.WasToStringCalled.Should().BeFalse();
    }

    public void IsNotEmpty_GenericIEnumerable_ShouldEnumerate()
    {
        CountTrackingGenericEnumerable collection = new(1);

        Assert.IsNotEmpty(collection);

        collection.EnumerationCount.Should().Be(1);
    }

    public void IsNotEmpty_NonGenericICollection_ShouldUseCountWithoutEnumerating()
    {
        CountTrackingCollection collection = new(1);

        Assert.IsNotEmpty(collection);

        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
    }

    public void IsNotEmpty_NonGenericICollection_WhenEmpty_ShouldFailWithoutEnumerating()
    {
        CountTrackingCollection collection = new(0);

        Action action = () => Assert.IsNotEmpty(collection);

        action.Should().Throw<Exception>();
        collection.CountAccessCount.Should().Be(1);
        collection.EnumerationCount.Should().Be(0);
    }

    public void IsNotEmpty_NonGenericIEnumerable_ShouldEnumerate()
    {
        CountTrackingEnumerable collection = new(1);

        Assert.IsNotEmpty(collection);

        collection.EnumerationCount.Should().Be(1);
    }

    public void Any_InterpolatedString_WhenAnyOneItem_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.IsNotEmpty([1], $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public void Any_InterpolatedString_WhenMultipleItems_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.IsNotEmpty([1, 2, 3], $"User-provided message: {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public void Any_WhenNoItem_ShouldFail()
    {
        Action action = () => Assert.IsNotEmpty(Array.Empty<int>());
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to not be empty.

                actual count: 0

                Assert.IsNotEmpty(Array.Empty<int>())
                """);
    }

    public async Task Any_InterpolatedString_WhenNoItem_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        // Use a List<string> (not an array) so this exercises the IEnumerable<T> overload: arrays now
        // bind to the ReadOnlySpan<T> overload, and a span cannot be preserved across an await.
        var collection = new List<string>();
        Func<Task> action = async () => Assert.IsNotEmpty(collection, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .WithMessage(
                $$"""
                Assertion failed. Expected collection to not be empty.
                User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {{string.Format(null, "{0:tt}", dateTime)}}, {{string.Format(null, "{0,5:tt}", dateTime)}}

                actual count: 0

                Assert.IsNotEmpty(collection)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    private sealed class CountTrackingGenericCollection(int count) : ICollection<int>
    {
        public int Count
        {
            get
            {
                CountAccessCount++;
                return count;
            }
        }

        public int CountAccessCount { get; private set; }

        public int EnumerationCount { get; private set; }

        public bool IsReadOnly => true;

        public void Add(int item)
            => throw new NotSupportedException();

        public void Clear()
            => throw new NotSupportedException();

        public bool Contains(int item)
            => throw new NotSupportedException();

        public void CopyTo(int[] array, int arrayIndex)
            => throw new NotSupportedException();

        public bool Remove(int item)
            => throw new NotSupportedException();

        public IEnumerator<int> GetEnumerator()
        {
            EnumerationCount++;
            throw new InvalidOperationException("The ICollection<T> fast path should not enumerate.");
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CountTrackingGenericEnumerable(int count) : IEnumerable<int>
    {
        public int EnumerationCount { get; private set; }

        public IEnumerator<int> GetEnumerator()
        {
            EnumerationCount++;
            return Enumerable.Range(0, count).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class PreviewLimitCollection(bool throwOnCount = false) : ICollection<int>
    {
        public int Count => throwOnCount ? throw new InvalidOperationException("Count is unavailable.") : 40;

        public bool IsReadOnly => true;

        public int EnumerationCount { get; private set; }

        public bool RequestedItemBeyondPreview { get; private set; }

        public IEnumerator<int> GetEnumerator()
        {
            EnumerationCount++;
            for (int i = 1; i <= 32; i++)
            {
                yield return i;
            }

            RequestedItemBeyondPreview = true;
            throw new InvalidOperationException("The preview requested an element beyond its limit.");
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void Add(int item) => throw new NotSupportedException();

        public void Clear() => throw new NotSupportedException();

        public bool Contains(int item) => item is >= 1 and <= 40;

        public void CopyTo(int[] array, int arrayIndex) => throw new NotSupportedException();

        public bool Remove(int item) => throw new NotSupportedException();
    }

    private sealed class CountTrackingCollection(int count) : ICollection
    {
        public int Count
        {
            get
            {
                CountAccessCount++;
                return count;
            }
        }

        public int CountAccessCount { get; private set; }

        public int EnumerationCount { get; private set; }

        public bool IsSynchronized => false;

        public object SyncRoot { get; } = new();

        public void CopyTo(Array array, int index)
            => throw new NotSupportedException();

        public IEnumerator GetEnumerator()
        {
            EnumerationCount++;
            throw new InvalidOperationException("The ICollection fast path should not enumerate.");
        }
    }

    private sealed class CountTrackingEnumerable(int count) : IEnumerable
    {
        public int EnumerationCount { get; private set; }

        public IEnumerator GetEnumerator()
        {
            EnumerationCount++;
            return Enumerable.Range(0, count).GetEnumerator();
        }
    }

    private sealed class ThrowingCountCollection : ICollection
    {
        public int Count
        {
            get
            {
                CountAccessCount++;
                throw new InvalidOperationException("count boom");
            }
        }

        public int CountAccessCount { get; private set; }

        public int EnumerationCount { get; private set; }

        public bool IsSynchronized => false;

        public object SyncRoot { get; } = new();

        public void CopyTo(Array array, int index)
            => throw new NotSupportedException();

        public IEnumerator GetEnumerator()
        {
            EnumerationCount++;
            throw new InvalidOperationException("The ICollection fast path should not enumerate.");
        }
    }

    public void Count_IQueryable_UsesQueryableCountWithoutEnumerating()
    {
        RecordingQueryable<int> query = new(1, 2, 3);

        Assert.HasCount(3, query);

        query.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Count));
        query.EnumerationCount.Should().Be(0);
    }

    public void Count_IQueryable_WhenCountDiffers_ReportsActualCountWithoutEnumerating()
    {
        RecordingQueryable<int> query = new(1, 2);

        Action action = () => Assert.HasCount(3, query);

        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to contain a specific number of elements.

                expected count: 3
                actual count:   2

                Assert.HasCount(3, query)
                """);
        query.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Count));
        query.EnumerationCount.Should().Be(0);
    }

    public void Count_IQueryable_WhenProviderCountThrows_PropagatesWithoutEnumerating()
    {
        NotSupportedException expectedException = new("provider count not supported");
        RecordingQueryable<int> query = new([1, 2], expectedException);

        Action action = () => Assert.HasCount(2, query);

        action.Should().Throw<NotSupportedException>()
            .WithMessage("provider count not supported");
        query.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Count));
        query.EnumerationCount.Should().Be(0);
    }

    public void Count_IQueryable_InterpolatedStringHandler_IsLazyOnSuccessAndFormatsFailure()
    {
        DummyClassTrackingToStringCalls successfulMessage = new();
        RecordingQueryable<int> successfulQuery = new(1);

        Assert.HasCount(1, successfulQuery, $"success {successfulMessage}");

        successfulMessage.WasToStringCalled.Should().BeFalse();
        successfulQuery.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Count));
        successfulQuery.EnumerationCount.Should().Be(0);

        DummyClassTrackingToStringCalls failingMessage = new();
        RecordingQueryable<int> failingQuery = new();
        Action action = () => Assert.HasCount(1, failingQuery, $"count detail {failingMessage}");

        action.Should().Throw<Exception>()
            .WithMessage("*count detail DummyClassTrackingToStringCalls*expected count:*1*actual count:*0*");
        failingMessage.WasToStringCalled.Should().BeTrue();
        failingQuery.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Count));
        failingQuery.EnumerationCount.Should().Be(0);
    }

    public void IsEmpty_IQueryable_UsesQueryableCountWithoutEnumerating()
    {
        RecordingQueryable<int> query = new();

        Assert.IsEmpty(query);

        query.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Count));
        query.EnumerationCount.Should().Be(0);
    }

    public void IsEmpty_IQueryable_WhenNotEmpty_ReportsActualCountWithoutEnumerating()
    {
        RecordingQueryable<int> query = new(1, 2);

        Action action = () => Assert.IsEmpty(query);

        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to be empty.

                expected count: 0
                actual count:   2

                Assert.IsEmpty(query)
                """);
        query.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Count));
        query.EnumerationCount.Should().Be(0);
    }

    public void IsEmpty_IQueryable_InterpolatedStringHandler_IsLazyOnSuccessAndFormatsFailure()
    {
        DummyClassTrackingToStringCalls successfulMessage = new();
        RecordingQueryable<int> successfulQuery = new();

        Assert.IsEmpty(successfulQuery, $"success {successfulMessage}");

        successfulMessage.WasToStringCalled.Should().BeFalse();
        successfulQuery.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Count));
        successfulQuery.EnumerationCount.Should().Be(0);

        DummyClassTrackingToStringCalls failingMessage = new();
        RecordingQueryable<int> failingQuery = new(1);
        Action action = () => Assert.IsEmpty(failingQuery, $"empty detail {failingMessage}");

        action.Should().Throw<Exception>()
            .WithMessage("*empty detail DummyClassTrackingToStringCalls*expected count:*0*actual count:*1*");
        failingMessage.WasToStringCalled.Should().BeTrue();
        failingQuery.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Count));
        failingQuery.EnumerationCount.Should().Be(0);
    }

    public void IsNotEmpty_IQueryable_UsesQueryableAnyWithoutEnumerating()
    {
        RecordingQueryable<int> query = new(1, 2);

        Assert.IsNotEmpty(query);

        query.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Any));
        query.EnumerationCount.Should().Be(0);
    }

    public void IsNotEmpty_IQueryable_WhenEmpty_ReportsZeroCountWithoutEnumerating()
    {
        RecordingQueryable<int> query = new();

        Action action = () => Assert.IsNotEmpty(query);

        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected collection to not be empty.

                actual count: 0

                Assert.IsNotEmpty(query)
                """);
        query.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Any));
        query.EnumerationCount.Should().Be(0);
    }

    public void CountHandlers_WithOnlyFormattedMessage_FormatFailure()
    {
        DummyClassTrackingToStringCalls o = new();
        IQueryable<int> nonEmptyQuery = new[] { 1 }.AsQueryable();
        IQueryable<int> emptyQuery = Array.Empty<int>().AsQueryable();
        List<int> emptyList = [];

        Action hasCount = () => Assert.HasCount(2, nonEmptyQuery, $"{o}");
        hasCount.Should().ThrowExactly<AssertFailedException>().WithMessage("*DummyClassTrackingToStringCalls*actual count:*1*");

        Action isEmpty = () => Assert.IsEmpty(nonEmptyQuery, $"{o}");
        isEmpty.Should().ThrowExactly<AssertFailedException>().WithMessage("*DummyClassTrackingToStringCalls*actual count:*1*");

        Action isNotEmptyQuery = () => Assert.IsNotEmpty(emptyQuery, $"{o}");
        isNotEmptyQuery.Should().ThrowExactly<AssertFailedException>().WithMessage("*DummyClassTrackingToStringCalls*actual count: 0*");

        Action isNotEmptyList = () => Assert.IsNotEmpty(emptyList, $"{o}");
        isNotEmptyList.Should().ThrowExactly<AssertFailedException>().WithMessage("*DummyClassTrackingToStringCalls*actual count: 0*");
    }

    public void IsNotEmpty_IQueryable_InterpolatedStringHandler_IsLazyOnSuccessAndFormatsFailure()
    {
        DummyClassTrackingToStringCalls successfulMessage = new();
        RecordingQueryable<int> successfulQuery = new(1);

        Assert.IsNotEmpty(successfulQuery, $"success {successfulMessage}");

        successfulMessage.WasToStringCalled.Should().BeFalse();
        successfulQuery.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Any));
        successfulQuery.EnumerationCount.Should().Be(0);

        DummyClassTrackingToStringCalls failingMessage = new();
        RecordingQueryable<int> failingQuery = new();
        Action action = () => Assert.IsNotEmpty(failingQuery, $"not empty detail {failingMessage}");

        action.Should().Throw<Exception>()
            .WithMessage("*not empty detail DummyClassTrackingToStringCalls*actual count: 0*");
        failingMessage.WasToStringCalled.Should().BeTrue();
        failingQuery.Provider.ScalarOperations.Should().Equal(nameof(Queryable.Any));
        failingQuery.EnumerationCount.Should().Be(0);
    }

    private sealed class RecordingQueryable<T> : IQueryable<T>
    {
        private readonly T[] _items;

        public RecordingQueryable(params T[] items)
            : this(items, null)
        {
        }

        public RecordingQueryable(T[] items, Exception? scalarException)
        {
            _items = items;
            Provider = new(this, scalarException);
            Expression = Expression.Constant(this);
        }

        public RecordingQueryProvider<T> Provider { get; }

        public Type ElementType => typeof(T);

        public Expression Expression { get; }

        IQueryProvider IQueryable.Provider => Provider;

        public int EnumerationCount { get; private set; }

        public int ItemCount => _items.Length;

        public IEnumerator<T> GetEnumerator()
        {
            EnumerationCount++;
            return ((IEnumerable<T>)_items).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class RecordingQueryProvider<T>(RecordingQueryable<T> query, Exception? scalarException) : IQueryProvider
    {
        public List<string> ScalarOperations { get; } = [];

        public IQueryable CreateQuery(Expression expression)
            => throw new NotSupportedException("Query composition is not supported by this test provider.");

        public IQueryable<TElement> CreateQuery<TElement>(Expression expression)
            => throw new NotSupportedException("Query composition is not supported by this test provider.");

        public object? Execute(Expression expression)
            => ExecuteScalar(expression);

        public TResult Execute<TResult>(Expression expression)
            => (TResult)ExecuteScalar(expression);

        private object ExecuteScalar(Expression expression)
        {
            if (expression is not MethodCallExpression methodCall)
            {
                throw new NotSupportedException($"Unsupported query expression '{expression}'.");
            }

            ScalarOperations.Add(methodCall.Method.Name);
            if (scalarException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(scalarException).Throw();
            }

            return methodCall.Method.Name switch
            {
                nameof(Queryable.Count) => query.ItemCount,
                nameof(Queryable.Any) => query.ItemCount > 0,
                _ => throw new NotSupportedException($"Unsupported scalar operation '{methodCall.Method.Name}'."),
            };
        }
    }

#if NETCOREAPP3_1_OR_GREATER
    public void EmptyAssertions_InterpolatedSpanMemoryOverloads_AreLazyAndReportExactCounts()
    {
        foreach (int shape in new[] { 0, 1, 2 })
        {
            foreach (bool shouldBeEmpty in new[] { true, false })
            {
                int formatCalls = 0;
                int[] values = shouldBeEmpty ? [] : [17, 23];
                Action accepted = Invoke;
                accepted.Should().NotThrow();
                formatCalls.Should().Be(0);

                values = shouldBeEmpty ? [17, 23] : [];
                Action rejected = Invoke;
                AssertFailedException exception = rejected.Should().ThrowExactly<AssertFailedException>().Which;
                string expected = shouldBeEmpty
                    ? """
                        Assertion failed. Expected collection to be empty.
                        empty context

                        expected count: 0
                        actual count:   2
                        collection:     [17, 23]

                        Assert.IsEmpty(collection)
                        """
                    : """
                        Assertion failed. Expected collection to not be empty.
                        empty context

                        actual count: 0

                        Assert.IsNotEmpty(collection)
                        """;
                exception.Message.Replace("\r\n", "\n").Should().Be(expected.Replace("\r\n", "\n"));
                exception.ExpectedText.Should().Be(shouldBeEmpty ? "0" : "> 0");
                exception.ActualText.Should().Be(shouldBeEmpty ? "2" : "0");
                formatCalls.Should().Be(1);

                string Format()
                {
                    formatCalls++;
                    return "empty context";
                }

                void Invoke()
                {
                    if (shape == 0)
                    {
                        int[] collection = values;
                        if (shouldBeEmpty)
                        {
                            Assert.IsEmpty(collection, $"{Format()}");
                        }
                        else
                        {
                            Assert.IsNotEmpty(collection, $"{Format()}");
                        }
                    }
                    else if (shape == 1)
                    {
                        Span<int> collection = values;
                        if (shouldBeEmpty)
                        {
                            Assert.IsEmpty(collection, $"{Format()}");
                        }
                        else
                        {
                            Assert.IsNotEmpty(collection, $"{Format()}");
                        }
                    }
                    else
                    {
                        ReadOnlyMemory<int> collection = values;
                        if (shouldBeEmpty)
                        {
                            Assert.IsEmpty(collection, $"{Format()}");
                        }
                        else
                        {
                            Assert.IsNotEmpty(collection, $"{Format()}");
                        }
                    }
                }
            }
        }
    }

    public void IsNotEmpty_SpanAndReadOnlyMemory_EmptyInputReportsFailure()
    {
        int[] values = [17];
        Action span = () => Assert.IsNotEmpty(values.AsSpan(), collectionExpression: "collection");
        Action memory = () => Assert.IsNotEmpty((ReadOnlyMemory<int>)values, collectionExpression: "collection");
        span.Should().NotThrow();
        memory.Should().NotThrow();
        values = [];
        foreach (Action action in new[] { span, memory })
        {
            action.Should().ThrowExactly<AssertFailedException>().WithMessage(
                """
                Assertion failed. Expected collection to not be empty.

                actual count: 0

                Assert.IsNotEmpty(collection)
                """);
        }
    }

    public void Count_ScopedFailureContinuesAcrossEnumerableAndSpanMemoryOverloads()
    {
        int[] values = [17, 23];
        int formatCalls = 0;
        string Format()
        {
            formatCalls++;
            return "count scope";
        }

        (Action<int> AssertCount, bool Interpolated)[] cases =
        [
            (expected => Assert.HasCount(expected, values, "count scope", "collection"), false),
            (expected => Assert.HasCount(expected, (IEnumerable<int>)values, "count scope", "collection"), false),
            (expected => Assert.HasCount(expected, (IEnumerable)values, "count scope", "collection"), false),
            (expected => Assert.HasCount(expected, (ReadOnlySpan<int>)values, "count scope", "collection"), false),
            (expected => Assert.HasCount(expected, values.AsSpan(), $"{Format()}", "collection"), true),
            (expected => Assert.HasCount(expected, (ReadOnlyMemory<int>)values, $"{Format()}", "collection"), true),
            (expected => Assert.HasCount(expected, values.AsMemory(), $"{Format()}", "collection"), true),
        ];
        foreach ((Action<int> assertCount, bool interpolated) in cases)
        {
            formatCalls = 0;
            Action accepted = () => assertCount(2);
            accepted.Should().NotThrow();
            formatCalls.Should().Be(0);
            int continued = 0;
            Action rejected = () =>
            {
                using (Assert.Scope())
                {
                    assertCount(3);
                    continued++;
                }
            };
            AssertFailedException failure = rejected.Should().ThrowExactly<AssertFailedException>().Which;
            failure.Message.Replace("\r\n", "\n").Should().Be(
                """
                Assertion failed. Expected collection to contain a specific number of elements.
                count scope

                expected count: 3
                actual count:   2
                collection:     [17, 23]

                Assert.HasCount(3, collection)
                """.Replace("\r\n", "\n"));
            failure.ExpectedText.Should().Be("3");
            failure.ActualText.Should().Be("2");
            continued.Should().Be(1);
            formatCalls.Should().Be(interpolated ? 1 : 0);
        }
    }

    public void CountAssertions_SpanHandlersWithFailingCount_FormatMessage()
    {
        string note = "note";

        Action hasCount = () => Assert.HasCount(2, new ReadOnlySpan<string>(["a"]), $"{note}");
        hasCount.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to contain a specific number of elements.
            note

            expected count: 2
            actual count:   1
            collection:     ["a"]

            Assert.HasCount(2, new ReadOnlySpan<string>(["a"]))
            """);

        Action isEmptyReadOnlySpan = () => Assert.IsEmpty(new ReadOnlySpan<string>(["a"]), $"{note}");
        isEmptyReadOnlySpan.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to be empty.
            note

            expected count: 0
            actual count:   1
            collection:     ["a"]

            Assert.IsEmpty(new ReadOnlySpan<string>(["a"]))
            """);

        Action isEmptySpan = () => Assert.IsEmpty(new Span<string>(["a"]), $"{note}");
        isEmptySpan.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to be empty.
            note

            expected count: 0
            actual count:   1
            collection:     ["a"]

            Assert.IsEmpty(new Span<string>(["a"]))
            """);

        Action isEmptyMemory = () => Assert.IsEmpty(new ReadOnlyMemory<string>(["a"]), $"{note}");
        isEmptyMemory.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to be empty.
            note

            expected count: 0
            actual count:   1
            collection:     ["a"]

            Assert.IsEmpty(new ReadOnlyMemory<string>(["a"]))
            """);

        Action isNotEmptyReadOnlySpan = () => Assert.IsNotEmpty(ReadOnlySpan<string>.Empty, $"{note}");
        isNotEmptyReadOnlySpan.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to not be empty.
            note

            actual count: 0

            Assert.IsNotEmpty(ReadOnlySpan<string>.Empty)
            """);

        Action isNotEmptySpan = () => Assert.IsNotEmpty(Span<string>.Empty, $"{note}");
        isNotEmptySpan.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to not be empty.
            note

            actual count: 0

            Assert.IsNotEmpty(Span<string>.Empty)
            """);

        Action isNotEmptyMemory = () => Assert.IsNotEmpty(ReadOnlyMemory<string>.Empty, $"{note}");
        isNotEmptyMemory.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to not be empty.
            note

            actual count: 0

            Assert.IsNotEmpty(ReadOnlyMemory<string>.Empty)
            """);
    }
#endif

    public void CountAssertions_HandlersWithFailingCount_FormatMessage()
    {
        string note = "note";

        Action hasCountSequence = () => Assert.HasCount(2, CountSequence("a"), $"{note}");
        hasCountSequence.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to contain a specific number of elements.
            note

            expected count: 2
            actual count:   1

            Assert.HasCount(2, CountSequence("a"))
            """);

        Action hasCountArray = () => Assert.HasCount(2, new[] { "a" }, $"{note}");
        hasCountArray.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to contain a specific number of elements.
            note

            expected count: 2
            actual count:   1
            collection:     ["a"]

            Assert.HasCount(2, new[] { "a" })
            """);

        Action hasCountQueryable = () => Assert.HasCount(2, new[] { "a" }.AsQueryable(), $"{note}");
        hasCountQueryable.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to contain a specific number of elements.
            note

            expected count: 2
            actual count:   1

            Assert.HasCount(2, new[] { "a" }.AsQueryable())
            """);

        Action isEmptyQueryable = () => Assert.IsEmpty(new[] { "a" }.AsQueryable(), $"{note}");
        isEmptyQueryable.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to be empty.
            note

            expected count: 0
            actual count:   1

            Assert.IsEmpty(new[] { "a" }.AsQueryable())
            """);

        Action isNotEmptySequence = () => Assert.IsNotEmpty(CountSequence(), $"{note}");
        isNotEmptySequence.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to not be empty.
            note

            actual count: 0

            Assert.IsNotEmpty(CountSequence())
            """);

        Action isNotEmptyArray = () => Assert.IsNotEmpty(Array.Empty<string>(), $"{note}");
        isNotEmptyArray.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to not be empty.
            note

            actual count: 0

            Assert.IsNotEmpty(Array.Empty<string>())
            """);

        Action isNotEmptyQueryable = () => Assert.IsNotEmpty(Array.Empty<string>().AsQueryable(), $"{note}");
        isNotEmptyQueryable.Should().ThrowExactly<AssertFailedException>().WithMessage(
            """
            Assertion failed. Expected collection to not be empty.
            note

            actual count: 0

            Assert.IsNotEmpty(Array.Empty<string>().AsQueryable())
            """);
    }

    private static IEnumerable<string> CountSequence(params string[] items)
    {
        foreach (string item in items)
        {
            yield return item;
        }
    }
}
