// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using BenchmarkDotNet.Attributes;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace MSTest.Performance.Benchmarks;

/// <summary>
/// Measures successful ordered sequence assertions across input representations
/// to distinguish element comparison costs from sequence materialization.
/// </summary>
[MemoryDiagnoser]
public class SequenceEqualBenchmarks
{
    private int[] _expectedArray = null!;
    private int[] _actualArray = null!;
    private List<int> _expectedList = null!;
    private List<int> _actualList = null!;

    [Params(0, 5, 1000)]
    public int Count { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _expectedArray = new int[Count];
        for (int i = 0; i < Count; i++)
        {
            _expectedArray[i] = i;
        }

        _actualArray = (int[])_expectedArray.Clone();
        _expectedList = [.. _expectedArray];
        _actualList = [.. _expectedArray];
    }

    [Benchmark]
    public void AreSequenceEqual_Array()
        => Assert.AreSequenceEqual(_expectedArray, _actualArray);

    [Benchmark]
    public void AreSequenceEqual_List()
        => Assert.AreSequenceEqual(_expectedList, _actualList);
}
