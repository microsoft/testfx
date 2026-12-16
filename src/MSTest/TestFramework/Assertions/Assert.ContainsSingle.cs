// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

public sealed partial class Assert
{
#pragma warning disable RS0026 // Do not add multiple public overloads with optional parameters

    /// <summary>
    /// Tests whether the specified collection contains exactly one element.
    /// </summary>
    /// <typeparam name="T">The type of the collection items.</typeparam>
    /// <param name="collection">The collection.</param>
    /// <param name="message">The message to display when the assertion fails.</param>
    /// <param name="collectionExpression">
    /// The syntactic expression of collection as given by the compiler via caller argument expression.
    /// Users shouldn't pass a value for this parameter.
    /// </param>
    /// <returns>The item.</returns>
#pragma warning disable IDE0060 // Remove unused parameter
    public static T ContainsSingle<T>(IEnumerable<T> collection, [InterpolatedStringHandlerArgument(nameof(collection))] ref AssertSingleInterpolatedStringHandler<T> message, [CallerArgumentExpression(nameof(collection))] string collectionExpression = "")
#pragma warning restore IDE0060 // Remove unused parameter
        => message.ComputeAssertion(collectionExpression);

#pragma warning disable RS0027 // API with optional parameter(s) should have the most parameters amongst its public overloads

    #region ContainsSingle

    /// <summary>
    /// Tests whether the specified collection contains exactly one element.
    /// </summary>
    /// <typeparam name="T">The type of the collection items.</typeparam>
    /// <param name="collection">The collection.</param>
    /// <param name="message">The message to display when the assertion fails.</param>
    /// <param name="collectionExpression">
    /// The syntactic expression of collection as given by the compiler via caller argument expression.
    /// Users shouldn't pass a value for this parameter.
    /// </param>
    /// <returns>The item.</returns>
    public static T ContainsSingle<T>(IEnumerable<T> collection, string? message = "", [CallerArgumentExpression(nameof(collection))] string collectionExpression = "")
    {
        TelemetryCollector.TrackAssertionCall("Assert.ContainsSingle");
        T item = default!;
        int count = 0;
        bool retainPreview = !IsMaterializedCollection(collection);
        List<T>? retainedItems = null;
        foreach (T current in collection)
        {
            if (count == 0)
            {
                item = current;
            }

            if (retainPreview)
            {
                RetainCollectionPreviewItem(ref retainedItems, count, current);
            }

            count++;
        }

        if (count == 1)
        {
            return item;
        }

        ReportAssertContainsSingleFailed(count, RenderCollectionPreview(collection, retainedItems, count), message, collectionExpression);
        // Unreachable code but compiler cannot work it out
        return default!;
    }

    /// <summary>
    /// Tests whether the specified collection contains exactly one element.
    /// </summary>
    /// <param name="collection">The collection.</param>
    /// <param name="message">The message to display when the assertion fails.</param>
    /// <param name="collectionExpression">
    /// The syntactic expression of collection as given by the compiler via caller argument expression.
    /// Users shouldn't pass a value for this parameter.
    /// </param>
    /// <returns>The item.</returns>
    public static object? ContainsSingle(IEnumerable collection, string? message = "", [CallerArgumentExpression(nameof(collection))] string collectionExpression = "")
    {
        TelemetryCollector.TrackAssertionCall("Assert.ContainsSingle");
        object? item = null;
        int count = 0;
        bool retainPreview = collection is not ICollection;
        List<object?>? retainedItems = null;
        foreach (object? current in collection)
        {
            if (count == 0)
            {
                item = current;
            }

            if (retainPreview)
            {
                RetainCollectionPreviewItem(ref retainedItems, count, current);
            }

            count++;
        }

        if (count == 1)
        {
            return item;
        }

        ReportAssertContainsSingleFailed(count, RenderCollectionPreview(collection.Cast<object?>(), retainedItems, count, collection), message, collectionExpression);
        // Unreachable code but compiler cannot work it out
        return default;
    }

