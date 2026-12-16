// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

public sealed partial class Assert
{
    // Matches the default collection truncation limit in RFC 012.
    private const int MaxCollectionPreviewItems = 32;

    private const string CollectionPreviewLabel = "collection:";

    private static bool IsMaterializedCollection<T>(IEnumerable<T> collection)
        => collection is ICollection<T> or ICollection;

    private static string RenderCollectionSnapshot<T>(List<T> snapshot)
    {
        if (!AssertionValueFormatterRegistry.HasFormatters)
        {
            return RenderCollectionSnapshotItems(snapshot);
        }

        string? preview = null;
        return AssertionValueFormatterRegistry.Render(snapshot, value => object.ReferenceEquals(value, snapshot)
            ? (preview ??= RenderCollectionSnapshotItems(snapshot))
            : AssertionValueRenderer.RenderBuiltInWithoutEnumeratingCollections(value));
    }

    private static string RenderCollectionSnapshotItems<T>(List<T> snapshot)
    {
        StringBuilder builder = new();
        int count = snapshot.Count;
        int previewCount = Math.Min(count, MaxCollectionPreviewItems);
        for (int i = 0; i < previewCount; i++)
        {
            AppendCollectionPreviewItem(builder, i, snapshot[i]);
        }

        return CompleteCollectionPreview(builder, count - previewCount);
    }

    /// <summary>
    /// Counts <paramref name="collection"/> without enumerating materialized collections or forcing ordered
    /// sequences to sort. When counting by enumeration, retains the first elements for failure diagnostics.
    /// </summary>
    /// <param name="collection">The collection to count.</param>
    /// <param name="retainedItems">
    /// The retained preview items, or <see langword="null"/> when counting did not capture any items.
    /// </param>
    private static int GetCountAndRetainCollectionPreview<T>(IEnumerable<T> collection, out List<T>? retainedItems)
    {
        retainedItems = null;
        if (collection is null)
        {
            // Preserve LINQ's ArgumentNullException for null collections.
            return collection!.Count();
        }

        if (collection is ICollection<T> genericCollection)
        {
            return genericCollection.Count;
        }

        if (collection is ICollection nonGenericCollection)
        {
            return nonGenericCollection.Count;
        }

#if NET6_0_OR_GREATER
        if (collection is IOrderedEnumerable<T>)
        {
            // LINQ can count the source without sorting or evaluating key selectors.
            return collection.Count();
        }

        if (collection.TryGetNonEnumeratedCount(out int knownCount))
        {
            return knownCount;
        }
#endif

        int count = 0;
        foreach (T item in collection)
        {
            RetainCollectionPreviewItem(ref retainedItems, count, item);
            count = checked(count + 1);
        }

        return count;
    }

    /// <summary>
    /// Retains <paramref name="item"/> when it is within the preview limit. Assertions that already enumerate a
    /// non-materialized sequence call this during their own pass so failures never enumerate it again.
    /// </summary>
    private static void RetainCollectionPreviewItem<T>(ref List<T>? retainedItems, int index, T item)
    {
        if (index < MaxCollectionPreviewItems)
        {
            (retainedItems ??= []).Add(item);
        }
    }

    /// <summary>
    /// Renders a truncated preview of a collection for the <c>collection:</c> evidence line.
    /// </summary>
    /// <param name="items">The collection items.</param>
    /// <param name="retainedItems">
    /// Items retained while the assertion enumerated a non-materialized sequence, or <see langword="null"/> to
    /// read <paramref name="items"/> again (only valid for materialized collections).
    /// </param>
    /// <param name="totalCount">The total number of elements in the collection.</param>
    /// <param name="formatterTarget">
    /// The object exposed to user value formatters when <paramref name="items"/> is read again; defaults to
    /// <paramref name="items"/>.
    /// </param>
    /// <returns>The preview, or <see langword="null"/> when the collection is empty or cannot be enumerated.</returns>
    private static string? RenderCollectionPreview<T>(IEnumerable<T> items, List<T>? retainedItems, int totalCount, object? formatterTarget = null)
    {
        if (totalCount == 0)
        {
            return null;
        }

        if (retainedItems is not null)
        {
            return RenderCollectionPreviewItems(retainedItems, totalCount);
        }

        if (!IsMaterializedCollection(items) && formatterTarget is not ICollection)
        {
            return null;
        }

        if (!AssertionValueFormatterRegistry.HasFormatters)
        {
            return RenderCollectionPreviewItems(items, totalCount);
        }

        object original = formatterTarget ?? items;
        string? preview = null;
        bool rendered = false;
        string result = AssertionValueFormatterRegistry.Render(original, value =>
        {
            if (!object.ReferenceEquals(value, original))
            {
                return AssertionValueRenderer.RenderBuiltInWithoutEnumeratingCollections(value);
            }

            if (!rendered)
            {
                preview = RenderCollectionPreviewItems(items, totalCount);
                rendered = true;
            }

            return preview ?? string.Empty;
        });
        return rendered && preview is null ? null : result;
    }

    private static string? RenderCollectionPreviewItems<T>(IEnumerable<T> items, int totalCount)
    {
        StringBuilder builder = new();
        int renderedCount = 0;
        try
        {
            using IEnumerator<T> enumerator = items.GetEnumerator();

            // Check the limit before MoveNext so an item beyond the preview is never requested.
            while (renderedCount < MaxCollectionPreviewItems && enumerator.MoveNext())
            {
                AppendCollectionPreviewItem(builder, renderedCount++, enumerator.Current);
            }
        }
        catch (Exception ex) when (IsCollectionPreviewException(ex))
        {
            // The preview is supplemental; keep reporting the original failure if the collection cannot be enumerated.
            return null;
        }

        return CompleteCollectionPreview(builder, totalCount - renderedCount);
    }

    private static bool IsCollectionPreviewException(Exception exception)
        => exception is not OutOfMemoryException and not StackOverflowException and not UnitTestAssertException and not OperationCanceledException;

#if NETCOREAPP3_1_OR_GREATER
    private static string? RenderCollectionPreview<T>(ReadOnlySpan<T> items)
    {
        if (items.IsEmpty)
        {
            return null;
        }

        StringBuilder builder = new();
        int renderedCount = Math.Min(items.Length, MaxCollectionPreviewItems);
        for (int i = 0; i < renderedCount; i++)
        {
            AppendCollectionPreviewItem(builder, i, items[i]);
        }

        return CompleteCollectionPreview(builder, items.Length - renderedCount);
    }
#endif

    private static void AppendCollectionPreviewItem<T>(StringBuilder builder, int index, T item)
    {
        builder.Append(index == 0 ? "[" : ", ");
        builder.Append(AssertionValueRenderer.RenderValueWithoutEnumeratingCollections(item));
    }

    private static string CompleteCollectionPreview(StringBuilder builder, int remainingCount)
    {
        if (builder.Length == 0)
        {
            builder.Append('[');
        }

        if (remainingCount > 0)
        {
            builder.Append(builder.Length == 1 ? "... (+" : ", ... (+")
                .Append(remainingCount.ToString(CultureInfo.CurrentCulture))
                .Append(')');
        }

        return builder.Append(']').ToString();
    }

    private static void AddCollectionPreview(EvidenceBlock evidence, string? collectionPreview)
    {
        if (collectionPreview is not null)
        {
            evidence.AddLine(CollectionPreviewLabel, collectionPreview);
        }
    }
}
