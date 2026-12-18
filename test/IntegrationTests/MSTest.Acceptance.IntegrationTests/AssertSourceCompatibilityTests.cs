// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

using Microsoft.Testing.Platform.Acceptance.IntegrationTests;
using Microsoft.Testing.Platform.Acceptance.IntegrationTests.Helpers;

namespace MSTest.Acceptance.IntegrationTests;

/// <summary>
/// Compiles manually maintained consumer call shapes and requires every public <see cref="Assert"/> method family
/// to have a representative scenario. This complements binary API compatibility tooling with source coverage.
/// </summary>
[TestClass]
public sealed class AssertSourceCompatibilityTests : AcceptanceTestBase<NopAssetFixture>
{
    private const string AssetName = "AssertSourceCompatibility consumer";

    private const string TaskConsumerSource = """
        #file IsNotNullTaskConsumer.csproj
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>$TargetFrameworks$</TargetFramework>
            <OutputType>Exe</OutputType>
            <ImplicitUsings>disable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
            <LangVersion>12.0</LangVersion>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
          </ItemGroup>
        </Project>

        #file Program.cs
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using Microsoft.VisualStudio.TestTools.UnitTesting;

        internal static class Program
        {
            private static async Task Main()
            {
                using CancellationTokenSource shutdown = new();
                TaskCompletionSource<int> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using CancellationTokenRegistration registration = shutdown.Token.Register(() => completion.SetResult(42));
                int messageEvaluations = 0;

                Task? task = GetTask();
                Assert.IsNotNull(task);
                Assert.IsFalse(task.IsCompleted);
                task = GetTask();
                Assert.IsNotNull(task, "pending task");
                Assert.IsFalse(task.IsCompleted);
                task = GetTask();
                Assert.IsNotNull(task, $"pending task {GetMessage()}");
                Assert.IsFalse(task.IsCompleted);

                Task<int>? resultTask = GetResultTask();
                Assert.IsNotNull(resultTask);
                Assert.IsFalse(resultTask.IsCompleted);
                resultTask = GetResultTask();
                Assert.IsNotNull(resultTask, "pending task");
                Assert.IsFalse(resultTask.IsCompleted);
                resultTask = GetResultTask();
                Assert.IsNotNull(resultTask, $"pending task {GetMessage()}");
                Assert.IsFalse(resultTask.IsCompleted);

                Assert.AreEqual(0, messageEvaluations);
                Assert.IsFalse(shutdown.IsCancellationRequested);
                shutdown.Cancel();
                await task;
                Assert.AreEqual(42, await resultTask);

                Task? missingTask = null;
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.IsNotNull(missingTask));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.IsNotNull(missingTask, "missing task"));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.IsNotNull(missingTask, $"missing task {GetMessage()}"));
                Assert.AreEqual(1, messageEvaluations);

                Console.WriteLine(typeof(Assert).Assembly.Location);
                Console.WriteLine("IsNotNull Task consumer passed.");

                Task? GetTask() => completion.Task;

                Task<int>? GetResultTask() => completion.Task;

                string GetMessage()
                {
                    messageEvaluations++;
                    return "message";
                }
            }
        }
        """;