    /// <summary>
    /// Tests whether the specified collection contains exactly one element that matches the given predicate.
    /// </summary>
    /// <typeparam name="T">The type of the collection items.</typeparam>
    /// <param name="predicate">A function to test each element for a condition.</param>
    /// <param name="collection">The collection.</param>
    /// <param name="message">The message to display when the assertion fails.</param>
    /// <param name="predicateExpression">
    /// The syntactic expression of predicate as given by the compiler via caller argument expression.
    /// Users shouldn't pass a value for this parameter.
    /// </param>
    /// <param name="collectionExpression">
    /// The syntactic expression of collection as given by the compiler via caller argument expression.
    /// Users shouldn't pass a value for this parameter.
    /// </param>
    /// <returns>The item that matches the predicate.</returns>
    public static T ContainsSingle<T>(Func<T, bool> predicate, IEnumerable<T> collection, string? message = "", [CallerArgumentExpression(nameof(predicate))] string predicateExpression = "", [CallerArgumentExpression(nameof(collection))] string collectionExpression = "")
    {
        TelemetryCollector.TrackAssertionCall("Assert.ContainsSingle");
        T firstMatch = default!;
        int matchCount = 0;
        int count = 0;
        bool retainPreview = !IsMaterializedCollection(collection);
        List<T>? retainedItems = null;
        foreach (T item in collection)
        {
            if (retainPreview)
            {
                RetainCollectionPreviewItem(ref retainedItems, count, item);
            }

            count++;
            if (!predicate(item))
            {
                continue;
            }

            if (matchCount == 0)
            {
                firstMatch = item;
            }

            matchCount++;
        }

        if (matchCount == 1)
        {
            return firstMatch;
        }

        ReportAssertSingleMatchFailed(matchCount, RenderCollectionPreview(collection, retainedItems, count), message, predicateExpression, collectionExpression);
        // Unreachable code but compiler cannot work it out
        return default!;
    }

    /// <summary>
    /// Tests whether the specified collection contains exactly one element that matches the given predicate.
    /// </summary>
    /// <param name="predicate">A function to test each element for a condition.</param>
    /// <param name="collection">The collection.</param>
    /// <param name="message">The message to display when the assertion fails.</param>
    /// <param name="predicateExpression">
    /// The syntactic expression of predicate as given by the compiler via caller argument expression.
    /// Users shouldn't pass a value for this parameter.
    /// </param>
    /// <param name="collectionExpression">
    /// The syntactic expression of collection as given by the compiler via caller argument expression.
    /// Users shouldn't pass a value for this parameter.
    /// </param>
    /// <returns>The item that matches the predicate.</returns>
    public static object? ContainsSingle(Func<object?, bool> predicate, IEnumerable collection, string? message = "", [CallerArgumentExpression(nameof(predicate))] string predicateExpression = "", [CallerArgumentExpression(nameof(collection))] string collectionExpression = "")
    {
        TelemetryCollector.TrackAssertionCall("Assert.ContainsSingle");
        object? firstMatch = null;
        int matchCount = 0;
        int count = 0;
        bool retainPreview = collection is not ICollection;
        List<object?>? retainedItems = null;
        foreach (object? item in collection)
        {
            if (retainPreview)
            {
                RetainCollectionPreviewItem(ref retainedItems, count, item);
            }

            count++;
            if (!predicate(item))
            {
                continue;
            }

            if (matchCount == 0)
            {
                firstMatch = item;
            }

            matchCount++;
        }

        if (matchCount == 1)
        {
            return firstMatch;
        }

        ReportAssertSingleMatchFailed(matchCount, RenderCollectionPreview(collection.Cast<object?>(), retainedItems, count, collection), message, predicateExpression, collectionExpression);
        // Unreachable code but compiler cannot work it out
        return default;
    }

    #endregion // ContainsSingle

    [DoesNotReturn]
    private static void ReportAssertContainsSingleFailed(int actualCount, string? collectionPreview, string? userMessage, string collectionExpression)
    {
        EvidenceBlock evidence = EvidenceBlock.Create()
            .AddLine("expected count:", "1")
            .AddLine("actual count:", actualCount.ToString(CultureInfo.CurrentCulture));
        AddCollectionPreview(evidence, collectionPreview);
        StructuredAssertionMessage structured = new(FrameworkMessages.ContainsSingleFailedSummary);
        structured.WithUserMessage(userMessage);
        structured.WithEvidence(evidence);
        structured.WithExpectedAndActual("1", actualCount.ToString(CultureInfo.CurrentCulture));
        structured.WithCallSiteExpression(FormatCallSiteExpression("Assert.ContainsSingle", collectionExpression, "<collection>"));
        TelemetryCollector.SetCurrentAssertion("Assert.ContainsSingle");
        ReportAssertFailed(structured);
    }

    [DoesNotReturn]
    private static void ReportAssertSingleMatchFailed(int actualCount, string? collectionPreview, string? userMessage, string predicateExpression, string collectionExpression)
    {
        EvidenceBlock evidence = EvidenceBlock.Create()
            .AddLine("expected matches:", "1")
            .AddLine("actual matches:", actualCount.ToString(CultureInfo.CurrentCulture));
        AddCollectionPreview(evidence, collectionPreview);
        StructuredAssertionMessage structured = new(FrameworkMessages.ContainsSingleMatchFailedSummary);
        structured.WithUserMessage(userMessage);
        structured.WithEvidence(evidence);
        structured.WithExpectedAndActual("1", actualCount.ToString(CultureInfo.CurrentCulture));
        structured.WithCallSiteExpression(FormatCallSiteExpression("Assert.ContainsSingle", predicateExpression, collectionExpression, "<predicate>", "<collection>"));
        TelemetryCollector.SetCurrentAssertion("Assert.ContainsSingle");
        ReportAssertFailed(structured);
    }
}
