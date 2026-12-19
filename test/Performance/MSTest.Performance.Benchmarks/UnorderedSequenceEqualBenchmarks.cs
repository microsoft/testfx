// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using BenchmarkDotNet.Attributes;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MSTest.Performance.Benchmarks;

/// <summary>
/// Measures successful unordered comparisons at fixed length across distinct,
/// duplicate, and null input distributions.
/// </summary>
[MemoryDiagnoser]
public class UnorderedSequenceEqualBenchmarks
{
    private int?[] _expected = null!;
    private int?[] _actual = null!;

    public enum InputKind
    {
        AllNull,
        AllEqual,
        TenDistinct,
        MixedNull,
        AllDistinct,
    }

    [Params(InputKind.AllNull, InputKind.AllEqual, InputKind.TenDistinct, InputKind.MixedNull, InputKind.AllDistinct)]
    public InputKind Input { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _expected = new int?[1000];
        for (int i = 0; i < _expected.Length; i++)
        {
            _expected[i] = Input switch
            {
                InputKind.AllNull => null,
                InputKind.AllEqual => 1,
                InputKind.TenDistinct => i % 10,
                InputKind.MixedNull => i < _expected.Length / 2 ? null : i % 10,
                InputKind.AllDistinct => i,
                _ => throw new ArgumentOutOfRangeException(nameof(Input)),
            };
        }

        _actual = (int?[])_expected.Clone();
        Array.Reverse(_actual);
    }

    [Benchmark]
    public void AreSequenceEqual()
        => Assert.AreSequenceEqual(_expected, _actual, EqualityComparer<int?>.Default, SequenceOrder.InAnyOrder, string.Empty);
}
