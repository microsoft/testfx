// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.CodeAnalysis;

namespace MSTest.Analyzers.Test;

[TestClass]
public sealed class AnalyzerInfraHelperTests
{
    [TestMethod]
    public void PooledHashSet_GetInstance_UsesTheRequestedComparerOrTheDefaultOne()
    {
        Type type = ProductReflection.Type(false, "Analyzer.Utilities.PooledObjects.PooledHashSet`1").MakeGenericType(typeof(Probe));
        var comparer = new CaseInsensitiveProbeComparer();

        var withComparer = (HashSet<Probe>)ProductReflection.Call(type, null, "GetInstance", [typeof(IEqualityComparer<Probe>)], comparer)!;
        try
        {
            Assert.AreSame(comparer, withComparer.Comparer);
            Assert.IsTrue(withComparer.Add(new Probe("a")));
            Assert.IsFalse(withComparer.Add(new Probe("A")));
            Assert.HasCount(1, withComparer);
        }
        finally
        {
            ((IDisposable)withComparer).Dispose();
        }

        var withoutComparer = (HashSet<Probe>)ProductReflection.Call(type, null, "GetInstance", [typeof(IEqualityComparer<Probe>)], [null])!;
        try
        {
            Assert.AreSame(EqualityComparer<Probe>.Default, withoutComparer.Comparer);
            Assert.IsTrue(withoutComparer.Add(new Probe("a")));
            Assert.IsTrue(withoutComparer.Add(new Probe("A")));
            Assert.HasCount(2, withoutComparer);
        }
        finally
        {
            ((IDisposable)withoutComparer).Dispose();
        }
    }

    [TestMethod]
    public void BoundedCache_DistinctKeysKeepTheirOwnEntriesAndRepeatedKeysHitTheCache()
    {
        // Cache entries are only weakly referenced, so a collection during the scenario could legitimately
        // drop an entry. Only assert on attempts that completed without any garbage collection.
        for (int attempt = 0; attempt < 20; attempt++)
        {
            int collections = GC.CollectionCount(0);
            (string[] values, List<string> factoryCalls) = RunBoundedCacheScenario();
            if (GC.CollectionCount(0) != collections)
            {
                continue;
            }

            Assert.AreSequenceEqual(new[] { "first:1", "second:2", "first:1", "second:2", "first:1" }, values);
            Assert.AreSequenceEqual(new[] { "first", "second" }, factoryCalls.ToArray());
            return;
        }

        Assert.Fail("A garbage collection interrupted every attempt of the bounded cache scenario.");
    }

    [TestMethod]
    public async Task WellKnownTypes_RepeatedNamespaceSegments_ResolveWhenSegmentCountMatchesNamespaceNameCount()
    {
        string segment = "Infra_" + Guid.NewGuid().ToString("N");
        string metadataName = $"{segment}.{segment}.{segment}.Target";
        using var workspace = new AdhocWorkspace();
        Document document = await AnalyzerContinuationTestHelpers.CreateDocumentAsync(
            workspace, $"namespace {segment}.{segment}.{segment} {{ public class Target {{ }} }}", includeMSTest: false);
        Compilation compilation = (await document.Project.GetCompilationAsync())!;
        AnalyzerContinuationTestHelpers.AssertCompilerErrors(compilation);

        // The provider pre-filters by namespace names before calling GetTypeByMetadataName. The source assembly
        // exposes exactly as many namespace names as the requested name has (repeated) segments, so the
        // length pre-check sits on its boundary.
        Assert.HasCount(3, compilation.Assembly.NamespaceNames);
        INamedTypeSymbol expected = compilation.GetTypeByMetadataName(metadataName)!;
        Type type = ProductReflection.Type(false, "Analyzer.Utilities.WellKnownTypeProvider");
        object provider = ProductReflection.Call(type, null, "GetOrCreate", [typeof(Compilation)], compilation)!;

        Assert.AreSame(expected, ProductReflection.Call(type, provider, "GetOrCreateTypeByMetadataName", [typeof(string)], metadataName));
    }

    private static (string[] Values, List<string> FactoryCalls) RunBoundedCacheScenario()
    {
        Type type = ProductReflection.Type(false, "Analyzer.Utilities.BoundedCacheWithFactory`2").MakeGenericType(typeof(string), typeof(string));
        object cache = ProductReflection.Create(type, []);
        List<string> factoryCalls = [];
        int created = 0;
        Func<string, string> factory = key =>
        {
            factoryCalls.Add(key);
            return $"{key}:{++created}";
        };

        string Get(string key)
            => (string)ProductReflection.Call(type, cache, "GetOrCreateValue", [typeof(string), typeof(Func<string, string>)], key, factory)!;

        string[] values = [Get("first"), Get("second"), Get("first"), Get("second"), Get("first")];
        return (values, factoryCalls);
    }

    private sealed record Probe(string Value);

    private sealed class CaseInsensitiveProbeComparer : IEqualityComparer<Probe>
    {
        public bool Equals(Probe? x, Probe? y)
            => string.Equals(x?.Value, y?.Value, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(Probe obj)
            => StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Value);
    }
}
