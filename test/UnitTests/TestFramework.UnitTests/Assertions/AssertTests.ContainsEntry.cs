// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections.ObjectModel;

using AwesomeAssertions;

using Moq;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestTools.UnitTesting.UnitTests;

public partial class AssertTests : TestContainer
{
    public void ContainsEntry_MatchingEntry_UsesDictionaryKeyComparerAndAcceptsNullValues()
    {
        Dictionary<string, string?> headers = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Type"] = "application/json",
            ["Empty"] = null,
        };
        IReadOnlyDictionary<string, string?> readOnly = new ReadOnlyDictionary<string, string?>(headers);

        Action action = () =>
        {
            Assert.ContainsEntry("content-type", "application/json", headers);
            Assert.ContainsEntry("EMPTY", null, headers);
            Assert.ContainsEntry("content-type", "application/json", readOnly);
        };

        action.Should().NotThrow();
    }

    public void ContainsEntry_MissingKey_ReportsKeyCountAndKeys()
    {
        SortedDictionary<string, int> dictionary = new(StringComparer.Ordinal) { ["a"] = 1, ["c"] = 3 };

        Action action = () => Assert.ContainsEntry("b", 2, dictionary, "context");

        AssertFailedException failure = action.Should().ThrowExactly<AssertFailedException>().Which;
        failure.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.
            context

            key:      "b"
            expected: 2
            count:    2
            keys:     ["a", "c"]

            Assert.ContainsEntry("b", 2, dictionary)
            """.Replace("\r\n", "\n"));
        failure.ExpectedText.Should().Be("2");
        failure.ActualText.Should().BeNull();
    }

    public void ContainsEntry_MissingKeyInEmptyDictionary_OmitsKeys()
    {
        Dictionary<string, int> dictionary = [];

        Action action = () => Assert.ContainsEntry("b", 2, dictionary);

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.

            key:      "b"
            expected: 2
            count:    0

            Assert.ContainsEntry("b", 2, dictionary)
            """.Replace("\r\n", "\n"));
    }

    public void ContainsEntry_MissingKeyInLargeDictionary_TruncatesKeyPreview()
    {
        SortedDictionary<int, int> dictionary = [];
        for (int i = 0; i < 25; i++)
        {
            dictionary[i] = i;
        }

        Action action = () => Assert.ContainsEntry(100, 0, dictionary);

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.

            key:      100
            expected: 0
            count:    25
            keys:     [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, ... (15 more)]

            Assert.ContainsEntry(100, 0, dictionary)
            """.Replace("\r\n", "\n"));
    }

    public void ContainsEntry_ReadOnlyDictionaryWithUnavailablePreview_StillReportsMissingKey()
    {
        Mock<IReadOnlyDictionary<string, int>> mock = new(MockBehavior.Strict);
        int unused = 0;
        mock.Setup(d => d.TryGetValue("b", out unused)).Returns(false);
        mock.SetupGet(d => d.Count).Returns(1);
        mock.SetupGet(d => d.Keys).Throws<NotSupportedException>();
        IReadOnlyDictionary<string, int> dictionary = mock.Object;
        Action action = () => Assert.ContainsEntry("b", 2, dictionary);

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.

            key:      "b"
            expected: 2
            count:    1
            keys:     Preview unavailable (NotSupportedException).

            Assert.ContainsEntry("b", 2, dictionary)
            """.Replace("\r\n", "\n"));
        mock.Verify(d => d.TryGetValue("b", out unused), Times.Once);
    }

    public void ContainsEntry_WrongValue_ReportsExpectedAndActualValues()
    {
        Dictionary<string, string?> dictionary = new() { ["status"] = "pending", ["missing"] = null };

        Action wrongValue = () => Assert.ContainsEntry("status", "done", dictionary);
        Action nullActual = () => Assert.ContainsEntry("missing", "done", dictionary);

        AssertFailedException failure = wrongValue.Should().ThrowExactly<AssertFailedException>().Which;
        failure.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to associate the specified key with the expected value.

            key:      "status"
            expected: "done"
            actual:   "pending"

            Assert.ContainsEntry("status", "done", dictionary)
            """.Replace("\r\n", "\n"));
        failure.ExpectedText.Should().Be("\"done\"");
        failure.ActualText.Should().Be("\"pending\"");

        AssertFailedException nullFailure = nullActual.Should().ThrowExactly<AssertFailedException>().Which;
        nullFailure.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to associate the specified key with the expected value.

            key:      "missing"
            expected: "done"
            actual:   null

            Assert.ContainsEntry("missing", "done", dictionary)
            """.Replace("\r\n", "\n"));
    }

    public void ContainsEntry_WrongValueOfDifferentRuntimeType_ReportsTypes()
    {
        Dictionary<string, object> properties = new() { ["count"] = 1L };

        Action action = () => Assert.ContainsEntry("count", 1, properties);

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to associate the specified key with the expected value.

            key:           "count"
            expected:      1
            expected type: System.Int32
            actual:        1
            actual type:   System.Int64

            Assert.ContainsEntry("count", 1, properties)
            """.Replace("\r\n", "\n"));
    }

    public void ContainsEntry_PairSequenceWithRepeatedKeys_PassesWhenAnyPairMatchesAndReportsAllMismatches()
    {
        List<KeyValuePair<string, string>> pairs = [new("Accept", "text/html"), new("Accept", "application/json"), new("Host", "localhost")];

        Action matching = () => Assert.ContainsEntry("Accept", "application/json", pairs);
        Action mismatching = () => Assert.ContainsEntry("Accept", "image/png", pairs);
        Action missing = () => Assert.ContainsEntry("accept-language", "en", pairs);

        matching.Should().NotThrow();
        AssertFailedException mismatch = mismatching.Should().ThrowExactly<AssertFailedException>().Which;
        mismatch.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to associate the specified key with the expected value.

            key:           "Accept"
            expected:      "image/png"
            actual values: ["text/html", "application/json"]

            Assert.ContainsEntry("Accept", "image/png", pairs)
            """.Replace("\r\n", "\n"));
        mismatch.ActualText.Should().Be("[\"text/html\", \"application/json\"]");
        missing.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.

            key:      "accept-language"
            expected: "en"
            count:    3
            keys:     ["Accept", "Accept", "Host"]

            Assert.ContainsEntry("accept-language", "en", pairs)
            """.Replace("\r\n", "\n"));
    }

    public void ContainsEntry_SingleUsePairSequence_IsEnumeratedOnceOnFailure()
    {
        int enumerations = 0;
        IEnumerable<KeyValuePair<string, int>> Pairs()
        {
            enumerations++;
            yield return new("a", 1);
        }

        Action action = () => Assert.ContainsEntry("b", 2, Pairs());

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Should().Contain("keys:     [\"a\"]");
        enumerations.Should().Be(1);
    }

    public void ContainsEntry_RepeatedKeyWithManyWrongValues_BoundsTheDiagnostic()
    {
        IEnumerable<KeyValuePair<string, int>> pairs = Enumerable.Range(0, 25).Select(value => new KeyValuePair<string, int>("a", value));
        Action action = () => Assert.ContainsEntry("a", -1, pairs);

        AssertFailedException failure = action.Should().ThrowExactly<AssertFailedException>().Which;
        failure.ActualText.Should().Be("[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, ... (15 more)]");
    }

    public void ContainsEntry_WrongLazyValue_DoesNotEnumerateValuesForDiagnostics()
    {
        IEnumerable<int> expected = Enumerable.Repeat(1, 1);
        Dictionary<string, IEnumerable<int>> dictionary = new() { ["a"] = Enumerable.Repeat(2, 1).Select(static int (_) => throw new InvalidOperationException("The value must not be enumerated.")) };
        Action action = () => Assert.ContainsEntry("a", expected, dictionary);

        AssertFailedException failure = action.Should().ThrowExactly<AssertFailedException>().Which;
        failure.ActualText.Should().EndWith("> (contents not enumerated)");
    }

    public void ContainsEntry_MutableIteratorValue_ReportsValuesSeenDuringComparison()
    {
        static IEnumerable<KeyValuePair<string, MutableEntryPart>> Pairs()
        {
            MutableEntryPart value = new() { Number = 1 };
            try
            {
                yield return new("key", value);
                value.Number = 2;
                yield return new("key", value);
            }
            finally
            {
                value.Number = 3;
            }
        }

        Action action = () => Assert.ContainsEntry("key", new MutableEntryPart { Number = 3 }, Pairs());

        action.Should().ThrowExactly<AssertFailedException>().Which.ActualText.Should().Be("[1, 2]");
    }

    public void ContainsEntry_MutableIteratorKey_ReportsKeysSeenDuringComparison()
    {
        static IEnumerable<KeyValuePair<MutableEntryPart, int>> Pairs()
        {
            MutableEntryPart key = new() { Number = 1 };
            yield return new(key, 0);
            key.Number = 2;
            yield return new(key, 0);
        }

        Action action = () => Assert.ContainsEntry(new MutableEntryPart { Number = 3 }, 0, Pairs());

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.

            key:      3
            expected: 0
            count:    2
            keys:     [1, 2]

            Assert.ContainsEntry(new MutableEntryPart { Number = 3 }, 0, Pairs())
            """.Replace("\r\n", "\n"));
    }

    public void ContainsEntry_DictionaryLookup_UsesTryGetValueOnceWithoutIndexer()
    {
        CountingDictionary dictionary = new() { ["a"] = 1 };

        Assert.ContainsEntry("a", 1, dictionary);
        Action action = () => Assert.ContainsEntry("a", 2, dictionary);

        action.Should().ThrowExactly<AssertFailedException>();
        dictionary.TryGetValueCalls.Should().Be(2);
        dictionary.IndexerCalls.Should().Be(0);
    }

    public void ContainsEntry_NullDictionary_ReportsParameterFailureEvenInScope()
    {
        Dictionary<string, int>? dictionary = null;
        bool continued = false;

        Action action = () =>
        {
            using (Assert.Scope())
            {
                Assert.ContainsEntry("a", 1, dictionary);
                continued = true;
            }
        };

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Should()
            .Be("Assert.ContainsEntry failed. The parameter 'dictionary' is invalid. The value cannot be null.");
        continued.Should().BeFalse();
    }

    public void ContainsEntry_InScope_RecordsOneFailurePerCall()
    {
        Dictionary<string, int> dictionary = new() { ["a"] = 1 };
        int continued = 0;

        Action action = () =>
        {
            using (Assert.Scope())
            {
                Assert.ContainsEntry("a", 2, dictionary);
                continued++;
            }
        };

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Should()
            .StartWith("Assertion failed. Expected dictionary to associate the specified key with the expected value.");
        continued.Should().Be(1);
    }

    public void ContainsEntry_LookupException_PropagatesUnchanged()
    {
        Dictionary<string, int> dictionary = new() { ["a"] = 1 };

        Action action = () => Assert.ContainsEntry(null!, 1, dictionary);

        action.Should().ThrowExactly<ArgumentNullException>();
    }

    public void ContainsEntry_MissingKeyInScope_DoesNotAlsoReportValueMismatch()
    {
        Dictionary<string, int> dictionary = new() { ["a"] = 1 };

        Action action = () =>
        {
            using (Assert.Scope())
            {
                Assert.ContainsEntry("b", 2, dictionary);
            }
        };

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.

            key:      "b"
            expected: 2
            count:    1
            keys:     ["a"]

            Assert.ContainsEntry("b", 2, dictionary)
            """.Replace("\r\n", "\n"));
    }

    public void ContainsEntry_PairSequenceWithManyKeys_PreviewsOnlyTheFirstTenKeys()
    {
        List<KeyValuePair<int, int>> pairs = [.. Enumerable.Range(0, 12).Select(static i => new KeyValuePair<int, int>(i, i))];

        Action action = () => Assert.ContainsEntry(100, 0, pairs);

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.

            key:      100
            expected: 0
            count:    12
            keys:     [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, ... (2 more)]

            Assert.ContainsEntry(100, 0, pairs)
            """.Replace("\r\n", "\n"));
    }

    public void ContainsEntry_PairSequenceAfterValueMismatch_StopsRenderingOtherKeys()
    {
        RenderCountingKey target = new("target");
        RenderCountingKey other = new("other");
        List<KeyValuePair<RenderCountingKey, int>> pairs = [new(target, 1), new(other, 2)];

        Action action = () => Assert.ContainsEntry(target, 5, pairs);

        action.Should().ThrowExactly<AssertFailedException>();
        other.RenderCount.Should().Be(0);
    }

    public void ContainsEntry_PairSequenceSingleMismatchOfDifferentRuntimeType_ReportsTypesAndSingleActual()
    {
        List<KeyValuePair<string, object>> pairs = [new("other", 0), new("count", 1L)];

        Action action = () => Assert.ContainsEntry("count", 1, pairs);

        AssertFailedException failure = action.Should().ThrowExactly<AssertFailedException>().Which;
        failure.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to associate the specified key with the expected value.

            key:           "count"
            expected:      1
            expected type: System.Int32
            actual:        1
            actual type:   System.Int64

            Assert.ContainsEntry("count", 1, pairs)
            """.Replace("\r\n", "\n"));
        failure.ActualText.Should().Be("1");
    }

    public void ContainsEntry_EmptyReadOnlyDictionary_DoesNotReadKeys()
    {
        Mock<IReadOnlyDictionary<string, int>> mock = new(MockBehavior.Strict);
        int unused = 0;
        mock.Setup(d => d.TryGetValue("b", out unused)).Returns(false);
        mock.SetupGet(d => d.Count).Returns(0);
        IReadOnlyDictionary<string, int> dictionary = mock.Object;

        Action action = () => Assert.ContainsEntry("b", 2, dictionary);

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.

            key:      "b"
            expected: 2
            count:    0

            Assert.ContainsEntry("b", 2, dictionary)
            """.Replace("\r\n", "\n"));
        mock.VerifyGet(d => d.Keys, Times.Never);
    }

    public void ContainsEntry_ReadOnlyDictionaryWithFewerKeysThanCount_RendersOnlyTheRemainder()
    {
        Mock<IReadOnlyDictionary<string, int>> mock = new(MockBehavior.Strict);
        int unused = 0;
        mock.Setup(d => d.TryGetValue("b", out unused)).Returns(false);
        mock.SetupGet(d => d.Count).Returns(2);
        mock.SetupGet(d => d.Keys).Returns([]);
        IReadOnlyDictionary<string, int> dictionary = mock.Object;

        Action action = () => Assert.ContainsEntry("b", 2, dictionary);

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected dictionary to contain the specified key.

            key:      "b"
            expected: 2
            count:    2
            keys:     [... (2 more)]

            Assert.ContainsEntry("b", 2, dictionary)
            """.Replace("\r\n", "\n"));
    }

    public void ContainsEntry_MissingCallerArgumentExpressions_UsePlaceholders()
    {
        Dictionary<string, int> dictionary = new() { ["a"] = 1 };

        Action missingKeyAndValue = () => Assert.ContainsEntry("a", 2, dictionary, message: null, keyExpression: string.Empty, expectedValueExpression: string.Empty, dictionaryExpression: "dictionary");
        Action missingDictionary = () => Assert.ContainsEntry("a", 2, dictionary, message: null, keyExpression: "key", expectedValueExpression: "value", dictionaryExpression: string.Empty);

        missingKeyAndValue.Should().ThrowExactly<AssertFailedException>().Which.Message.Should().EndWith("Assert.ContainsEntry(<key>, <expectedValue>, dictionary)");
        missingDictionary.Should().ThrowExactly<AssertFailedException>().Which.Message.Should().EndWith("Assert.ContainsEntry(key, value, <dictionary>)");
    }

    private sealed class RenderCountingKey(string name)
    {
        public int RenderCount { get; private set; }

        public override bool Equals(object? obj) => obj is RenderCountingKey other && other.ToStringWithoutCounting() == ToStringWithoutCounting();

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(name);

        public override string ToString()
        {
            RenderCount++;
            return name;
        }

        private string ToStringWithoutCounting() => name;
    }

    private sealed class MutableEntryPart
    {
        public int Number { get; set; }

        public override bool Equals(object? obj)
            => obj is MutableEntryPart other && Number == other.Number;

        public override int GetHashCode() => Number;

        public override string ToString() => Number.ToString(CultureInfo.InvariantCulture);
    }

    private sealed class CountingDictionary : Dictionary<string, int>, IDictionary<string, int>
    {
        public int TryGetValueCalls { get; private set; }

        public int IndexerCalls { get; private set; }

        int IDictionary<string, int>.this[string key]
        {
            get
            {
                IndexerCalls++;
                return this[key];
            }

            set => this[key] = value;
        }

        bool IDictionary<string, int>.TryGetValue(string key, out int value)
        {
            TryGetValueCalls++;
            return TryGetValue(key, out value);
        }
    }
}
