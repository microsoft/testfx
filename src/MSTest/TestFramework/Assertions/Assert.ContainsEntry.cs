// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

public sealed partial class Assert
{
    private const int ContainsEntryMaxPreviewedKeys = 10;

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

        if (!valueComparer.Equals(actualValue!, expectedValue))
        {
            ReportAssertContainsEntryValueMismatch(key, expectedValue, [actualValue], message, keyExpression, expectedValueExpression, dictionaryExpression);
        }
    }

    private static void ContainsEntryInSequence<TKey, TValue>(TKey key, TValue expectedValue, IEnumerable<KeyValuePair<TKey, TValue>> pairs, string? message, string keyExpression, string expectedValueExpression, string dictionaryExpression)
    {
        EqualityComparer<TKey> keyComparer = EqualityComparer<TKey>.Default;
        EqualityComparer<TValue> valueComparer = EqualityComparer<TValue>.Default;
        List<TValue?>? mismatchedValues = null;
        List<TKey> previewedKeys = [];
        int count = 0;
        foreach (KeyValuePair<TKey, TValue> pair in pairs)
        {
            count++;
            if (previewedKeys.Count < ContainsEntryMaxPreviewedKeys)
            {
                previewedKeys.Add(pair.Key);
            }

            if (!keyComparer.Equals(pair.Key, key))
            {
                continue;
            }

            if (valueComparer.Equals(pair.Value, expectedValue))
            {
                return;
            }

            (mismatchedValues ??= []).Add(pair.Value);
        }

        if (mismatchedValues is null)
        {
            ReportAssertContainsEntryKeyNotFound(key, expectedValue, count, previewedKeys, message, keyExpression, expectedValueExpression, dictionaryExpression);
        }
        else
        {
            ReportAssertContainsEntryValueMismatch(key, expectedValue, mismatchedValues, message, keyExpression, expectedValueExpression, dictionaryExpression);
        }
    }

    private static void ReportAssertContainsEntryKeyNotFound<TKey, TValue>(TKey key, TValue expectedValue, IEnumerable<KeyValuePair<TKey, TValue>> dictionary, string? message, string keyExpression, string expectedValueExpression, string dictionaryExpression)
    {
        int? count = dictionary switch
        {
            ICollection<KeyValuePair<TKey, TValue>> collection => collection.Count,
            IReadOnlyCollection<KeyValuePair<TKey, TValue>> readOnlyCollection => readOnlyCollection.Count,
            _ => null,
        };

        List<TKey>? previewedKeys = [];
        try
        {
            int enumeratedCount = 0;
            foreach (KeyValuePair<TKey, TValue> pair in dictionary)
            {
                if (previewedKeys.Count == ContainsEntryMaxPreviewedKeys && count is not null)
                {
                    break;
                }

                if (previewedKeys.Count < ContainsEntryMaxPreviewedKeys)
                {
                    previewedKeys.Add(pair.Key);
                }

                enumeratedCount++;
            }

            count ??= enumeratedCount;
        }
        catch (Exception)
        {
            // The key preview is supplemental evidence; a failing enumeration must not hide the assertion failure.
            previewedKeys = null;
        }

        ReportAssertContainsEntryKeyNotFound(key, expectedValue, count, previewedKeys, message, keyExpression, expectedValueExpression, dictionaryExpression);
    }

    private static void ReportAssertContainsEntryKeyNotFound<TKey, TValue>(TKey key, TValue expectedValue, int? count, List<TKey>? previewedKeys, string? message, string keyExpression, string expectedValueExpression, string dictionaryExpression)
    {
        string expectedText = AssertionValueRenderer.RenderValue(expectedValue);
        EvidenceBlock evidence = EvidenceBlock.Create()
            .AddLine("key:", AssertionValueRenderer.RenderValue(key))
            .AddLine("expected:", expectedText);

        if (count is not null)
        {
            evidence.AddLine("count:", count.Value.ToString(CultureInfo.InvariantCulture));
            if (count.Value > 0 && previewedKeys is not null)
            {
                evidence.AddLine("keys:", RenderValueList(previewedKeys, count.Value, AssertionValueRenderer.RenderValueWithoutEnumeratingCollections));
            }
        }

        StructuredAssertionMessage structured = new(FrameworkMessages.ContainsEntryKeyNotFoundSummary);
        structured.WithUserMessage(message);
        structured.WithEvidence(evidence);
        structured.WithExpectedAndActual(expectedText, null);
        structured.WithCallSiteExpression(FormatCallSiteExpression("Assert.ContainsEntry", keyExpression, expectedValueExpression, dictionaryExpression, "<key>", "<expectedValue>", "<dictionary>"));
        TelemetryCollector.SetCurrentAssertion("Assert.ContainsEntry");
        ReportAssertFailed(structured);
    }

    private static void ReportAssertContainsEntryValueMismatch<TKey, TValue>(TKey key, TValue expectedValue, List<TValue?> actualValues, string? message, string keyExpression, string expectedValueExpression, string dictionaryExpression)
    {
        string expectedText = AssertionValueRenderer.RenderValue(expectedValue);
        string actualText = actualValues.Count == 1
            ? AssertionValueRenderer.RenderValue(actualValues[0])
            : RenderValueList(actualValues, actualValues.Count, AssertionValueRenderer.RenderValue);

        EvidenceBlock evidence = EvidenceBlock.Create()
            .AddLine("key:", AssertionValueRenderer.RenderValue(key))
            .AddLine("expected:", expectedText);

        if (actualValues.Count == 1
            && expectedValue is not null
            && actualValues[0] is { } actualValue
            && actualValue.GetType() != expectedValue.GetType())
        {
            Type expectedType = expectedValue.GetType();
            Type actualType = actualValue.GetType();
            evidence
                .AddLine("expected type:", expectedType.FullName ?? expectedType.Name)
                .AddLine("actual:", actualText)
                .AddLine("actual type:", actualType.FullName ?? actualType.Name);
        }
        else
        {
            evidence.AddLine(actualValues.Count == 1 ? "actual:" : "actual values:", actualText);
        }

        StructuredAssertionMessage structured = new(FrameworkMessages.ContainsEntryValueMismatchSummary);
        structured.WithUserMessage(message);
        structured.WithEvidence(evidence);
        structured.WithExpectedAndActual(expectedText, actualText);
        structured.WithCallSiteExpression(FormatCallSiteExpression("Assert.ContainsEntry", keyExpression, expectedValueExpression, dictionaryExpression, "<key>", "<expectedValue>", "<dictionary>"));
        TelemetryCollector.SetCurrentAssertion("Assert.ContainsEntry");
        ReportAssertFailed(structured);
    }

    private static string RenderValueList<T>(List<T> values, int totalCount, Func<object?, string> render)
    {
        StringBuilder sb = new();
        sb.Append('[');
        for (int i = 0; i < values.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append(render(values[i]));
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
