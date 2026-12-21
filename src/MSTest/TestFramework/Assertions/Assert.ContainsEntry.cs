// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

public sealed partial class Assert
{
    private const int ContainsEntryPreviewLimit = 10;

    /// <summary>
    /// Tests whether the dictionary contains the specified key and whether the value associated with that key
    /// equals the expected value.
    /// </summary>
    /// <typeparam name="TKey">The type of the dictionary keys.</typeparam>
    /// <typeparam name="TValue">The type of the dictionary values.</typeparam>
    /// <param name="key">The key expected to be present in the dictionary.</param>
    /// <param name="expectedValue">The value expected to be associated with <paramref name="key"/>.</param>
    /// <param name="dictionary">The dictionary, or any sequence of key/value pairs.</param>
    /// <param name="message">The message to display when the assertion fails.</param>
    /// <param name="keyExpression">The syntactic expression of key as given by the compiler via caller argument expression.</param>
    /// <param name="expectedValueExpression">The syntactic expression of expectedValue as given by the compiler via caller argument expression.</param>
    /// <param name="dictionaryExpression">The syntactic expression of dictionary as given by the compiler via caller argument expression.</param>
    /// <remarks>
    /// <para>
    /// When <paramref name="dictionary"/> implements <see cref="IDictionary{TKey, TValue}"/> or
    /// <see cref="IReadOnlyDictionary{TKey, TValue}"/>, the key is looked up once with <c>TryGetValue</c>, so the
    /// dictionary's own key comparer is honored. Otherwise, the sequence is scanned with
    /// <see cref="EqualityComparer{T}.Default"/> for the key and the assertion passes when any pair with that key
    /// has the expected value.
    /// </para>
    /// <para>
    /// Values are compared with <see cref="EqualityComparer{T}.Default"/>. Unlike
    /// <c>Assert.Contains(new KeyValuePair&lt;TKey, TValue&gt;(key, expectedValue), dictionary)</c>, the failure
    /// message distinguishes a missing key from a key associated with a different value. Exceptions thrown by the
    /// dictionary lookup (for example, <see cref="ArgumentNullException"/> for a <see langword="null"/> key in
    /// <see cref="Dictionary{TKey, TValue}"/>) are not converted into assertion failures.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// var headers = new Dictionary&lt;string, string&gt;(StringComparer.OrdinalIgnoreCase) { ["Content-Type"] = "application/json" };
    /// Assert.ContainsEntry("content-type", "application/json", headers);
    /// </code>
    /// </example>
    /// <exception cref="AssertFailedException">
    /// <paramref name="dictionary"/> is <see langword="null"/>, does not contain <paramref name="key"/>,
    /// or associates <paramref name="key"/> with a value other than <paramref name="expectedValue"/>.
    /// </exception>
    public static void ContainsEntry<TKey, TValue>(TKey key, TValue expectedValue, [NotNull] IEnumerable<KeyValuePair<TKey, TValue>>? dictionary, string? message = "", [CallerArgumentExpression(nameof(key))] string keyExpression = "", [CallerArgumentExpression(nameof(expectedValue))] string expectedValueExpression = "", [CallerArgumentExpression(nameof(dictionary))] string dictionaryExpression = "")
    {
        TelemetryCollector.TrackAssertionCall("Assert.ContainsEntry");
        CheckParameterNotNull(dictionary, "Assert.ContainsEntry", nameof(dictionary));

        EqualityComparer<TValue> valueComparer = EqualityComparer<TValue>.Default;
        bool found;
        TValue? actualValue;
        switch (dictionary)
        {
            case IDictionary<TKey, TValue> mutableDictionary:
                found = mutableDictionary.TryGetValue(key, out actualValue);
                break;
            case IReadOnlyDictionary<TKey, TValue> readOnlyDictionary:
                found = readOnlyDictionary.TryGetValue(key, out actualValue);
                break;
            default:
                ContainsEntryInSequence(key, expectedValue, dictionary, message, keyExpression, expectedValueExpression, dictionaryExpression);
                return;
        }

        if (!found)
        {
            ReportAssertContainsEntryKeyNotFound(key, expectedValue, dictionary, message, keyExpression, expectedValueExpression, dictionaryExpression);
            return;
        }

        if (!valueComparer.Equals(expectedValue, actualValue))
        {
            ReportAssertContainsEntryValueMismatch(key, expectedValue, RenderEntryValue(actualValue), actualValue?.GetType(), message, keyExpression, expectedValueExpression, dictionaryExpression);
        }
    }