    private const string ConsumerSource = """
        #file AssertSourceCompatibility.csproj
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>$TargetFrameworks$</TargetFramework>
            <OutputType>Library</OutputType>
            <ImplicitUsings>disable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
            <!-- C# 12 remains a supported consumer language version. Later compilers can change
                 overload resolution, so using the SDK default would not preserve this regression test. -->
            <LangVersion>12.0</LangVersion>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
          </ItemGroup>
        </Project>

        #file AssertCallShapes.cs
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using System.Globalization;
        using System.Linq;
        using System.Text.RegularExpressions;
        using System.Threading.Tasks;
        using Microsoft.VisualStudio.TestTools.UnitTesting;

        namespace AssertSourceCompatibility;

        // This code is compiled but never executed. Except for ExplicitGenericArrayCalls, keep the calls
        // implicit: casts or explicit type arguments would hide the overload-resolution regressions this
        // asset is intended to catch.
        internal static class AssertCallShapes
        {
            internal static void ArrayAndEnumerableCalls(
                int[] values,
                int[] other,
                object?[] objects,
                IEqualityComparer<int> comparer)
            {
                Func<int, bool> predicate = value => value > 0;

                Assert.AreAllDistinct(values);
                Assert.AreAllDistinct(values, comparer);
                Assert.AreAllNotNull(objects);
                Assert.AreAllOfType<int>(values);
                Assert.AreAllOfType(typeof(int), values);

                Assert.AreEquivalent(values, other);
                Assert.AreEquivalent(values, other, true);
                Assert.AreNotEquivalent(values, other);
                Assert.AreNotEquivalent(values, other, true);

                Assert.AreSequenceEqual(values, other);
                Assert.AreSequenceEqual(values, other, comparer);
                Assert.AreSequenceEqual(values, other, SequenceOrder.InAnyOrder);
                Assert.AreSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(values, other);
                Assert.AreNotSequenceEqual(values, other, comparer);
                Assert.AreNotSequenceEqual(values, other, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);

                Assert.Contains(1, values);
                Assert.Contains(1, values, comparer);
                Assert.Contains(predicate, values);
                Assert.ContainsOnly(predicate, values);
                Assert.ContainsOnly(predicate, values, "all positive");
                Assert.DoesNotContain(1, values);
                Assert.DoesNotContain(1, values, comparer);
                Assert.DoesNotContain(predicate, values);

                Assert.ContainsAll(values, other);
                Assert.ContainsAll(values, other, comparer);
                Assert.DoesNotContainAll(values, other);
                Assert.DoesNotContainAll(values, other, comparer);
                _ = Assert.ContainsSingle(values);
                _ = Assert.ContainsSingle(predicate, values);
                Assert.HasCount(1, values);
                Assert.IsEmpty(values);
                Assert.IsNotEmpty(values);
            }

            internal static void QueryableEnumerableAndArrayCalls(
                IQueryable<int> query,
                IEnumerable<int> enumerable,
                int[] values)
            {
                Assert.HasCount(1, query);
                Assert.HasCount(1, query, "query count");
                Assert.HasCount(1, query, $"query count {query.ElementType}");
                Assert.IsEmpty(query);
                Assert.IsEmpty(query, $"query empty {query.ElementType}");
                Assert.IsNotEmpty(query);
                Assert.IsNotEmpty(query, $"query not empty {query.ElementType}");

                Assert.HasCount(1, enumerable);
                Assert.HasCount(1, enumerable, $"enumerable count {enumerable.GetType()}");
                Assert.IsEmpty(enumerable);
                Assert.IsEmpty(enumerable, $"enumerable empty {enumerable.GetType()}");
                Assert.IsNotEmpty(enumerable);
                Assert.IsNotEmpty(enumerable, $"enumerable not empty {enumerable.GetType()}");

                Assert.HasCount<int>(1, (IEnumerable<int>)null!);
                Assert.IsEmpty<int>((IEnumerable<int>)null!);
                Assert.IsNotEmpty<int>((IEnumerable<int>)null!);

                Assert.HasCount(1, values);
                Assert.HasCount(1, values, $"array count {values.Length}");
                Assert.IsEmpty(values);
                Assert.IsEmpty(values, $"array empty {values.Length}");
                Assert.IsNotEmpty(values);
                Assert.IsNotEmpty(values, $"array not empty {values.Length}");
            }

            internal static void DictionaryEntryCalls(
                Dictionary<string, long> dictionary,
                IDictionary<string, int> mutable,
                IReadOnlyDictionary<string, int?> readOnly,
                Dictionary<string, object?> properties,
                List<KeyValuePair<string, string>> pairs)
            {
                Assert.ContainsEntry("key", 1, dictionary);
                Assert.ContainsEntry("key", 1, mutable, "entry");
                Assert.ContainsEntry("key", null, readOnly);
                Assert.ContainsEntry("key", "value", properties, $"entry {properties.Count}");
                Assert.ContainsEntry("Accept", "text/html", pairs);
            }

            // General constrained collection forwarders have additional generic parameters, so explicit
            // one-type-argument calls require the exact-array overloads to remain source compatible.
            internal static void ExplicitGenericArrayCalls(
                int[] values,
                int[] other,
                IEqualityComparer<int> comparer)
            {
                Func<int, bool> predicate = value => value > 0;

                Assert.AreAllDistinct<int>(values);
                Assert.AreAllDistinct<int>(values, comparer);
                Assert.AreAllNotNull<int>(values);
                Assert.AreSequenceEqual<int>(values, other);
                Assert.AreSequenceEqual<int>(values, other, SequenceOrder.InAnyOrder);
                Assert.AreSequenceEqual<int>(values, other, comparer);
                Assert.AreSequenceEqual<int>(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual<int>(values, other);
                Assert.AreNotSequenceEqual<int>(values, other, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual<int>(values, other, comparer);
                Assert.AreNotSequenceEqual<int>(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.Contains<int>(1, values);
                Assert.Contains<int>(1, values, comparer);
                Assert.Contains<int>(predicate, values);
                Assert.ContainsOnly<int>(predicate, values);
                Assert.ContainsOnly<int>(predicate, values, message: "all positive");
                Assert.DoesNotContain<int>(1, values);
                Assert.DoesNotContain<int>(1, values, comparer);
                Assert.DoesNotContain<int>(predicate, values);
                Assert.ContainsAll<int>(values, other);
                Assert.ContainsAll<int>(values, other, comparer);
                Assert.DoesNotContainAll<int>(values, other);
                Assert.DoesNotContainAll<int>(values, other, comparer);
                _ = Assert.ContainsSingle<int>(values);
                _ = Assert.ContainsSingle<int>(predicate, values);
                Assert.HasCount<int>(1, values);
                Assert.IsEmpty<int>(values);
                Assert.IsNotEmpty<int>(values);
                _ = Assert.ContainsSingle<int>(values, $"contains single {values.Length}");
                Assert.HasCount<int>(1, values, $"has count {values.Length}");
                Assert.IsEmpty<int>(values, $"is empty {values.Length}");
                Assert.IsNotEmpty<int>(values, $"is not empty {values.Length}");

                Assert.AreAllDistinct<int>(default!);
                Assert.AreAllDistinct<int>(default!, comparer);
                Assert.AreAllNotNull<int>(default!);
                Assert.AreSequenceEqual<int>(default!, default!);
                Assert.AreSequenceEqual<int>(default!, default!, SequenceOrder.InAnyOrder);
                Assert.AreSequenceEqual<int>(default!, default!, comparer);
                Assert.AreSequenceEqual<int>(default!, default!, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual<int>(default!, default!);
                Assert.AreNotSequenceEqual<int>(default!, default!, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual<int>(default!, default!, comparer);
                Assert.AreNotSequenceEqual<int>(default!, default!, comparer, SequenceOrder.InAnyOrder);
                Assert.Contains<int>(1, default!);
                Assert.Contains<int>(1, default!, comparer);
                Assert.Contains<int>(predicate, default!);
                Assert.ContainsOnly<int>(predicate, default!);
                Assert.DoesNotContain<int>(1, default!);
                Assert.DoesNotContain<int>(1, default!, comparer);
                Assert.DoesNotContain<int>(predicate, default!);
                Assert.ContainsAll<int>(default!, default!);
                Assert.ContainsAll<int>(default!, default!, comparer);
                Assert.DoesNotContainAll<int>(default!, default!);
                Assert.DoesNotContainAll<int>(default!, default!, comparer);
                _ = Assert.ContainsSingle<int>(default!);
                _ = Assert.ContainsSingle<int>(predicate, default!);
                Assert.HasCount<int>(1, (IEnumerable<int>)default!);
                Assert.IsEmpty<int>((IEnumerable<int>)default!);
                Assert.IsNotEmpty<int>((IEnumerable<int>)default!);
            }

            internal static void GenericEnumerableCalls(
                IEnumerable<int> values,
                IEnumerable<int> other,
                IEqualityComparer<int> comparer)
            {
                Func<int, bool> predicate = value => value > 0;

                Assert.AreAllDistinct(values);
                Assert.AreAllDistinct(values, comparer);
                Assert.AreAllNotNull(values);
                Assert.AreAllOfType<int>(values);
                Assert.AreAllOfType(typeof(int), values);
                Assert.AreSequenceEqual(values, other);
                Assert.AreSequenceEqual(values, other, comparer);
                Assert.AreSequenceEqual(values, other, SequenceOrder.InAnyOrder);
                Assert.AreSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(values, other);
                Assert.AreNotSequenceEqual(values, other, comparer);
                Assert.AreNotSequenceEqual(values, other, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.Contains(1, values);
                Assert.Contains(1, values, comparer);
                Assert.Contains(predicate, values);
                Assert.ContainsOnly(predicate, values);
                Assert.ContainsOnly(predicate, values, "all positive");
                Assert.DoesNotContain(1, values);
                Assert.DoesNotContain(1, values, comparer);
                Assert.DoesNotContain(predicate, values);
                Assert.ContainsAll(values, other);
                Assert.ContainsAll(values, other, comparer);
                Assert.DoesNotContainAll(values, other);
                Assert.DoesNotContainAll(values, other, comparer);
                _ = Assert.ContainsSingle(values);
                _ = Assert.ContainsSingle(predicate, values);
                Assert.HasCount(1, values);
                Assert.IsEmpty(values);
                Assert.IsNotEmpty(values);
            }

            internal static void NonNullableReferenceCollectionCalls(
                List<string> list,
                HashSet<string> set,
                string[] array,
                IEnumerable<string> enumerable,
                IEqualityComparer<string> comparer)
            {
                Func<string, bool> predicate = value => value.Length > 0;

                Assert.ContainsOnly(predicate, list);
                Assert.ContainsOnly(predicate, set);
                Assert.ContainsOnly(predicate, array);
                Assert.ContainsOnly(predicate, enumerable);
                Assert.Contains("Name", list);
                Assert.DoesNotContain("Missing", list);
                Assert.Contains("Name", list, comparer);
                Assert.DoesNotContain("Missing", list, comparer);
                Assert.Contains("Name", set, comparer);
                Assert.DoesNotContain("Missing", set, comparer);
                Assert.Contains("Name", array, comparer);
                Assert.DoesNotContain("Missing", array, comparer);
                Assert.Contains("Name", enumerable, comparer);
                Assert.DoesNotContain("Missing", enumerable, comparer);
            }

            internal static void NullableReferenceCollectionCalls(
                List<string?> list,
                HashSet<string?> set,
                string?[] array,
                IEnumerable<string?> enumerable,
                ICollection<string?> collection,
                IReadOnlyCollection<string?> readOnlyCollection,
                ArraySegment<string?> segment,
                ImmutableArray<string?> immutableArray,
                DualConvertibleEnumerable<string?> dualConvertible,
                IEqualityComparer<string?> comparer)
            {
                string? nullValue = null;
                Func<string?, bool> predicate = value => value is null;

                Assert.ContainsOnly(predicate, list);
                Assert.ContainsOnly(predicate, set);
                Assert.ContainsOnly(predicate, array);
                Assert.ContainsOnly(predicate, enumerable);
                Assert.ContainsOnly(predicate, collection);
                Assert.ContainsOnly(predicate, readOnlyCollection);
                Assert.ContainsOnly(predicate, segment);
                Assert.ContainsOnly(predicate, immutableArray);
                Assert.ContainsOnly(predicate, dualConvertible);
                Assert.Contains("Name", list);
                Assert.DoesNotContain("Missing", list);
                Assert.Contains(nullValue, list);
                Assert.DoesNotContain(nullValue, list);
                Assert.Contains("Name", list, comparer);
                Assert.DoesNotContain("Missing", list, comparer);
                Assert.Contains("NAME", list, StringComparer.OrdinalIgnoreCase);
                Assert.DoesNotContain("Missing", list, StringComparer.OrdinalIgnoreCase);
                Assert.Contains(predicate, list);
                Assert.DoesNotContain(predicate, list);

                Assert.Contains("Name", set);
                Assert.DoesNotContain("Missing", set);
                Assert.Contains(nullValue, set);
                Assert.DoesNotContain(nullValue, set);
                Assert.Contains("Name", set, comparer);
                Assert.DoesNotContain("Missing", set, comparer);
                Assert.Contains(predicate, set);
                Assert.DoesNotContain(predicate, set);

                Assert.Contains("Name", array);
                Assert.DoesNotContain("Missing", array);
                Assert.Contains(nullValue, array);
                Assert.DoesNotContain(nullValue, array);
                Assert.Contains("Name", array, comparer);
                Assert.DoesNotContain("Missing", array, comparer);
                Assert.Contains(predicate, array);
                Assert.DoesNotContain(predicate, array);

                Assert.Contains("Name", enumerable);
                Assert.DoesNotContain("Missing", enumerable);
                Assert.Contains(nullValue, enumerable);
                Assert.DoesNotContain(nullValue, enumerable);
                Assert.Contains("Name", enumerable, comparer);
                Assert.DoesNotContain("Missing", enumerable, comparer);
                Assert.Contains(predicate, enumerable);
                Assert.DoesNotContain(predicate, enumerable);

                Assert.Contains("Name", collection);
                Assert.DoesNotContain("Missing", collection);
                Assert.Contains(nullValue, collection);
                Assert.DoesNotContain(nullValue, collection);
                Assert.Contains("Name", readOnlyCollection);
                Assert.DoesNotContain("Missing", readOnlyCollection);
                Assert.Contains(nullValue, readOnlyCollection);
                Assert.DoesNotContain(nullValue, readOnlyCollection);

                Assert.Contains("Name", segment);
                Assert.DoesNotContain("Missing", segment);
                Assert.Contains(nullValue, segment);
                Assert.DoesNotContain(nullValue, segment);
                Assert.Contains("Name", immutableArray);
                Assert.DoesNotContain("Missing", immutableArray);
                Assert.Contains(nullValue, immutableArray);
                Assert.DoesNotContain(nullValue, immutableArray);

                Assert.Contains("Name", dualConvertible);
                Assert.DoesNotContain("Missing", dualConvertible);
                Assert.Contains(nullValue, dualConvertible);
                Assert.DoesNotContain(nullValue, dualConvertible);
                Assert.Contains("Name", dualConvertible, comparer);
                Assert.DoesNotContain("Missing", dualConvertible, comparer);
                Assert.Contains(predicate, dualConvertible);
                Assert.DoesNotContain(predicate, dualConvertible);

                Assert.AreAllDistinct(list, comparer);
                Assert.AreSequenceEqual(list, set, comparer);
                Assert.AreSequenceEqual(list, array, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(list, set, comparer);
                Assert.AreNotSequenceEqual(list, array, comparer, SequenceOrder.InAnyOrder);
                Assert.ContainsAll(list, set);
                Assert.ContainsAll(list, set, comparer);
                Assert.DoesNotContainAll(list, set);
                Assert.DoesNotContainAll(list, set, comparer);
                _ = Assert.ContainsSingle(predicate, list);
                Assert.HasCount(1, list);
                Assert.IsEmpty(list);
                Assert.IsNotEmpty(list);
            }

            internal static void NullableValueCollectionCalls(
                List<int?> list,
                HashSet<int?> set,
                int?[] array,
                IEnumerable<int?> enumerable)
            {
                int? nullValue = null;
                Func<int?, bool> predicate = value => value.HasValue;

                Assert.ContainsOnly(predicate, list);
                Assert.ContainsOnly(predicate, set);
                Assert.ContainsOnly(predicate, array);
                Assert.ContainsOnly(predicate, enumerable);
                Assert.Contains(1, list);
                Assert.DoesNotContain(0, list);
                Assert.Contains(nullValue, list);
                Assert.DoesNotContain(nullValue, list);
                Assert.Contains(1, set);
                Assert.DoesNotContain(0, set);
                Assert.Contains(nullValue, set);
                Assert.DoesNotContain(nullValue, set);
                Assert.Contains(1, array);
                Assert.DoesNotContain(0, array);
                Assert.Contains(nullValue, array);
                Assert.DoesNotContain(nullValue, array);
                Assert.Contains(1, enumerable);
                Assert.DoesNotContain(0, enumerable);
                Assert.Contains(nullValue, enumerable);
                Assert.DoesNotContain(nullValue, enumerable);
            }

            internal static void StringCharacterCollectionCalls(
                string values,
                string other,
                IEqualityComparer<char> comparer)
            {
                Func<char, bool> predicate = value => value == 'a';

                Assert.AreAllDistinct(values, comparer);
                Assert.AreSequenceEqual(values, other, comparer);
                Assert.AreSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(values, other, comparer);
                Assert.AreNotSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.Contains('a', values);
                Assert.Contains('a', values, comparer);
                Assert.Contains(predicate, values);
                Assert.ContainsOnly(predicate, values);
                Assert.DoesNotContain('z', values);
                Assert.DoesNotContain('z', values, comparer);
                Assert.DoesNotContain(predicate, values);
                Assert.ContainsAll(values, other, comparer);
                Assert.DoesNotContainAll(values, other, comparer);
                _ = Assert.ContainsSingle(predicate, values);
            }

            internal static void ArraySegmentCalls(
                ArraySegment<int> values,
                ArraySegment<int> other,
                IEqualityComparer<int> comparer)
            {
                Func<int, bool> predicate = value => value > 0;

                Assert.AreAllDistinct(values, comparer);
                Assert.AreSequenceEqual(values, other, comparer);
                Assert.AreSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(values, other, comparer);
                Assert.AreNotSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.Contains(1, values);
                Assert.Contains(1, values, comparer);
                Assert.Contains(predicate, values);
                Assert.ContainsOnly(predicate, values);
                Assert.DoesNotContain(0, values);
                Assert.DoesNotContain(0, values, comparer);
                Assert.DoesNotContain(predicate, values);
                Assert.ContainsAll(values, other, comparer);
                Assert.DoesNotContainAll(values, other, comparer);
                _ = Assert.ContainsSingle(predicate, values);
            }

            internal static void ImmutableArrayCalls(
                ImmutableArray<int> values,
                ImmutableArray<int> other,
                IEqualityComparer<int> comparer)
            {
                Func<int, bool> predicate = value => value > 0;

                Assert.AreAllDistinct(values, comparer);
                Assert.AreSequenceEqual(values, other, comparer);
                Assert.AreSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(values, other, comparer);
                Assert.AreNotSequenceEqual(values, other, comparer, SequenceOrder.InAnyOrder);
                Assert.Contains(1, values);
                Assert.Contains(1, values, comparer);
                Assert.Contains(predicate, values);
                Assert.ContainsOnly(predicate, values);
                Assert.DoesNotContain(0, values);
                Assert.DoesNotContain(0, values, comparer);
                Assert.DoesNotContain(predicate, values);
                Assert.ContainsAll(values, other, comparer);
                Assert.DoesNotContainAll(values, other, comparer);
                _ = Assert.ContainsSingle(predicate, values);
            }

            internal static void CollectionExpressionCalls(IEqualityComparer<int> comparer)
            {
                Func<int, bool> predicate = value => value > 0;

                Assert.AreAllDistinct([1, 2, 3], comparer);
                Assert.AreSequenceEqual([1, 2], [1, 2], comparer);
                Assert.AreSequenceEqual([1, 2], [2, 1], comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual([1, 2], [1, 3], comparer);
                Assert.AreNotSequenceEqual([1, 2], [2, 1], comparer, SequenceOrder.InAnyOrder);
                Assert.Contains(1, [1, 2, 3]);
                Assert.Contains(1, [1, 2, 3], comparer);
                Assert.Contains(predicate, [1, 2, 3]);
                Assert.ContainsOnly(predicate, [1, 2, 3]);
                Assert.DoesNotContain(0, [1, 2, 3]);
                Assert.DoesNotContain(0, [1, 2, 3], comparer);
                Assert.DoesNotContain(predicate, [1, 2, 3]);
                Assert.ContainsAll([1, 2], [1, 2, 3], comparer);
                Assert.DoesNotContainAll([0, 1], [1, 2, 3], comparer);
                _ = Assert.ContainsSingle(predicate, [1]);
            }

            internal static void CustomDualConvertibleCollectionCalls(
                DualConvertibleEnumerable<int> values,
                DualConvertibleEnumerable<int> other,
                ArraySegment<int> segment,
                IEqualityComparer<int> comparer)
            {
                Func<int, bool> predicate = value => value > 0;

                Assert.AreAllDistinct(values, comparer);
                Assert.AreSequenceEqual(values, other, comparer);
                Assert.AreSequenceEqual(values, segment, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(segment, values, comparer);
                Assert.AreNotSequenceEqual(values, segment, comparer, SequenceOrder.InAnyOrder);
                Assert.Contains(1, values);
                Assert.Contains(1, values, comparer);
                Assert.Contains(predicate, values);
                Assert.ContainsOnly(predicate, values);
                Assert.DoesNotContain(0, values);
                Assert.DoesNotContain(0, values, comparer);
                Assert.DoesNotContain(predicate, values);
                Assert.ContainsAll(values, segment, comparer);
                Assert.DoesNotContainAll(segment, values, comparer);
                _ = Assert.ContainsSingle(predicate, values);
            }

            internal static void NonGenericEnumerableCalls(
                IEnumerable values,
                IEnumerable other,
                IEqualityComparer comparer)
            {
                Assert.AreAllDistinct(values);
                Assert.AreAllDistinct(values, comparer);
                Assert.AreAllNotNull(values);
                Assert.AreAllOfType(typeof(int), values);
                Assert.AreAllOfType<int>(values);
                Assert.AreSequenceEqual(values, other);
                Assert.AreSequenceEqual(values, other, comparer);
                Assert.AreNotSequenceEqual(values, other);
                Assert.AreNotSequenceEqual(values, other, comparer);
                Assert.Contains(1, values);
                Assert.Contains(1, values, comparer);
                Assert.Contains((object? value) => value is int, values);
                Assert.ContainsOnly((object? value) => value is int, values);
                Assert.ContainsOnly((object? value) => value is int, values, message: "all integers");
                Assert.DoesNotContain(1, values);
                Assert.DoesNotContain(1, values, comparer);
                Assert.DoesNotContain((object? value) => value is string, values);
                Assert.ContainsAll(values, other);
                Assert.ContainsAll(values, other, comparer);
                Assert.DoesNotContainAll(values, other);
                Assert.DoesNotContainAll(values, other, comparer);
                _ = Assert.ContainsSingle(values);
                _ = Assert.ContainsSingle((object? value) => value is int, values);
                Assert.HasCount(1, values);
                Assert.IsEmpty(values);
                Assert.IsNotEmpty(values);
            }

            internal static void SpanAndMemoryCalls(
                Span<int> span,
                ReadOnlySpan<int> readOnlySpan,
                Memory<int> memory,
                ReadOnlyMemory<int> readOnlyMemory,
                IEqualityComparer<int> comparer)
            {
                Assert.AreAllDistinct(span);
                Assert.AreAllDistinct(readOnlySpan);
                Assert.AreAllDistinct(memory);
                Assert.AreAllDistinct(readOnlyMemory, comparer);
                Assert.AreAllNotNull(span);
                Assert.AreAllNotNull(readOnlySpan);
                Assert.AreAllNotNull(memory);
                Assert.AreAllNotNull(readOnlyMemory);
                Assert.AreAllOfType<int, int>(span);
                Assert.AreAllOfType<int, int>(readOnlySpan);
                Assert.AreAllOfType<int, int>(memory);
                Assert.AreAllOfType(typeof(int), readOnlyMemory);

                Assert.AreEquivalent(span, span);
                Assert.AreEquivalent(readOnlySpan, readOnlySpan, true);
                Assert.AreEquivalent(memory, memory);
                Assert.AreEquivalent(readOnlyMemory, readOnlyMemory, true);
                Assert.AreNotEquivalent(span, span);
                Assert.AreNotEquivalent(readOnlySpan, readOnlySpan, true);
                Assert.AreNotEquivalent(memory, memory);
                Assert.AreNotEquivalent(readOnlyMemory, readOnlyMemory, true);

                Assert.AreSequenceEqual(span, span);
                Assert.AreSequenceEqual(readOnlySpan, readOnlySpan, comparer);
                Assert.AreSequenceEqual(memory, memory, SequenceOrder.InAnyOrder);
                Assert.AreSequenceEqual(readOnlyMemory, readOnlyMemory, comparer, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(span, span);
                Assert.AreNotSequenceEqual(readOnlySpan, readOnlySpan, comparer);
                Assert.AreNotSequenceEqual(memory, memory, SequenceOrder.InAnyOrder);
                Assert.AreNotSequenceEqual(readOnlyMemory, readOnlyMemory, comparer, SequenceOrder.InAnyOrder);

                Assert.Contains(1, span);
                Assert.Contains(1, span, comparer);
                Assert.Contains((int value) => value > 0, span);
                Assert.ContainsOnly((int value) => value > 0, span);
                Assert.Contains(1, readOnlySpan);
                Assert.Contains(1, readOnlySpan, comparer);
                Assert.Contains((int value) => value > 0, readOnlySpan);
                Assert.ContainsOnly((int value) => value > 0, readOnlySpan);
                Assert.Contains(1, memory);
                Assert.Contains(1, memory, comparer);
                Assert.Contains((int value) => value > 0, memory);
                Assert.ContainsOnly((int value) => value > 0, memory);
                Assert.Contains(1, readOnlyMemory);
                Assert.Contains(1, readOnlyMemory, comparer);
                Assert.Contains((int value) => value > 0, readOnlyMemory);
                Assert.ContainsOnly((int value) => value > 0, readOnlyMemory);
                Assert.DoesNotContain(1, span);
                Assert.DoesNotContain(1, span, comparer);
                Assert.DoesNotContain((int value) => value < 0, span);
                Assert.DoesNotContain(1, readOnlySpan);
                Assert.DoesNotContain(1, readOnlySpan, comparer);
                Assert.DoesNotContain((int value) => value < 0, readOnlySpan);
                Assert.DoesNotContain(1, memory);
                Assert.DoesNotContain(1, memory, comparer);
                Assert.DoesNotContain((int value) => value < 0, memory);
                Assert.DoesNotContain(1, readOnlyMemory);
                Assert.DoesNotContain(1, readOnlyMemory, comparer);
                Assert.DoesNotContain((int value) => value < 0, readOnlyMemory);

                Assert.ContainsAll(span, span);
                Assert.ContainsAll(span, span, comparer);
                Assert.ContainsAll(readOnlySpan, readOnlySpan);
                Assert.ContainsAll(readOnlySpan, readOnlySpan, comparer);
                Assert.ContainsAll(memory, memory);
                Assert.ContainsAll(memory, memory, comparer);
                Assert.ContainsAll(readOnlyMemory, readOnlyMemory);
                Assert.ContainsAll(readOnlyMemory, readOnlyMemory, comparer);
                Assert.DoesNotContainAll(span, span);
                Assert.DoesNotContainAll(span, span, comparer);
                Assert.DoesNotContainAll(readOnlySpan, readOnlySpan);
                Assert.DoesNotContainAll(readOnlySpan, readOnlySpan, comparer);
                Assert.DoesNotContainAll(memory, memory);
                Assert.DoesNotContainAll(memory, memory, comparer);
                Assert.DoesNotContainAll(readOnlyMemory, readOnlyMemory);
                Assert.DoesNotContainAll(readOnlyMemory, readOnlyMemory, comparer);

                _ = Assert.ContainsSingle(span);
                _ = Assert.ContainsSingle((int value) => value > 0, readOnlySpan);
                _ = Assert.ContainsSingle(memory);
                _ = Assert.ContainsSingle((int value) => value > 0, readOnlyMemory);
                Assert.HasCount(1, span);
                Assert.HasCount(1, readOnlySpan);
                Assert.HasCount(1, memory);
                Assert.HasCount(1, readOnlyMemory);
                Assert.IsEmpty(span);
                Assert.IsEmpty(readOnlySpan);
                Assert.IsEmpty(memory);
                Assert.IsEmpty(readOnlyMemory);
                Assert.IsNotEmpty(span);
                Assert.IsNotEmpty(readOnlySpan);
                Assert.IsNotEmpty(memory);
                Assert.IsNotEmpty(readOnlyMemory);
            }

            internal static void ScalarAndStringCalls(object? value, object? other)
            {
                Assert.AreEqual(1, 1);
                Assert.AreEqual(1, 1, EqualityComparer<int>.Default);
                Assert.AreEqual(1m, 1m, 0.1m);
                Assert.AreEqual(1d, 1d, 0.1d);
                Assert.AreEqual(1f, 1f, 0.1f);
                Assert.AreEqual(1L, 1L, 1L);
                Assert.AreEqual("a", "A", true);
                Assert.AreEqual("a", "A", true, CultureInfo.InvariantCulture);
                Assert.AreNotEqual(1, 2);
                Assert.AreNotEqual(1, 2, EqualityComparer<int>.Default);
                Assert.AreNotEqual(1m, 2m, 0.1m);
                Assert.AreNotEqual(1d, 2d, 0.1d);
                Assert.AreNotEqual(1f, 2f, 0.1f);
                Assert.AreNotEqual(1L, 2L, 1L);
                Assert.AreNotEqual("a", "b", true);
                Assert.AreNotEqual("a", "b", true, CultureInfo.InvariantCulture);
                Assert.AreSame(value, other);
                Assert.AreNotSame(value, other);

                Assert.IsTrue(true);
                Assert.IsFalse(false);
                Assert.IsNull(value);
                Assert.IsNotNull(value);
                _ = Assert.IsInstanceOfType<string>(value);
                Assert.IsInstanceOfType(value, typeof(string));
                Assert.IsNotInstanceOfType<string>(value);
                Assert.IsNotInstanceOfType(value, typeof(string));
                _ = Assert.IsExactInstanceOfType<string>(value);
                Assert.IsExactInstanceOfType(value, typeof(string));
                Assert.IsNotExactInstanceOfType<string>(value);
                Assert.IsNotExactInstanceOfType(value, typeof(string));

                Assert.IsGreaterThan(0, 1);
                Assert.IsGreaterThanOrEqualTo(1, 1);
                Assert.IsLessThan(2, 1);
                Assert.IsLessThanOrEqualTo(1, 1);
                Assert.IsInRange(0, 2, 1);
                Assert.IsPositive(1);
                Assert.IsNegative(-1);

                Assert.Contains("b", "abc");
                Assert.Contains("B", "abc", StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("z", "abc");
                Assert.DoesNotContain("Z", "abc", StringComparison.OrdinalIgnoreCase);
                Assert.StartsWith("a", "abc");
                Assert.StartsWith("A", "abc", StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotStartWith("z", "abc");
                Assert.DoesNotStartWith("Z", "abc", StringComparison.OrdinalIgnoreCase);
                Assert.EndsWith("c", "abc");
                Assert.EndsWith("C", "abc", StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotEndWith("z", "abc");
                Assert.DoesNotEndWith("Z", "abc", StringComparison.OrdinalIgnoreCase);
                Assert.MatchesRegex("a.c", "abc");
                Assert.MatchesRegex(new Regex("a.c"), "abc");
                Assert.DoesNotMatchRegex("z", "abc");
                Assert.DoesNotMatchRegex(new Regex("z"), "abc");
            }

            internal static void NullableStringContainsCalls()
            {
                string? substring = GetNullable("b");
                string? value = GetNullable("abc");
                Assert.Contains(substring, value);
                _ = substring.Length;
                _ = value.Length;

                substring = GetNullable("B");
                value = GetNullable("abc");
                Assert.Contains(substring, value, StringComparison.OrdinalIgnoreCase, message: "contains");
                _ = substring.Length;
                _ = value.Length;

                substring = GetNullable("z");
                value = GetNullable("abc");
                Assert.DoesNotContain(substring, value);
                _ = substring.Length;
                _ = value.Length;

                substring = GetNullable("Z");
                value = GetNullable("abc");
                Assert.DoesNotContain(substring, value, StringComparison.OrdinalIgnoreCase, message: "does not contain");
                _ = substring.Length;
                _ = value.Length;
            }

            internal static void NullableCollectionContainsCalls()
            {
                IEqualityComparer<int> comparer = EqualityComparer<int>.Default;
                Func<int, bool> predicate = item => item > 0;
                IEnumerable<int>? values = GetNullable<IEnumerable<int>>(new[] { 1 });
                Assert.Contains(1, values);
                _ = values.GetEnumerator();
                values = GetNullable<IEnumerable<int>>(new[] { 1 });
                Assert.Contains(1, values, comparer);
                _ = values.GetEnumerator();
                values = GetNullable<IEnumerable<int>>(new[] { 1 });
                Assert.Contains(predicate, values);
                _ = values.GetEnumerator();
                values = GetNullable<IEnumerable<int>>(new[] { 1 });
                Assert.DoesNotContain(2, values);
                _ = values.GetEnumerator();
                values = GetNullable<IEnumerable<int>>(new[] { 1 });
                Assert.DoesNotContain(2, values, comparer);
                _ = values.GetEnumerator();
                values = GetNullable<IEnumerable<int>>(new[] { 1 });
                Assert.DoesNotContain((int item) => item < 0, values);
                _ = values.GetEnumerator();
                values = GetNullable<IEnumerable<int>>(new[] { 1 });
                Assert.ContainsOnly(predicate, values);
                _ = values.GetEnumerator();

                IEnumerable? objects = GetNullable<IEnumerable>(new ArrayList { 1 });
                Assert.Contains((object)1, objects);
                _ = objects.GetEnumerator();
                objects = GetNullable<IEnumerable>(new ArrayList { 1 });
                Assert.Contains((object)1, objects, StructuralComparisons.StructuralEqualityComparer);
                _ = objects.GetEnumerator();
                objects = GetNullable<IEnumerable>(new ArrayList { 1 });
                Assert.Contains((object? item) => item is int, objects);
                _ = objects.GetEnumerator();
                objects = GetNullable<IEnumerable>(new ArrayList { 1 });
                Assert.DoesNotContain((object)2, objects);
                _ = objects.GetEnumerator();
                objects = GetNullable<IEnumerable>(new ArrayList { 1 });
                Assert.DoesNotContain((object)2, objects, StructuralComparisons.StructuralEqualityComparer);
                _ = objects.GetEnumerator();
                objects = GetNullable<IEnumerable>(new ArrayList { 1 });
                Assert.DoesNotContain((object? item) => item is string, objects);
                _ = objects.GetEnumerator();
                objects = GetNullable<IEnumerable>(new ArrayList { 1 });
                Assert.ContainsOnly((object? item) => item is int, objects);
                _ = objects.GetEnumerator();

                int[]? array = GetNullable(new[] { 1 });
                Assert.Contains<int>(1, array);
                _ = array.Length;
                array = GetNullable(new[] { 1 });
                Assert.Contains<int>(1, array, comparer);
                _ = array.Length;
                array = GetNullable(new[] { 1 });
                Assert.Contains<int>(predicate, array);
                _ = array.Length;
                array = GetNullable(new[] { 1 });
                Assert.DoesNotContain<int>(2, array);
                _ = array.Length;
                array = GetNullable(new[] { 1 });
                Assert.DoesNotContain<int>(2, array, comparer);
                _ = array.Length;
                array = GetNullable(new[] { 1 });
                Assert.DoesNotContain<int>((int item) => item < 0, array);
                _ = array.Length;
                array = GetNullable(new[] { 1 });
                Assert.ContainsOnly<int>(predicate, array);
                _ = array.Length;

                List<int>? list = GetNullable(new List<int> { 1 });
                Assert.Contains(1, list);
                _ = list.Count;
                list = GetNullable(new List<int> { 1 });
                Assert.Contains(1, list, comparer);
                _ = list.Count;
                list = GetNullable(new List<int> { 1 });
                Assert.Contains(predicate, list);
                _ = list.Count;
                list = GetNullable(new List<int> { 1 });
                Assert.DoesNotContain(2, list);
                _ = list.Count;
                list = GetNullable(new List<int> { 1 });
                Assert.DoesNotContain(2, list, comparer);
                _ = list.Count;
                list = GetNullable(new List<int> { 1 });
                Assert.DoesNotContain((int item) => item < 0, list);
                _ = list.Count;
                list = GetNullable(new List<int> { 1 });
                Assert.ContainsOnly(predicate, list);
                _ = list.Count;
            }

            private static T? GetNullable<T>(T value)
                where T : class
                => value;

            internal static async Task ExceptionCallsAsync()
            {
                _ = Assert.Throws<InvalidOperationException>(() => Throw());
                _ = Assert.Throws<InvalidOperationException>(() => ReturnValue());
                _ = Assert.Throws<InvalidOperationException>(() => Throw(), exception => exception?.Message ?? "");
                _ = Assert.ThrowsExactly<InvalidOperationException>(() => Throw());
                _ = Assert.ThrowsExactly<InvalidOperationException>(() => ReturnValue());
                _ = Assert.ThrowsExactly<InvalidOperationException>(() => Throw(), exception => exception?.Message ?? "");
                _ = await Assert.ThrowsAsync<InvalidOperationException>(() => Task.CompletedTask);
                _ = await Assert.ThrowsAsync<InvalidOperationException>(() => Task.CompletedTask, exception => exception?.Message ?? "");
                _ = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Task.CompletedTask);
                _ = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => Task.CompletedTask, exception => exception?.Message ?? "");
            }

            internal static void TerminalCalls(bool fail)
            {
                if (fail)
                {
                    Assert.Fail();
                }
                else
                {
                    Assert.Inconclusive();
                }
            }

            internal static void ExperimentalCalls()
            {
        #pragma warning disable MSTESTEXP
                using IDisposable genericFormatter = Assert.AddValueFormatter<int>(value => value.ToString(CultureInfo.InvariantCulture));
                using IDisposable formatterFactory = Assert.AddValueFormatter(next => value => next(value));
                using IDisposable scope = Assert.Scope();
        #pragma warning restore MSTESTEXP
            }

            private static void Throw() => throw new InvalidOperationException();

            private static object ReturnValue() => new object();
        }

        internal sealed class DualConvertibleEnumerable<T> : IEnumerable<T>
        {
            private readonly T[] _items;

            internal DualConvertibleEnumerable(params T[] items)
                => _items = items;

            public static implicit operator Span<T>(DualConvertibleEnumerable<T> collection)
                => collection._items;

            public static implicit operator ReadOnlySpan<T>(DualConvertibleEnumerable<T> collection)
                => collection._items;

            public IEnumerator<T> GetEnumerator()
                => ((IEnumerable<T>)_items).GetEnumerator();

            IEnumerator IEnumerable.GetEnumerator()
                => GetEnumerator();
        }
        """;

