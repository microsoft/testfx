// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using BenchmarkDotNet.Attributes;

using Microsoft.Testing.Platform.Extensions.Messages;

namespace MSTest.Performance.Benchmarks;

/// <summary>
/// Measures file-location lookups used by reporting consumers, with and without
/// a match behind the metadata in the current property-bag representation.
/// </summary>
[MemoryDiagnoser]
public class PropertyBagLookupBenchmarks
{
    private PropertyBag _properties = null!;

    [Params(8, 32)]
    public int MetadataCount { get; set; }

    [Params(false, true)]
    public bool IncludeFileLocation { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _properties = new PropertyBag();
        if (IncludeFileLocation)
        {
            _properties.Add(new TestFileLocationProperty(
                "Benchmarks.cs",
                new LinePositionSpan(new LinePosition(42, 0), new LinePosition(42, 10))));
        }

        for (int i = 0; i < MetadataCount; i++)
        {
            _properties.Add(new TestMetadataProperty($"Tag{i}", "Value"));
        }

        _properties.Add(PassedTestNodeStateProperty.CachedInstance);
    }

    [Benchmark]
    public TestFileLocationProperty? FindFileLocation()
        => _properties.FirstOrDefault<TestFileLocationProperty>();
}