    private static void ContainsEntryInSequence<TKey, TValue>(TKey key, TValue expectedValue, IEnumerable<KeyValuePair<TKey, TValue>> pairs, string? message, string keyExpression, string expectedValueExpression, string dictionaryExpression)
    {
        EqualityComparer<TKey> keyComparer = EqualityComparer<TKey>.Default;
        EqualityComparer<TValue> valueComparer = EqualityComparer<TValue>.Default;
        List<string>? mismatchedValues = null;
        List<string> previewedKeys = [];
        Type? firstMismatchType = null;
        long count = 0;
        long mismatchCount = 0;
        foreach (KeyValuePair<TKey, TValue> pair in pairs)
        {
            count++;
            if (!keyComparer.Equals(pair.Key, key))
            {
                if (mismatchedValues is null && previewedKeys.Count < ContainsEntryPreviewLimit)
                {
                    // Iterators can reuse mutable objects, so snapshot the text before advancing.
                    previewedKeys.Add(RenderEntryValue(pair.Key));
                }

                continue;
            }

            if (valueComparer.Equals(expectedValue, pair.Value))
            {
                return;
            }

            mismatchCount++;
            if (mismatchCount == 1)
            {
                firstMismatchType = pair.Value?.GetType();
            }

            mismatchedValues ??= [];
            if (mismatchedValues.Count < ContainsEntryPreviewLimit)
            {
                mismatchedValues.Add(RenderEntryValue(pair.Value));
            }
        }

        if (mismatchedValues is null)
        {
            ReportAssertContainsEntryKeyNotFound(key, expectedValue, count, RenderValueList(previewedKeys, count), message, keyExpression, expectedValueExpression, dictionaryExpression);
        }
        else
        {
            bool singleMismatch = mismatchCount == 1;
            string actualText = singleMismatch ? mismatchedValues[0] : RenderValueList(mismatchedValues, mismatchCount);
            ReportAssertContainsEntryValueMismatch(key, expectedValue, actualText, firstMismatchType, message, keyExpression, expectedValueExpression, dictionaryExpression, singleMismatch);
        }
    }

