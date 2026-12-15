// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

public sealed partial class Assert
{
    // Generic collection helpers preserve LINQ's null validation and exception behavior.
    private static void ContainsCore<T>(T expected, [NotNull] IEnumerable<T> collection, string assertMethodName, string? message, string expectedExpression, string collectionExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);
        bool contains = EnumerableContains(collection, expected, comparer: null, useCollectionComparer: true, shouldContain, out List<T>? retainedItems, out int enumeratedCount);
        if (contains == shouldContain)
        {
            return;
        }

        ReportContainsFailure(expected, RenderContainsCollectionPreview(collection, retainedItems, enumeratedCount), message, expectedExpression, collectionExpression, shouldContain);
    }

    private static void ContainsCore<T>(T expected, [NotNull] IEnumerable<T> collection, IEqualityComparer<T> comparer, string assertMethodName, string? message, string expectedExpression, string collectionExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);
        bool contains = EnumerableContains(collection, expected, comparer, useCollectionComparer: false, shouldContain, out List<T>? retainedItems, out int enumeratedCount);
        if (contains == shouldContain)
        {
            return;
        }

        ReportContainsFailure(expected, RenderContainsCollectionPreview(collection, retainedItems, enumeratedCount), message, expectedExpression, collectionExpression, shouldContain, comparer);
    }

    private static void ContainsCore(object? expected, [NotNull] IEnumerable? collection, string assertMethodName, string? message, string expectedExpression, string collectionExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);
        CheckParameterNotNull(collection, assertMethodName, "collection");

        bool contains = CollectionContains(collection, expected, comparer: null, shouldContain, out List<object?>? retainedItems, out int enumeratedCount);
        if (contains == shouldContain)
        {
            return;
        }

        ReportContainsFailure(expected, RenderContainsCollectionPreview(collection, retainedItems, enumeratedCount), message, expectedExpression, collectionExpression, shouldContain);
    }

    private static void ContainsCore(object? expected, [NotNull] IEnumerable? collection, IEqualityComparer comparer, string assertMethodName, string? message, string expectedExpression, string collectionExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);
        CheckParameterNotNull(collection, assertMethodName, "collection");
        CheckParameterNotNull(comparer, assertMethodName, "comparer");

        bool contains = CollectionContains(collection, expected, comparer, shouldContain, out List<object?>? retainedItems, out int enumeratedCount);
        if (contains == shouldContain)
        {
            return;
        }

        ReportContainsFailure(expected, RenderContainsCollectionPreview(collection, retainedItems, enumeratedCount), message, expectedExpression, collectionExpression, shouldContain, comparer);
    }

    private static void ContainsCore<T>(Func<T, bool> predicate, [NotNull] IEnumerable<T> collection, string assertMethodName, string? message, string predicateExpression, string collectionExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);
        if (!shouldContain)
        {
            if (TryFindPredicateMismatch(collection, predicate, expectedPredicateResult: false, out long index, out string? itemText))
            {
                ReportPredicateMismatchFailed(expectedPredicateResult: false, index, itemText, message, predicateExpression, collectionExpression);
            }

            return;
        }

        if (EnumerableAny(collection, predicate, out List<T>? retainedItems, out int enumeratedCount))
        {
            return;
        }

        ReportAssertContainsPredicateFailed(RenderContainsCollectionPreview(collection, retainedItems, enumeratedCount), message, predicateExpression, collectionExpression);
    }

    private static void ContainsCore(Func<object?, bool> predicate, [NotNull] IEnumerable? collection, string assertMethodName, string? message, string predicateExpression, string collectionExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);
        CheckParameterNotNull(collection, assertMethodName, "collection");
        CheckParameterNotNull(predicate, assertMethodName, "predicate");

        if (!shouldContain)
        {
            if (TryFindPredicateMismatch(collection.Cast<object?>(), predicate, expectedPredicateResult: false, out long index, out string? itemText))
            {
                ReportPredicateMismatchFailed(expectedPredicateResult: false, index, itemText, message, predicateExpression, collectionExpression);
            }

            return;
        }

        IEnumerable<object?> items = collection.Cast<object?>();
        if (EnumerableAny(items, predicate, out List<object?>? retainedItems, out int enumeratedCount))
        {
            return;
        }

        ReportAssertContainsPredicateFailed(RenderContainsCollectionPreview(items, retainedItems, enumeratedCount, collection), message, predicateExpression, collectionExpression);
    }

