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
        // Stryker disable once Block : Without formatters, the registry renders through the same built-in callback; this is an allocation-free fast path.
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
    /// Retains <paramref name="item"/> when it is within the preview limit. Assertions that already enumerate a
    /// non-materialized sequence call this during their own pass so failures never enumerate it again.
    /// </summary>
    private static void RetainCollectionPreviewItem<T>(ref List<T>? retainedItems, int index, T item)
    {
        // Stryker disable once Equality : Retaining one extra item is unobservable because rendering stops at the preview limit and derives the remainder from the total count.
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

            // Stryker disable once String : A null preview means rendering failed, so the method returns null and discards the formatter result.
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