    private const string PredicateConsumerSource = """"
        #file ContainsOnlyConsumer.csproj
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>$TargetFrameworks$</TargetFramework>
            <OutputType>Exe</OutputType>
            <ImplicitUsings>disable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
            <LangVersion>12.0</LangVersion>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
          </ItemGroup>
        </Project>

        #file Program.cs
        using System;
        using Microsoft.VisualStudio.TestTools.UnitTesting;

        internal static class Program
        {
            private const string OnlyFailure = """
                Assertion failed. Expected collection to contain only elements matching the predicate.
                consumer only

                index: 1
                item:  -2

                Assert.ContainsOnly(IsPositive, values)
                """;

            private const string NoneFailure = """
                Assertion failed. Expected collection to not contain an element matching the predicate.
                consumer none

                index: 2
                item:  3

                Assert.DoesNotContain(IsPositive, values)
                """;

            private const string OnlyScopeFailure = """
                Assertion failed. Expected collection to contain only elements matching the predicate.
                scope only

                index: 0
                item:  -1

                Assert.ContainsOnly(IsPositive, values)
                """;

            private const string NoneScopeFailure = """
                Assertion failed. Expected collection to not contain an element matching the predicate.
                scope none

                index: 1
                item:  2

                Assert.DoesNotContain(IsPositive, values)
                """;

            private static int Main()
            {
                int visits = 0;
                Assert.ContainsOnly((int item) =>
                {
                    visits++;
                    return item > 0;
                }, new[] { 1, 2, 3 });
                if (visits != 3)
                {
                    throw new InvalidOperationException("ContainsOnly must visit every matching item exactly once.");
                }

                Assert.ContainsOnly(static (int _) => throw new InvalidOperationException("Empty predicate was evaluated."), Array.Empty<int>());
                Assert.DoesNotContain(IsPositive, new[] { -3, -2, -1 });

                int[] values = new[] { 1, -2, 3 };
                AssertFailedException onlyFailure = ExpectFailure(
                    () => Assert.ContainsOnly(IsPositive, values, "consumer only"),
                    OnlyFailure);
                values = new[] { -1, -2, 3, 4 };
                AssertFailedException noneFailure = ExpectFailure(
                    () => Assert.DoesNotContain(IsPositive, values, "consumer none"),
                    NoneFailure);
                if (onlyFailure.ExpectedText != "true" || onlyFailure.ActualText != "false" ||
                    noneFailure.ExpectedText != "false" || noneFailure.ActualText != "true")
                {
                    throw new InvalidOperationException("Structured predicate failures must retain expected and actual predicate results.");
                }

                values = new[] { -1, 2 };
                int continued = 0;
                AssertFailedException scopeFailure = ExpectFailure(() =>
                {
        #pragma warning disable MSTESTEXP
                    using (Assert.Scope())
                    {
                        Assert.ContainsOnly(IsPositive, values, "scope only");
                        Assert.DoesNotContain(IsPositive, values, "scope none");
                        continued++;
                    }
        #pragma warning restore MSTESTEXP
                }, "2 assertion(s) failed within the assert scope.");
                if (continued != 1 ||
                    scopeFailure.InnerException is not AggregateException aggregate ||
                    aggregate.InnerExceptions.Count != 2 ||
                    aggregate.InnerExceptions[0].Message.ReplaceLineEndings() != OnlyScopeFailure.ReplaceLineEndings() ||
                    aggregate.InnerExceptions[1].Message.ReplaceLineEndings() != NoneScopeFailure.ReplaceLineEndings())
                {
                    throw new InvalidOperationException("Predicate assertions must collect both exact failures and continue in one scope.");
                }

                Console.WriteLine(typeof(Assert).Assembly.Location);
                Console.WriteLine(onlyFailure.Message);
                Console.WriteLine();
                Console.WriteLine(noneFailure.Message);
                Console.WriteLine();
                Console.WriteLine("ContainsOnly C# 12 consumer passed.");
                return 0;
            }

            private static bool IsPositive(int item) => item > 0;

            private static AssertFailedException ExpectFailure(Action assertion, string expected)
            {
                try
                {
                    assertion();
                }
                catch (AssertFailedException failure)
                {
                    if (failure.Message.ReplaceLineEndings() != expected.ReplaceLineEndings())
                    {
                        throw new InvalidOperationException("Unexpected predicate assertion diagnostic: " + failure.Message, failure);
                    }

                    return failure;
                }

                throw new InvalidOperationException("Expected a predicate assertion failure, but the assertion returned successfully.");
            }
        }
        """";

