// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections;
using System.Linq;

using AwesomeAssertions;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public partial class AssertTests
{
    public void CollectionPreview_HasCount_DoesNotEnumerateCyclicItem()
    {
        CollectionPreviewSentinel item = new(yieldSelfOnce: true);
        List<object> collection = [item, "still rendered"];

        Action assertion = () => Assert.HasCount(1, collection);

        string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
        item.EnumerationCount.Should().Be(0);
        GetCollectionPreviewEvidence(message).Should().Be(
            $"[{UnenumeratedCollectionPreviewSentinel}, \"still rendered\"]");
    }

#if NETCOREAPP3_1_OR_GREATER
    public void CollectionPreview_CountAssertions_PreserveThrowingProjection()
    {
        int divisor = 0;
        IEnumerable<int> collection = new[] { 1, 2 }.Select(value => value / divisor);
        string detail = "detail";
        Action[] assertions =
        [
            () => Assert.HasCount(2, collection),
            () => Assert.HasCount(2, collection, $"Count {detail}"),
            () => Assert.IsEmpty(collection, $"Empty {detail}"),
            () => Assert.ContainsSingle(collection, $"Single {detail}"),
        ];

        foreach (Action assertion in assertions)
        {
            assertion.Should().ThrowExactly<DivideByZeroException>();
        }
    }

    public void CollectionPreview_HasCount_DoesNotSortOrderedPartition()
    {
        int keySelectorCalls = 0;
        IEnumerable<int> collection = Enumerable.Range(0, 4)
            .Where(value => value >= 0)
            .OrderBy(value =>
            {
                keySelectorCalls++;
                return -value;
            })
            .Skip(1)
            .Take(2);

        Assert.HasCount(2, collection);
        keySelectorCalls.Should().Be(0);
    }

    public void CollectionPreview_HasCount_UsesCountsOfSelectManyInnerCollections()
    {
        CountTrackingGenericCollection first = new(3);
        CountTrackingGenericCollection second = new(5);
        IEnumerable<int> collection = new[] { first, second }.SelectMany(static inner => inner);

        Assert.HasCount(8, collection);
        first.CountAccessCount.Should().Be(1);
        second.CountAccessCount.Should().Be(1);
        first.EnumerationCount.Should().Be(0);
        second.EnumerationCount.Should().Be(0);
    }

    public void CollectionPreview_HasCount_DoesNotSortOrderedSequence()
    {
        int keySelectorCalls = 0;
        IOrderedEnumerable<int> collection = Enumerable.Range(0, 3).Where(value => value >= 0).OrderBy(value =>
        {
            keySelectorCalls++;
            return -value;
        });

        Assert.HasCount(3, collection);
        Action assertion = () => Assert.HasCount(2, collection);

        assertion.Should().ThrowExactly<AssertFailedException>().Which.Message.Should().Be(
            """
            Assertion failed. Expected collection to contain a specific number of elements.

            expected count: 2
            actual count:   3

            Assert.HasCount(2, collection)
            """);
        keySelectorCalls.Should().Be(0);
    }

    public void CollectionPreview_HasCountSpan_DoesNotEnumerateThrowingItem()
    {
        CollectionPreviewSentinel item = new(yieldSelfOnce: false);
        CollectionPreviewSentinel[] collection = [item];

        Action assertion = () => Assert.HasCount(2, (ReadOnlySpan<CollectionPreviewSentinel>)collection);

        string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
        item.EnumerationCount.Should().Be(0);
        GetCollectionPreviewEvidence(message).Should().Be($"[{UnenumeratedCollectionPreviewSentinel}]");
    }
#endif

    public void CollectionPreview_SnapshotFormatter_RendersSubstitutedScalar()
    {
        List<int> collection = [1, 1];
        using IDisposable registration = Assert.AddValueFormatter(next => value =>
            value is List<int> list ? $"count={next(list.Count)}" : next(value));

        Action assertion = () => Assert.AreAllDistinct(collection);

        string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
        GetCollectionPreviewEvidence(message).Should().Be("count=2");
    }

    public void CollectionPreview_MaterializedFormatter_RendersSubstitutionsWithoutRestartingChainOrEnumerating()
    {
        ArrayList collection = [1, 2];
        CollectionPreviewSentinel replacement = new(yieldSelfOnce: false);
        using IDisposable registration = Assert.AddValueFormatter(next => value =>
            ReferenceEquals(value, collection) ? $"count={next(collection.Count)}; replacement={next(replacement)}; original={next(value)}"
            : ReferenceEquals(value, replacement) ? "formatter chain restarted"
            : next(value));

        Action assertion = () => Assert.HasCount(1, collection);

        string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
        replacement.EnumerationCount.Should().Be(0);
        GetCollectionPreviewEvidence(message).Should().Be(
            $"count=2; replacement={UnenumeratedCollectionPreviewSentinel}; original=[1, 2]");
    }

    public void CollectionPreview_PredicateContains_UsesFormatterForNongenericCollection()
    {
        IEnumerable collection = new ArrayList { 1, 2 };
        Func<object?, bool> predicate = item => item is 3;
        using IDisposable registration = Assert.AddValueFormatter<ArrayList>(list => $"<{list.Count} items>");

        Action assertion = () => Assert.Contains(predicate, collection);

        string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
        GetCollectionPreviewEvidence(message).Should().Be("<2 items>");
    }

    public void CollectionPreview_SnapshotFormatter_RendersSnapshotItemsOnceWhenRequestedTwice()
    {
        RenderCountingItem item = new("item");
        List<RenderCountingItem?> collection = [item, null];
        using IDisposable registration = Assert.AddValueFormatter(next => value =>
            value is List<RenderCountingItem?> ? $"{next(value)} | {next(value)}" : next(value));

        Action assertion = () => Assert.AreAllNotNull(collection);

        string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
        GetCollectionPreviewEvidence(message).Should().Be("[item, null] | [item, null]");
        item.RenderCount.Should().Be(1);
    }

    public void CollectionPreview_MaterializedFormatter_EnumerationFailure_OmitsCollectionLine()
    {
        PreviewProbeCollection collection = new(count: 2, () => throw new InvalidOperationException("enumeration failed"));
        using IDisposable registration = Assert.AddValueFormatter(next => value => next(value));

        Action assertion = () => Assert.HasCount(1, collection);

        assertion.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected collection to contain a specific number of elements.

            expected count: 1
            actual count:   2

            Assert.HasCount(1, collection)
            """.Replace("\r\n", "\n"));
        collection.EnumerationCount.Should().Be(1);
    }

    public void CollectionPreview_MaterializedFormatter_RequestedTwice_EnumeratesOnce()
    {
        PreviewProbeCollection collection = new(count: 2, () => ((IEnumerable<int>)[1, 2]).GetEnumerator());
        using IDisposable registration = Assert.AddValueFormatter(next => value =>
            value is PreviewProbeCollection ? $"{next(value)} | {next(value)}" : next(value));

        Action assertion = () => Assert.HasCount(1, collection);

        string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
        GetCollectionPreviewEvidence(message).Should().Be("[1, 2] | [1, 2]");
        collection.EnumerationCount.Should().Be(1);
    }

    public void CollectionPreview_EnumerationThrowsInconclusive_PropagatesException()
    {
        PreviewProbeCollection collection = new(count: 2, () => throw new AssertInconclusiveException("from enumeration"));

        Action assertion = () => Assert.HasCount(1, collection);

        assertion.Should().ThrowExactly<AssertInconclusiveException>().Which.Message.Should().Be("from enumeration");
    }

    public void CollectionPreview_EnumerationThrowsOperationCanceled_PropagatesException()
    {
        PreviewProbeCollection collection = new(count: 2, () => throw new OperationCanceledException("canceled"));

        Action assertion = () => Assert.HasCount(1, collection);

        assertion.Should().ThrowExactly<OperationCanceledException>().Which.Message.Should().Be("canceled");
    }

    public void CollectionPreview_EnumerationThrowsOutOfMemory_PropagatesException()
    {
        OutOfMemoryException fatal = new("fatal sentinel");
        PreviewProbeCollection collection = new(count: 2, () => throw fatal);

        Action assertion = () => Assert.HasCount(1, collection);

        assertion.Should().ThrowExactly<OutOfMemoryException>().Which.Should().BeSameAs(fatal);
    }

    public void CollectionPreview_CountExceedsEnumeratedItems_RendersOnlyRemainder()
    {
        PreviewProbeCollection collection = new(count: 2, () => Enumerable.Empty<int>().GetEnumerator());

        Action assertion = () => Assert.HasCount(1, collection);

        string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
        GetCollectionPreviewEvidence(message).Should().Be("[... (+2)]");
    }

    public void ContainsSingle_NonGenericIterator_RetainsPreviewWithoutReenumerating()
    {
        SingleUseNonGenericSequence collection = new(1, 2);

        Action assertion = () => Assert.ContainsSingle(collection);

        assertion.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected collection to contain exactly one element.

            expected count: 1
            actual count:   2
            collection:     [1, 2]

            Assert.ContainsSingle(collection)
            """.Replace("\r\n", "\n"));
        collection.EnumerationCount.Should().Be(1);
    }

    public void ContainsSingle_NonGenericPredicateIterator_PreviewsFirstItemsAndRemainder()
    {
        SingleUseNonGenericSequence collection = new([.. Enumerable.Range(0, 33).Cast<object?>()]);

        Action assertion = () => Assert.ContainsSingle(item => item is int, collection);

        string expectedPreview = $"[{string.Join(", ", Enumerable.Range(0, 32))}, ... (+1)]";
        assertion.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            $"""
            Assertion failed. Expected collection to contain exactly one element matching the predicate.

            expected matches: 1
            actual matches:   33
            collection:       {expectedPreview}

            Assert.ContainsSingle(item => item is int, collection)
            """.Replace("\r\n", "\n"));
        collection.EnumerationCount.Should().Be(1);
    }

    public void ContainsSingle_GenericPredicateIterator_PreviewsFirstItemsAndRemainder()
    {
        IEnumerable<int> collection = YieldRange(33);

        Action assertion = () => Assert.ContainsSingle(item => item >= 0, collection);

        string message = assertion.Should().ThrowExactly<AssertFailedException>().Which.Message;
        GetCollectionPreviewEvidence(message).Should().Be($"[{string.Join(", ", Enumerable.Range(0, 32))}, ... (+1)]");
    }

    public void ContainsSingle_GenericPredicate_MissingCollectionExpression_UsesPlaceholder()
    {
        List<int> collection = [1, 2];

        Action assertion = () => Assert.ContainsSingle(item => item > 0, collection, collectionExpression: string.Empty);

        assertion.Should().ThrowExactly<AssertFailedException>().Which.Message.Should().EndWith("Assert.ContainsSingle(item => item > 0, <collection>)");
    }