#if NETCOREAPP3_1_OR_GREATER
    private static void ContainsCore<T>(T expected, ReadOnlySpan<T> collection, string assertMethodName, string? message, string expectedExpression, string collectionExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);

        bool contains = false;
        foreach (T item in collection)
        {
            if (EqualityComparer<T>.Default.Equals(item, expected))
            {
                contains = true;
                break;
            }
        }

        if (contains == shouldContain)
        {
            return;
        }

        ReportContainsFailure(expected, RenderCollectionPreview(collection), message, expectedExpression, collectionExpression, shouldContain);
    }

    private static void ContainsCore<T>(T expected, ReadOnlySpan<T> collection, IEqualityComparer<T> comparer, string assertMethodName, string? message, string expectedExpression, string collectionExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);

        bool contains = false;
        foreach (T item in collection)
        {
            if (comparer.Equals(item, expected))
            {
                contains = true;
                break;
            }
        }

        if (contains == shouldContain)
        {
            return;
        }

        ReportContainsFailure(expected, RenderCollectionPreview(collection), message, expectedExpression, collectionExpression, shouldContain, comparer);
    }

    private static void ContainsCore<T>(Func<T, bool> predicate, ReadOnlySpan<T> collection, string assertMethodName, string? message, string predicateExpression, string collectionExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);

        if (!shouldContain)
        {
            if (TryFindPredicateMismatch(collection, predicate, expectedPredicateResult: false, out long index, out string? itemText))
            {
                ReportPredicateMismatchFailed(expectedPredicateResult: false, index, itemText, message, predicateExpression, collectionExpression);
            }

            return;
        }

        bool contains = false;
        foreach (T item in collection)
        {
            if (predicate(item))
            {
                contains = true;
                break;
            }
        }

        if (contains)
        {
            return;
        }

        ReportAssertContainsPredicateFailed(RenderCollectionPreview(collection), message, predicateExpression, collectionExpression);
    }
#endif

    private static void ContainsCore([NotNull] string? substring, [NotNull] string? value, StringComparison comparisonType, string assertMethodName, string? message, string substringExpression, string valueExpression, bool shouldContain)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);
        CheckParameterNotNull(value, assertMethodName, "value");
        CheckParameterNotNull(substring, assertMethodName, "substring");

#if NETCOREAPP
        bool contains = value.Contains(substring, comparisonType);
#else
        bool contains = value.IndexOf(substring, comparisonType) >= 0;