    private const string LegacyAssertionReplacementsConsumerSource = """
        #file LegacyAssertionReplacements.csproj
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>$TargetFrameworks$</TargetFramework>
            <OutputType>Exe</OutputType>
            <ImplicitUsings>disable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
            <LangVersion>12.0</LangVersion>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="MSTest.TestFramework" Version="$MSTestVersion$" />
          </ItemGroup>
        </Project>

        #file Program.cs
        using System;
        using System.Collections;
        using System.Collections.Generic;
        using System.Linq;
        using System.Text.RegularExpressions;
        using Microsoft.VisualStudio.TestTools.UnitTesting;

        internal static class Program
        {
            private static void Main()
            {
                ICollection expected = new ArrayList { "a", null, "a" };
                ICollection equal = new ArrayList { "a", null, "a" };
                ICollection reordered = new ArrayList { null, "a", "a" };
                ICollection different = new ArrayList { "a", null, "b" };
                ICollection empty = new ArrayList();
                const string message = "replacement consumer";

                Assert.AreSequenceEqual(expected, equal, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreSequenceEqual(expected, reordered, message));
                Assert.AreNotSequenceEqual(expected, different, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreNotSequenceEqual(expected, equal, message));

                Assert.AreSequenceEqual(expected, reordered, SequenceOrder.InAnyOrder, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreSequenceEqual(expected, different, SequenceOrder.InAnyOrder, message));
                Assert.AreNotSequenceEqual(expected, different, SequenceOrder.InAnyOrder, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreNotSequenceEqual(expected, reordered, SequenceOrder.InAnyOrder, message));
                Assert.AreSequenceEqual(empty, new ArrayList(), message);
                Assert.AreSequenceEqual((IEnumerable?)null, null, message);

                Assert.Contains((object?)null, expected, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.Contains("b", expected, message));
                Assert.DoesNotContain("b", expected, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.DoesNotContain((object?)null, expected, message));

                Assert.AreAllNotNull(new ArrayList { "a", "b" }, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreAllNotNull(expected, message));
                Assert.AreAllDistinct(new ArrayList { "a", null, "b" }, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreAllDistinct(expected, message));
                Assert.AreAllOfType(typeof(string), new ArrayList { "a", "b" }, message);
                Assert.AreAllOfType<string>(new ArrayList { "a", "b" }, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreAllOfType(typeof(string), expected, message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreAllOfType<string>(new ArrayList { "a", 1 }, message));

                Assert.ContainsOnly(item => item is null || item is string, expected, message);
                IEnumerable<object?> nonNullItems = expected.Cast<object?>().Where(item => item is not null);
                Assert.AreAllOfType(typeof(string), nonNullItems, message);
                Assert.AreAllOfType<string>(nonNullItems, message);
                ICollection wrongType = new ArrayList { "a", null, 1 };
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.ContainsOnly(item => item is null || item is string, wrongType, message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreAllOfType(typeof(string), wrongType.Cast<object?>().Where(item => item is not null), message));
                ICollection? missingCollection = null;
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreAllOfType(typeof(string), missingCollection?.Cast<object?>().Where(item => item is not null), message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreAllOfType(null, empty, message));

                Assert.ContainsAll(new ArrayList { "a", "a" }, expected, message);
                Assert.ContainsAll(new ArrayList { null }, expected, message);
                Assert.ContainsAll(empty, expected, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.ContainsAll(new ArrayList { "a", "a", "a" }, expected, message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.ContainsAll(new ArrayList { null, null }, expected, message));
                Assert.DoesNotContainAll(new ArrayList { "a", "b" }, expected, message);
                Assert.DoesNotContainAll(new ArrayList { "a", "a", "a" }, expected, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.DoesNotContainAll(new ArrayList { "a", "a" }, expected, message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.DoesNotContainAll(empty, expected, message));

                IEqualityComparer<string> comparer = StringComparer.OrdinalIgnoreCase;
                Assert.AreSequenceEqual(new[] { "a", "B" }, new[] { "A", "b" }, comparer, message);
                Assert.AreNotSequenceEqual(new[] { "a" }, new[] { "B" }, comparer, message);
                Assert.AreSequenceEqual(new[] { "a", "B", "a" }, new[] { "A", "A", "b" }, comparer, SequenceOrder.InAnyOrder, message);
                Assert.AreNotSequenceEqual(new[] { "a", "a" }, new[] { "a", "b" }, comparer, SequenceOrder.InAnyOrder, message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreSequenceEqual(new[] { "a", "a" }, new[] { "a", "b" }, comparer, SequenceOrder.InAnyOrder, message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.AreNotSequenceEqual(new[] { "a", "B" }, new[] { "b", "A" }, comparer, SequenceOrder.InAnyOrder, message));

                IEqualityComparer<string>? missingComparer = null;
                Assert.ThrowsExactly<AssertFailedException>(() =>
                {
                    Assert.IsNotNull(missingComparer);
                    Assert.AreSequenceEqual(new[] { "a" }, new[] { "a" }, missingComparer, SequenceOrder.InAnyOrder, message);
                });
                IComparer ordering = Comparer<int>.Create((left, right) => (left % 10).CompareTo(right % 10));
                IEqualityComparer orderingComparer = new OrderingEqualityComparer(ordering);
                Assert.AreSequenceEqual(new ArrayList { 1, 2 }, new ArrayList { 11, 12 }, orderingComparer, message);
                Assert.AreNotSequenceEqual(new ArrayList { 1 }, new ArrayList { 12 }, orderingComparer, message);
                Assert.AreSequenceEqual(
                    new ArrayList { new[] { 1, 2 }, new[] { 3 } },
                    new ArrayList { new[] { 1, 2 }, new[] { 3 } },
                    StructuralComparisons.StructuralEqualityComparer,
                    message);
                Assert.AreNotSequenceEqual(
                    new ArrayList { new[] { 1, 2 } },
                    new ArrayList { new[] { 2, 1 } },
                    StructuralComparisons.StructuralEqualityComparer,
                    message);

                Assert.Contains("b", "ABC", StringComparison.OrdinalIgnoreCase, message);
                Assert.StartsWith("a", "ABC", StringComparison.OrdinalIgnoreCase, message);
                Assert.EndsWith("c", "ABC", StringComparison.OrdinalIgnoreCase, message);
                Regex pattern = new Regex("^abc$", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
                Assert.MatchesRegex(pattern, "ABC", message);
                Assert.DoesNotMatchRegex(pattern, "other", message);
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.Contains("b", "ABC", message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.StartsWith("a", "ABC", message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.EndsWith("c", "ABC", message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.MatchesRegex(pattern, "other", message));
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.DoesNotMatchRegex(pattern, "ABC", message));
                Assert.That.HasTwoItems(new ArrayList { "a", "b" });
                Assert.ThrowsExactly<AssertFailedException>(() => Assert.That.HasTwoItems(empty));

                Console.WriteLine("All replacement assertions passed.");
                Assert.IsNull(typeof(Assert).Assembly.GetType("Microsoft.VisualStudio.TestTools.UnitTesting.StringAssert"));
                Assert.IsNull(typeof(Assert).Assembly.GetType("Microsoft.VisualStudio.TestTools.UnitTesting.CollectionAssert"));
                Console.WriteLine(typeof(Assert).Assembly.Location);
                Console.WriteLine("Legacy assertion replacements consumer passed.");
            }
        }

        internal sealed class OrderingEqualityComparer : IEqualityComparer
        {
            private readonly IComparer _comparer;

            internal OrderingEqualityComparer(IComparer comparer) => _comparer = comparer;

            public new bool Equals(object? x, object? y) => _comparer.Compare(x, y) == 0;

            public int GetHashCode(object value) => 0;
        }

        internal static class CustomAssertions
        {
            internal static void HasTwoItems(this Assert assert, ICollection collection)
                => Assert.HasCount(2, collection);
        }
        """;