#if NETCOREAPP3_1_OR_GREATER
    public void ContainsSingle_SpanInterpolatedMessageWithOnlyHole_IncludesFormattedMessage()
    {
        string message = CaptureSpanContainsSingleFailure([1, 2], marker: 42);

        message.Should().Be(
            """
            Assertion failed. Expected collection to contain exactly one element.
            42

            expected count: 1
            actual count:   2
            collection:     [1, 2]

            Assert.ContainsSingle(new Span<int>(values))
            """);
    }

    private static string CaptureSpanContainsSingleFailure(int[] values, int marker)
    {
        try
        {
            Assert.ContainsSingle(new Span<int>(values), $"{marker}");
        }
        catch (AssertFailedException ex)
        {
            return ex.Message;
        }

        throw new InvalidOperationException("Assert.ContainsSingle did not fail.");
    }
#endif

    private static IEnumerable<int> YieldRange(int count)
    {
        for (int i = 0; i < count; i++)
        {
            yield return i;
        }
    }

    private static string UnenumeratedCollectionPreviewSentinel
        => $"<{typeof(CollectionPreviewSentinel).FullName}> (contents not enumerated)";

    private static string GetCollectionPreviewEvidence(string message)
        => message.Split('\n').Single(line => line.StartsWith("collection:", StringComparison.Ordinal))
            .Substring("collection:".Length).Trim();

    private sealed class RenderCountingItem(string text)
    {
        internal int RenderCount { get; private set; }

        public override string ToString()
        {
            RenderCount++;
            return text;
        }
    }

    private sealed class SingleUseNonGenericSequence(params object?[] items) : IEnumerable
    {
        internal int EnumerationCount { get; private set; }

        public IEnumerator GetEnumerator()
        {
            EnumerationCount++;
            return EnumerationCount > 1
                ? throw new InvalidOperationException("The sequence was enumerated more than once.")
                : items.GetEnumerator();
        }
    }

    private sealed class PreviewProbeCollection(int count, Func<IEnumerator<int>> enumerate) : ICollection<int>
    {
        internal int EnumerationCount { get; private set; }

        public int Count => count;

        public bool IsReadOnly => true;

        public IEnumerator<int> GetEnumerator()
        {
            EnumerationCount++;
            return enumerate();
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void Add(int item) => throw new NotSupportedException();

        public void Clear() => throw new NotSupportedException();

        public bool Contains(int item) => throw new NotSupportedException();

        public void CopyTo(int[] array, int arrayIndex) => throw new NotSupportedException();

        public bool Remove(int item) => throw new NotSupportedException();
    }

    private sealed class CollectionPreviewSentinel(bool yieldSelfOnce) : IEnumerable<object>
    {
        internal int EnumerationCount { get; private set; }

        public IEnumerator<object> GetEnumerator()
        {
            EnumerationCount++;
            if (EnumerationCount == 1)
            {
                yield return yieldSelfOnce ? this : 1;
            }

            // Bound both recursive and linear enumeration so even the old renderer fails without hanging.
            throw new InvalidOperationException("Collection preview enumerated its sentinel.");
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
