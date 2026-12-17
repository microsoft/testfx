# ContainsEntry: research and decisions

## Problem and contract

[#12935](https://github.com/microsoft/testfx/issues/12935) asks for an assertion that a
dictionary contains a key associated with an expected value. The maintainer's rule
for this request is that a new assertion is justified only when it produces a more
accurate failure message than the generic assertions users can already write.

MSTest 5 already supports `Assert.Contains(new KeyValuePair<TKey, TValue>(key, value), dictionary)`.
It honors the dictionary's key comparer, but it prints the same message for a missing
key and for a key with a different value, and it requires spelling out both generic
type arguments. `Assert.AreEqual(expected, dictionary[key])` throws
`KeyNotFoundException` instead of an assertion failure when the key is missing.
`Assert.That(() => dictionary[key] == expected)` uses `==`, which is reference
equality for `object` values.

The added contract is:

- `Assert.ContainsEntry<TKey, TValue>(key, expectedValue, IEnumerable<KeyValuePair<TKey, TValue>>? dictionary, message, ...)`
  with caller-argument expressions for all three arguments.
- An `IDictionary<TKey, TValue>` or `IReadOnlyDictionary<TKey, TValue>` is looked up once
  with `TryGetValue`, honoring the dictionary's key comparer and never using the indexer.
- Any other pair sequence is scanned once with `EqualityComparer<TKey>.Default`. The
  assertion passes when any pair with the key has the expected value, which supports
  repeated keys such as HTTP headers.
- Values compare with `EqualityComparer<TValue>.Default`.
- A missing key reports `key`, `expected`, `count`, and up to 10 previewed keys
  (`... (N more)` for the rest). If gathering dictionary keys or their count
  fails, the message identifies the preview failure without hiding the missing
  key. Cancellation still propagates.
- A wrong value reports `key`, `expected`, and `actual` (or `actual values` for repeated
  keys), plus `expected type`/`actual type` when a single actual value's runtime
  type differs. The repeated-value preview also caps at 10 entries. Built-in
  diagnostic rendering does not enumerate collection-valued keys or values.
- A null dictionary fails immediately with the standard parameter message, even
  inside `Assert.Scope`. Other failures aggregate in a scope, one failure per call.
- Lookup exceptions, such as `ArgumentNullException` for a null key in
  `Dictionary<TKey, TValue>`, propagate unchanged.

The target is `main`, MSTest 5.0. No backport is planned.

### Shipping consumers

| Boundary | Producer and consumer | Required observation |
| --- | --- | --- |
| Public API | `MSTest.TestFramework` package consumed by C# 12 projects | Implicit calls bind without casts or explicit type arguments; `Assert.Contains("k", "key", null)` keeps binding to the string overload. |
| Failure text | `AssertFailedException.Message`, `ExpectedText`, `ActualText` | Missing key and wrong value produce distinct summaries and evidence. |
| In-repo test helper | `TestAssertExtensions.ContainsDictionaryEntry` static extension used by MTP unit tests | Both package-backed and source-backed builds retain the test helper's failure and scope behavior without binding to the new public member. |

## Research and experiments

- **2026-12 (v5 check).** `Assert.Contains<T>(T, IEnumerable<T>)` exists on `rel/v5.0` and
  `main`. A probe against `MSTest.TestFramework 5.0.0-preview.26613.2` showed that the
  KeyValuePair form honors a case-insensitive comparer and accepts a present null value,
  but reports `expected: [key, wrong]` for both a missing key and a wrong value.
- **2026-12 (overload probe).** Adding `Assert.Contains(key, value, dictionary)` either
  silently rebinds `Assert.Contains("k", "key", null)` (where `null` is today the string
  overload's message) or makes it ambiguous (CS0121). A new name avoids both.
- **2026-12 (parameter type probe, C# 12).** Two overloads on `IDictionary<,>` and
  `IReadOnlyDictionary<,>` are ambiguous for `Dictionary`, `SortedDictionary`,
  `ConcurrentDictionary`, and `ReadOnlyDictionary`. `IDictionary<,>` alone rejects
  `IReadOnlyDictionary` variables; `IReadOnlyDictionary<,>` alone rejects `IDictionary`
  variables and `ExpandoObject`. `IEnumerable<KeyValuePair<,>>` compiles for all of them,
  including C# 7.3, `TestContext.Properties`, null and `int?` values, and an `int` literal
  against `Dictionary<string, long>`.
- **2026-12 (comparer overload probe).** Adding a value-comparer overload later makes
  `ContainsEntry(k, v, d, null)` ambiguous (CS0121), so none is added.
- **Prior art.** [#12367](https://github.com/microsoft/testfx/pull/12367) added a
  test-only `ContainsEntry` helper for MTP tests, which shows the same need in this repository.
- **2026-12 (implementation review).** Eager diagnostics could enumerate a lazy
  value after comparison, replacing the assertion failure with the iterator's
  exception. Repeated mismatches also retained and printed every value.
  The built-in renderer now avoids enumerating nested collections, and the
  scan counts all mismatches but retains only a bounded preview. Dictionary
  diagnostics query keys directly and report unavailable preview evidence.

### Multi-model reviews

Four independent design reviews (two before the reporter's reply, two tie-break reviews
afterward) were run with different models.

- All rejected a `Contains(key, value, dictionary)` overload and a comparer parameter.
- `ContainsKey`/`DoesNotContainKey` were dropped: `Assert.IsTrue(d.ContainsKey(k))` and
  `Assert.That` already report the key adequately, so they fail the message-accuracy rule.
- The reviewers split on non-dictionary sequences: one wanted to report duplicate keys
  as failures, the other wanted match-any-pair. Match-any-pair was chosen. It agrees with
  `Assert.Contains(KeyValuePair)`, never fails falsely on legitimately repeated keys, and
  enumerates once.
- The reviewers split on the missing-key preview: one excluded it, the other included a
  bounded preview. The bounded preview was chosen because it is the accuracy gain the
  rule asks for (it exposes casing or typo mismatches). It follows RFC 012's
  `... (N more)` truncation and uses non-enumerating rendering for keys.
- One reviewer wanted a null key translated into an assertion failure. Native lookup
  exceptions are preserved instead, matching the other reviews and `ContainsOnly`'s
  exception policy.

## Alternatives and decision

| Alternative | Outcome |
| --- | --- |
| Document the KeyValuePair form only | Rejected after the reporter's reply: verbose, and the message does not distinguish the failure cause. |
| `Assert.Contains(key, value, dictionary)` overload | Rejected: rebinds or breaks existing string-overload calls. |
| Separate `IDictionary`/`IReadOnlyDictionary` overloads | Rejected: ambiguous for every common dictionary type. |
| `ContainsKey`/`DoesNotContainKey` | Rejected: no message improvement over existing assertions. |
| Value-comparer overload | Rejected: future ambiguity with the message parameter; use `Assert.That` or a custom `Equals`. |
| **`ContainsEntry` on `IEnumerable<KeyValuePair<,>>`** | **Chosen.** |

## Validation and demonstration

- `.\build.cmd -projects src\MSTest\TestFramework\TestFramework.csproj`: 0 warnings, 0 errors.
- `AssertTests.ContainsEntry.cs` (12 tests) passes on net10.0, net11.0, and net48. The full
  TestFramework unit suite passes on net10.0 (1950 tests).
- Red phase: a compiling mutation that treated a missing `IDictionary` key as found made
  the three missing-key tests fail on their exact message assertion. Restoring the
  source made all 12 tests pass again.
- `AssertSourceCompatibilityTests` gains a `DictionaryEntryCalls` C# 12 call-shape method. After `.\build.cmd -pack`, the 8 `AssertSourceCompatibilityTests` pass against the packed `MSTest.TestFramework`.
- Review regression comparison: built the updated unit tests with
  `.\build.cmd -projects test\UnitTests\TestFramework.UnitTests\TestFramework.UnitTests.csproj -bl`,
  then ran the test executable with `--treenode-filter "/*/*/AssertTests/ContainsEntry_*"`.
  The reviewed implementation passed 15/15 on net48, net10.0, net11.0, and the
  Windows net10.0 target. The full net10.0 framework suite passed 1,953/1,953.
  Replacing only `MSTest.TestFramework.dll` in an isolated copy of the net10.0
  unit host with the DLL packed from `1985b7384009287eeb06e663cc5891a4eec95061`
  gave exit 2: 12 passed and the three new tests failed on unavailable
  preview evidence, the unbounded value list, and a lazy iterator exception.
- Source-backed helper binding: the Windows Bazel `//:platform_tests` run
  for `77b11473d1cfa4d50e7ebe1655343b414e7ed63b` called the new public
  method instead of the test-only extension, changing its expected failures.
  After the helper rename, `MutationTesting=true` with
  `.\build.cmd -projects test\UnitTests\Microsoft.Testing.Platform.UnitTests\Microsoft.Testing.Platform.UnitTests.csproj -bl`
  built successfully. The net10.0 host's framework DLL matched the source build;
  `--filter 'FullyQualifiedName~TestAssertExtensionsTests|FullyQualifiedName~ArgumentArityTests|FullyQualifiedName~FormatterUtilitiesTests'`
  passed 231 tests under method-level parallelism (exit 0).

- Iterator lifetime: capture bounded key and mismatch text before advancing or
  disposing the enumerator. Keeping the original objects until failure can
  show their final state instead of the entries compared. This requires
  formatting some candidates before knowing whether a later pair will match;
  dictionary lookups that pass still do not format diagnostic values.
- On the merged base `d5b8d440acf864572d3bd0d77e16bbe420163b66`, built the
  unchanged framework with `.\build.cmd -projects src\MSTest\TestFramework\TestFramework.csproj -bl`
  in an isolated worktree. The same net10.0 test host, with only its framework
  DLL swapped, ran `--treenode-filter '/*/*/AssertTests/ContainsEntry_MutableIterator*'`:
  both cases failed (exit 2), showing `[3, 3]` for values and `[2, 2]` for
  keys instead of `[1, 2]`. With the fix, both passed (exit 0). The full
  `ContainsEntry_*` filter passed 17 cases each on net10.0, net11.0,
  net10.0-windows, and net48.
- The merged base introduced two more calls to the test-only `ContainsEntry`
  extension. Both now use `ContainsDictionaryEntry`. The Extensions unit-test
  project built with `.\build.cmd -projects test\UnitTests\Microsoft.Testing.Extensions.UnitTests\Microsoft.Testing.Extensions.UnitTests.csproj -bl`;
  `--filter 'FullyQualifiedName~AppInsightsProviderTests'` passed 63 cases each
  on net10.0 and net11.0 (exit 0).

Example failure for a missing key:

```text
Assertion failed. Expected dictionary to contain the specified key.

key:      "b"
expected: 2
count:    2
keys:     ["a", "c"]

Assert.ContainsEntry("b", 2, dictionary)
```

## Open questions

- OneLoc owns the four new framework messages in 12 target locales. The
  localization baseline records those 48 unfinished targets explicitly
  until the translations land.

- An MSTest analyzer could suggest `ContainsEntry` for
  `Assert.AreEqual(value, dictionary[key])` and for the KeyValuePair form. This is not
  part of this change.