    private static readonly Regex PublicAssertMethodRegex = new(
        @"^(?:\[[^\]]+\])*\s*static Microsoft\.VisualStudio\.TestTools\.UnitTesting\.Assert\.(?<name>[A-Za-z0-9]+)(?:<|\()",
        RegexOptions.CultureInvariant);

    private static readonly Regex ConsumerAssertCallRegex = new(
        @"^(?!\s*//)[^\r\n]*\bAssert\.(?<name>[A-Za-z0-9]+)\s*(?:<[^;\r\n]+>)?\s*\(",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    public TestContext TestContext { get; set; }

    [TestMethod]
    [DynamicData(nameof(GetSourceCompatibilityTargetFrameworks))]
    public async Task PublicAssertCallShapes_CompileWithCSharp12(string targetFramework)
    {
        VerifyEveryPublicAssertMethodFamilyHasAConsumerCall();

        string source = ConsumerSource
            .PatchTargetFrameworks(targetFramework)
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion);
        using TestAsset testAsset = await TestAsset.GenerateAssetAsync(AssetName, source);

        string isolatedPackages = Path.Combine(testAsset.TargetAssetPath, ".nuget-packages");
        var environmentVariables = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["NUGET_PACKAGES"] = isolatedPackages,
        };

        DotnetMuxerResult result = await DotnetCli.RunAsync(
            "build -c Release",
            environmentVariables: environmentVariables,
            workingDirectory: testAsset.TargetAssetPath,
            cancellationToken: TestContext.CancellationToken);