    private static void ReportAssertContainsEntryKeyNotFound<TKey, TValue>(TKey key, TValue expectedValue, IEnumerable<KeyValuePair<TKey, TValue>> dictionary, string? message, string keyExpression, string expectedValueExpression, string dictionaryExpression)
    {
        int? count = null;
        string? keysText = null;
        try
        {
            IEnumerable<TKey>? keys;
            if (dictionary is IDictionary<TKey, TValue> mutableDictionary)
            {
                count = mutableDictionary.Count;
                keys = count > 0 ? mutableDictionary.Keys : null;
            }
            else
            {
                var readOnlyDictionary = (IReadOnlyDictionary<TKey, TValue>)dictionary;
                count = readOnlyDictionary.Count;
                keys = count > 0 ? readOnlyDictionary.Keys : null;
            }

            if (keys is not null)
            {
                keysText = RenderValueList(keys.Take(ContainsEntryPreviewLimit).Select(key => RenderEntryValue(key)).ToList(), count.GetValueOrDefault());
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            keysText = string.Format(CultureInfo.CurrentCulture, FrameworkMessages.ContainsEntryKeyPreviewUnavailable, ex.GetType().Name);
        }

        ReportAssertContainsEntryKeyNotFound(key, expectedValue, count, keysText, message, keyExpression, expectedValueExpression, dictionaryExpression);
    }

    private static void ReportAssertContainsEntryKeyNotFound<TKey, TValue>(TKey key, TValue expectedValue, long? count, string? keysText, string? message, string keyExpression, string expectedValueExpression, string dictionaryExpression)
    {
        string expectedText = AssertionValueRenderer.RenderValueWithoutEnumeratingCollections(expectedValue);
        EvidenceBlock evidence = EvidenceBlock.Create()
            .AddLine("key:", AssertionValueRenderer.RenderValueWithoutEnumeratingCollections(key))
            .AddLine("expected:", expectedText);

        if (count is not null)
        {
            evidence.AddLine("count:", count.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (keysText is not null)
        {
            evidence.AddLine("keys:", keysText);
        }

        ReportAssertFailed(PrepareContainsEntryFailure(FrameworkMessages.ContainsEntryKeyNotFoundSummary, message, evidence, expectedText, null, keyExpression, expectedValueExpression, dictionaryExpression));
    }

    private static void ReportAssertContainsEntryValueMismatch<TKey, TValue>(TKey key, TValue expectedValue, string actualText, Type? actualType, string? message, string keyExpression, string expectedValueExpression, string dictionaryExpression, bool singleMismatch = true)
    {
        string expectedText = AssertionValueRenderer.RenderValueWithoutEnumeratingCollections(expectedValue);
        EvidenceBlock evidence = EvidenceBlock.Create()
            .AddLine("key:", AssertionValueRenderer.RenderValueWithoutEnumeratingCollections(key))
            .AddLine("expected:", expectedText);

        if (singleMismatch && actualType is not null && expectedValue is not null && actualType != expectedValue.GetType())
        {
            Type expectedType = expectedValue.GetType();
            evidence
                .AddLine("expected type:", expectedType.FullName ?? expectedType.Name)
                .AddLine("actual:", actualText)
                .AddLine("actual type:", actualType.FullName ?? actualType.Name);
        }
        else
        {
            evidence.AddLine(singleMismatch ? "actual:" : "actual values:", actualText);
        }

        ReportAssertFailed(PrepareContainsEntryFailure(FrameworkMessages.ContainsEntryValueMismatchSummary, message, evidence, expectedText, actualText, keyExpression, expectedValueExpression, dictionaryExpression));
    }

    private static StructuredAssertionMessage PrepareContainsEntryFailure(string summary, string? message, EvidenceBlock evidence, string expectedText, string? actualText, string keyExpression, string expectedValueExpression, string dictionaryExpression)
    {
        StructuredAssertionMessage structured = new(summary);
        structured.WithUserMessage(message);
        structured.WithEvidence(evidence);
        structured.WithExpectedAndActual(expectedText, actualText);
        structured.WithCallSiteExpression(FormatCallSiteExpression("Assert.ContainsEntry", keyExpression, expectedValueExpression, dictionaryExpression, "<key>", "<expectedValue>", "<dictionary>"));
        TelemetryCollector.SetCurrentAssertion("Assert.ContainsEntry");
        return structured;
    }

    private static string RenderEntryValue(object? value)
        => AssertionValueRenderer.RenderValueWithoutEnumeratingCollections(value);

    private static string RenderValueList(List<string> values, long totalCount)
    {
        StringBuilder sb = new();
        sb.Append('[');
        for (int i = 0; i < values.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(values[i]);
        }

        if (totalCount > values.Count)
        {
            if (values.Count > 0)
            {
                sb.Append(", ");
            }

            sb.Append(string.Format(CultureInfo.CurrentCulture, FrameworkMessages.ContainsEntryMoreItems, totalCount - values.Count));
        }

        sb.Append(']');
        return sb.ToString();
    }
}