#endif
        if (contains == shouldContain)
        {
            return;
        }

        if (shouldContain)
        {
            ReportAssertContainsSubstringFailed(substring, value, comparisonType, message, substringExpression, valueExpression);
        }
        else
        {
            ReportAssertDoesNotContainSubstringFailed(substring, value, comparisonType, message, substringExpression, valueExpression);
        }
    }

    private static void StartsOrEndsWithCore(
        [NotNull] string? expectedAffix,
        [NotNull] string? value,
        StringComparison comparisonType,
        string assertMethodName,
        string expectedParameterName,
        string? message,
        string expectedExpression,
        string valueExpression,
        bool shouldMatch,
        Func<string, string, StringComparison, bool> predicate,
        Action<string, string, StringComparison, string?, string, string> reportFailure)
    {
        TelemetryCollector.TrackAssertionCall(assertMethodName);
        CheckParameterNotNull(value, assertMethodName, "value");
        CheckParameterNotNull(expectedAffix, assertMethodName, expectedParameterName);

        if (predicate(value!, expectedAffix!, comparisonType) == shouldMatch)
        {
            return;
        }

        reportFailure(expectedAffix!, value!, comparisonType, message, expectedExpression, valueExpression);
    }

    private static bool CollectionContains(IEnumerable collection, object? expected, IEqualityComparer? comparer, bool shouldContain, out List<object?>? retainedItems, out int enumeratedCount)
    {
        retainedItems = null;
        enumeratedCount = 0;
        bool retainPreview = shouldContain && collection is not ICollection;
        foreach (object? item in collection)
        {
            if (comparer is null ? object.Equals(item, expected) : comparer.Equals(item, expected))
            {
                return true;
            }

            if (retainPreview)
            {
                RetainCollectionPreviewItem(ref retainedItems, enumeratedCount, item);
            }

            enumeratedCount++;
        }

        return false;
    }

    /// <summary>
    /// Determines whether <paramref name="collection"/> contains <paramref name="expected"/>. Materialized collections
    /// keep using LINQ so their own lookup (for example a set's comparer) is honored; other sequences retain their
    /// first elements during the single pass so a failure can display them without enumerating again.
    /// </summary>
    private static bool EnumerableContains<T>(IEnumerable<T> collection, T expected, IEqualityComparer<T>? comparer, bool useCollectionComparer, bool shouldContain, out List<T>? retainedItems, out int enumeratedCount)
    {
        retainedItems = null;
        enumeratedCount = 0;
        if (!shouldContain || collection is null || IsMaterializedCollection(collection))
        {
            return useCollectionComparer ? collection!.Contains(expected) : collection!.Contains(expected, comparer);
        }

        comparer ??= EqualityComparer<T>.Default;
        foreach (T item in collection)
        {
            if (comparer.Equals(item, expected))
            {
                return true;
            }

            RetainCollectionPreviewItem(ref retainedItems, enumeratedCount, item);
            enumeratedCount++;
        }

        return false;
    }

    private static bool EnumerableAny<T>(IEnumerable<T> collection, Func<T, bool> predicate, out List<T>? retainedItems, out int enumeratedCount)
    {
        retainedItems = null;
        enumeratedCount = 0;
        if (collection is null || predicate is null || IsMaterializedCollection(collection))
        {
            return collection!.Any(predicate!);
        }

        foreach (T item in collection)
        {
            if (predicate(item))
            {
                return true;
            }

            RetainCollectionPreviewItem(ref retainedItems, enumeratedCount, item);
            enumeratedCount++;
        }

        return false;
    }

    /// <summary>
    /// Renders the collection evidence for item and predicate containment failures. Materialized collections are
    /// read again; other sequences are only shown when the assertion enumerated them completely.
    /// </summary>
    private static string? RenderContainsCollectionPreview<T>(IEnumerable<T> collection, List<T>? retainedItems, int enumeratedCount, object? formatterTarget = null)
        => retainedItems is not null
            ? RenderCollectionPreview(collection, retainedItems, enumeratedCount)
            : RenderMaterializedCollectionPreview(collection, collection as ICollection<T>, (formatterTarget ?? collection) as ICollection, formatterTarget);

    private static string? RenderContainsCollectionPreview(IEnumerable collection, List<object?>? retainedItems, int enumeratedCount)
        => RenderContainsCollectionPreview(collection.Cast<object?>(), retainedItems, enumeratedCount, collection);

    private static string? RenderMaterializedCollectionPreview<T>(IEnumerable<T> items, ICollection<T>? genericCollection, ICollection? nonGenericCollection, object? formatterTarget = null)
    {
        int count;
        try
        {
            count = genericCollection?.Count ?? nonGenericCollection?.Count ?? 0;
        }
        catch (Exception ex) when (IsCollectionPreviewException(ex))
        {
            // A count read for diagnostics must not replace the containment failure.
            return null;
        }

        return RenderCollectionPreview(items, retainedItems: null, count, formatterTarget);
    }

    private static void ReportContainsFailure(object? expected, string? collectionPreview, string? message, string expectedExpression, string collectionExpression, bool shouldContain, object? comparer = null)
    {
        if (shouldContain)
        {
            ReportAssertContainsItemFailed(expected, collectionPreview, message, expectedExpression, collectionExpression, comparer);
        }
        else
        {
            ReportAssertDoesNotContainItemFailed(expected, collectionPreview, message, expectedExpression, collectionExpression, comparer);
        }
    }
}