        result.AssertExitCodeIs(0);
        VerifyPackedPredicateConsumerProvenance(testAsset, targetFramework, isolatedPackages, verifyRuntimeCopy: false);
    }

    [TestMethod]
    [DynamicData(nameof(GetSourceCompatibilityTargetFrameworks))]
    public async Task ContainsOnlyAndDoesNotContain_ExecuteFromPackedFrameworkWithCSharp12(string targetFramework)
    {
        string source = PredicateConsumerSource
            .PatchTargetFrameworks(targetFramework)
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion);
        using TestAsset testAsset = await TestAsset.GenerateAssetAsync("ContainsOnly CSharp consumer", source);
        string isolatedPackages = Path.Combine(testAsset.TargetAssetPath, ".nuget-packages");
        var environmentVariables = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["NUGET_PACKAGES"] = isolatedPackages,
        };
        DotnetMuxerResult buildResult = await DotnetCli.RunAsync(
            "build -c Release",
            environmentVariables: environmentVariables,
            workingDirectory: testAsset.TargetAssetPath,
            cancellationToken: TestContext.CancellationToken);
        buildResult.AssertExitCodeIs(0);
        VerifyPackedPredicateConsumerProvenance(testAsset, targetFramework, isolatedPackages, verifyRuntimeCopy: true);

        string consumerDll = Path.Combine(testAsset.TargetAssetPath, "bin", "Release", targetFramework, "ContainsOnlyConsumer.dll");
        using DotnetMuxer muxer = new(environmentVariables);
        int exitCode = await muxer.ExecuteAsync(
            $"\"{consumerDll}\"",
            workingDirectory: testAsset.TargetAssetPath,
            cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(0, exitCode, $"{muxer.StandardOutput}{muxer.StandardError}");
        Assert.AreEqual(
            $"""
            {Path.Combine(testAsset.TargetAssetPath, "bin", "Release", targetFramework, "MSTest.TestFramework.dll")}
            Assertion failed. Expected collection to contain only elements matching the predicate.
            consumer only
            index: 1
            item:  -2
            Assert.ContainsOnly(IsPositive, values)
            Assertion failed. Expected collection to not contain an element matching the predicate.
            consumer none
            index: 2
            item:  3
            Assert.DoesNotContain(IsPositive, values)
            ContainsOnly C# 12 consumer passed.
            """.ReplaceLineEndings(),
            muxer.StandardOutput.ReplaceLineEndings());
        TestContext.WriteLine(muxer.StandardOutput);
    }

    [TestMethod]
    [DynamicData(nameof(GetSourceCompatibilityTargetFrameworks))]
    public async Task IsNotNullTaskStatements_CompileAndRunWithCSharp12(string targetFramework)
    {
        string source = TaskConsumerSource
            .PatchTargetFrameworks(targetFramework)
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion);
        using TestAsset testAsset = await TestAsset.GenerateAssetAsync("IsNotNull Task consumer", source);

        string isolatedPackages = Path.Combine(testAsset.TargetAssetPath, ".nuget-packages");
        var environmentVariables = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["NUGET_PACKAGES"] = isolatedPackages,
        };

        DotnetMuxerResult buildResult = await DotnetCli.RunAsync(
            "build -c Release",
            environmentVariables: environmentVariables,
            workingDirectory: testAsset.TargetAssetPath,
            failIfReturnValueIsNotZero: false,
            cancellationToken: TestContext.CancellationToken);

        TestContext.WriteLine(buildResult.ToString());
        Assert.DoesNotContain("CS4014", $"{buildResult.StandardOutput}{buildResult.StandardError}");
        buildResult.AssertExitCodeIs(0);

        string shippingPackage = Path.Combine(Constants.ArtifactsPackagesShipping, $"MSTest.TestFramework.{MSTestVersion}.nupkg");
        string restoredPackage = Path.Combine(isolatedPackages, "mstest.testframework", MSTestVersion, $"mstest.testframework.{MSTestVersion}.nupkg");
        string shippingHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(shippingPackage)));
        string restoredHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(restoredPackage)));
        Assert.AreEqual(shippingHash, restoredHash, "The consumer must restore the framework package built by this checkout.");
        TestContext.WriteLine($"Restored package: {restoredPackage}; SHA256: {restoredHash}");

        string consumerDll = Path.Combine(testAsset.TargetAssetPath, "bin", "Release", targetFramework, "IsNotNullTaskConsumer.dll");
        using DotnetMuxer muxer = new(environmentVariables);
        int exitCode = await muxer.ExecuteAsync(
            $"\"{consumerDll}\"",
            workingDirectory: testAsset.TargetAssetPath,
            cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(0, exitCode, $"{muxer.StandardOutput}{muxer.StandardError}");
        Assert.AreEqual(
            $"""
            {Path.Combine(testAsset.TargetAssetPath, "bin", "Release", targetFramework, "MSTest.TestFramework.dll")}
            IsNotNull Task consumer passed.
            """.ReplaceLineEndings(),
            muxer.StandardOutput.ReplaceLineEndings());
        TestContext.WriteLine(muxer.StandardOutput);
    }

    [TestMethod]
    [DynamicData(nameof(GetSourceCompatibilityTargetFrameworks))]
    public async Task LegacyAssertionReplacements_ExecuteFromPackedFrameworkWithCSharp12(string targetFramework)
    {
        string source = LegacyAssertionReplacementsConsumerSource
            .PatchTargetFrameworks(targetFramework)
            .PatchCodeWithReplace("$MSTestVersion$", MSTestVersion);
        using TestAsset testAsset = await TestAsset.GenerateAssetAsync("Legacy assertion replacements consumer", source);
        string isolatedPackages = Path.Combine(testAsset.TargetAssetPath, ".nuget-packages");
        var environmentVariables = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["NUGET_PACKAGES"] = isolatedPackages,
        };
        DotnetMuxerResult buildResult = await DotnetCli.RunAsync(
            "build -c Release -bl:consumer.binlog",
            environmentVariables: environmentVariables,
            workingDirectory: testAsset.TargetAssetPath,
            cancellationToken: TestContext.CancellationToken);
        buildResult.AssertExitCodeIs(0);
        VerifyPackedPredicateConsumerProvenance(testAsset, targetFramework, isolatedPackages, verifyRuntimeCopy: true);

        string consumerDll = Path.Combine(testAsset.TargetAssetPath, "bin", "Release", targetFramework, "LegacyAssertionReplacements.dll");
        using DotnetMuxer muxer = new(environmentVariables);
        int exitCode = await muxer.ExecuteAsync(
            $"\"{consumerDll}\"",
            workingDirectory: testAsset.TargetAssetPath,
            cancellationToken: TestContext.CancellationToken);

        Assert.AreEqual(0, exitCode, $"{muxer.StandardOutput}{muxer.StandardError}");
        Assert.AreEqual(
            $"""
            All replacement assertions passed.
            {Path.Combine(testAsset.TargetAssetPath, "bin", "Release", targetFramework, "MSTest.TestFramework.dll")}
            Legacy assertion replacements consumer passed.
            """.ReplaceLineEndings(),
            muxer.StandardOutput.ReplaceLineEndings());
        TestContext.WriteLine(muxer.StandardOutput);
    }

    private void VerifyPackedPredicateConsumerProvenance(TestAsset asset, string targetFramework, string isolatedPackages, bool verifyRuntimeCopy)
    {
        string assetsPath = Path.Combine(asset.TargetAssetPath, "obj", "project.assets.json");
        using var assets = JsonDocument.Parse(File.ReadAllText(assetsPath));
        string packageIdentity = $"MSTest.TestFramework/{MSTestVersion}";
        JsonProperty target = assets.RootElement.GetProperty("targets").EnumerateObject().Single();
        JsonElement selection = target.Value.GetProperty(packageIdentity);
        string expectedAsset = $"lib/{targetFramework}/MSTest.TestFramework.dll";
        string compileAsset = selection.GetProperty("compile").EnumerateObject()
            .Single(property => property.Name.EndsWith("/MSTest.TestFramework.dll", StringComparison.Ordinal)).Name;
        string runtimeAsset = selection.GetProperty("runtime").EnumerateObject()
            .Single(property => property.Name.EndsWith("/MSTest.TestFramework.dll", StringComparison.Ordinal)).Name;
        Assert.AreEqual(expectedAsset, compileAsset);
        Assert.AreEqual(expectedAsset, runtimeAsset);

        string[] packageFolders = assets.RootElement.GetProperty("packageFolders").EnumerateObject()
            .Select(property => Path.GetFullPath(property.Name).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            .ToArray();
        Assert.Contains(Path.GetFullPath(isolatedPackages).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), packageFolders);
        string packageRelativePath = assets.RootElement.GetProperty("libraries").GetProperty(packageIdentity).GetProperty("path").GetString()!;
        string cachedDll = Path.Combine(isolatedPackages, packageRelativePath.Replace('/', Path.DirectorySeparatorChar), runtimeAsset.Replace('/', Path.DirectorySeparatorChar));
        string packagePath = Path.Combine(Constants.ArtifactsPackagesShipping, $"MSTest.TestFramework.{MSTestVersion}.nupkg");
        using ZipArchive package = ZipFile.OpenRead(packagePath);
        ZipArchiveEntry? entry = package.GetEntry(expectedAsset);
        Assert.IsNotNull(entry);
        using Stream packedStream = entry.Open();
        string packedHash = GetPredicateConsumerAssetHash(packedStream);
        using FileStream cachedStream = File.OpenRead(cachedDll);
        Assert.AreEqual(packedHash, GetPredicateConsumerAssetHash(cachedStream), "The effective isolated cache must contain the freshly packed framework.");

        if (verifyRuntimeCopy)
        {
            string copiedDll = Path.Combine(asset.TargetAssetPath, "bin", "Release", targetFramework, "MSTest.TestFramework.dll");
            using FileStream copiedStream = File.OpenRead(copiedDll);
            Assert.AreEqual(packedHash, GetPredicateConsumerAssetHash(copiedStream), "The executable must load the current packed framework payload.");
        }

        string nugetConfigPath = Path.Combine(asset.TargetAssetPath, "NuGet.config");
        var nugetConfig = XDocument.Load(nugetConfigPath);
        string sources = string.Join("; ", nugetConfig.Descendants("packageSources").Elements("add")
            .Select(element => $"{element.Attribute("key")?.Value}={element.Attribute("value")?.Value}"));
        TestContext.WriteLine($"Consumer assets: {assetsPath}; target: {target.Name}; package: {packageIdentity}; asset: {runtimeAsset}");
        TestContext.WriteLine($"Consumer package folders: {string.Join("; ", packageFolders)}");
        TestContext.WriteLine($"Consumer NuGet config: {nugetConfigPath}; sources: {sources}");
        TestContext.WriteLine($"Packed framework: {packagePath}; cached framework: {cachedDll}; DLL SHA-256: {packedHash}");
    }

    private static string GetPredicateConsumerAssetHash(Stream stream)
    {
        using var hash = SHA256.Create();
        return Convert.ToHexString(hash.ComputeHash(stream));
    }

    private static IEnumerable<object[]> GetSourceCompatibilityTargetFrameworks()
    {
        yield return [TargetFrameworks.NetCurrent];
        yield return ["net10.0"];
    }

    private static void VerifyEveryPublicAssertMethodFamilyHasAConsumerCall()
    {
        // This guard catches entirely new Assert families. It cannot detect a new overload in an existing
        // family, so every overload change must also add representative implicit consumer call shapes above.
        string publicApiDirectory = Path.Combine(
            RootFinder.Find(),
            "src",
            "MSTest",
            "TestFramework",
            "PublicAPI");

        string[] publicApiFiles =
        [
            Path.Combine(publicApiDirectory, "PublicAPI.Shipped.txt"),
            Path.Combine(publicApiDirectory, "PublicAPI.Unshipped.txt"),
            Path.Combine(publicApiDirectory, "net", "PublicAPI.Shipped.txt"),
            Path.Combine(publicApiDirectory, "net", "PublicAPI.Unshipped.txt"),
            Path.Combine(publicApiDirectory, "net10.0", "PublicAPI.Shipped.txt"),
            Path.Combine(publicApiDirectory, "net10.0", "PublicAPI.Unshipped.txt"),
        ];

        var publicMethodFamilies = publicApiFiles
            .SelectMany(File.ReadLines)
            .Select(line => PublicAssertMethodRegex.Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["name"].Value)
            .Where(name => name is not nameof(object.Equals) and not nameof(object.ReferenceEquals))
            .ToHashSet(StringComparer.Ordinal);

        var coveredMethodFamilies = ConsumerAssertCallRegex
            .Matches(ConsumerSource)
            .Select(match => match.Groups["name"].Value)
            .ToHashSet(StringComparer.Ordinal);

        string[] missingMethodFamilies = publicMethodFamilies
            .Except(coveredMethodFamilies)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        Assert.AreEqual(
            0,
            missingMethodFamilies.Length,
            $"Add representative C# 12 consumer calls for: {string.Join(", ", missingMethodFamilies)}");
    }
}
