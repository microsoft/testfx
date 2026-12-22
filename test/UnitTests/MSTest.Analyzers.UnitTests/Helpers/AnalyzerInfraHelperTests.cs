// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Collections;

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

        using (var pooled = (IDisposable)ProductReflection.Call(type, null, "GetInstance", [typeof(IEqualityComparer<Probe>)], comparer)!)
        {
            var withComparer = (HashSet<Probe>)pooled;
            Assert.AreSame(comparer, withComparer.Comparer);
            Assert.IsTrue(withComparer.Add(new Probe("a")));
            Assert.IsFalse(withComparer.Add(new Probe("A")));
            Assert.HasCount(1, withComparer);
        }

        using (var pooled = (IDisposable)ProductReflection.Call(type, null, "GetInstance", [typeof(IEqualityComparer<Probe>)], [null])!)
        {
            var withoutComparer = (HashSet<Probe>)pooled;
            Assert.AreSame(EqualityComparer<Probe>.Default, withoutComparer.Comparer);
            Assert.IsTrue(withoutComparer.Add(new Probe("a")));
            Assert.IsTrue(withoutComparer.Add(new Probe("A")));
            Assert.HasCount(2, withoutComparer);
        }
    }

    [TestMethod]
    public void BoundedCache_DistinctKeysKeepTheirOwnEntriesAndRepeatedKeysHitTheCache()
    {
        Type cacheType = ProductReflection.Type(false, "Analyzer.Utilities.BoundedCacheWithFactory`2").MakeGenericType(typeof(string), typeof(string));
        Type entryType = ProductReflection.Type(false, "Analyzer.Utilities.BoundedCacheWithFactory`2+Entry").MakeGenericType(typeof(string), typeof(string));
        object cache = ProductReflection.Create(cacheType, []);
        var slots = (IList)cacheType.GetField("_weakReferencedEntries", ProductReflection.AllMembers)!.GetValue(cache)!;

        // Entries are only weakly referenced by the cache, so the test keeps them alive itself to stay independent of GC timing.
        object first = ProductReflection.Create(entryType, [typeof(string), typeof(string)], "first", "first:seed");
        object second = ProductReflection.Create(entryType, [typeof(string), typeof(string)], "second", "second:seed");
        SetTarget(slots[0]!, first);
        SetTarget(slots[1]!, second);

        List<string> factoryCalls = [];
        Func<string, string> factory = key =>
        {
            factoryCalls.Add(key);
            return $"{key}:created";
        };

        string[] values = [Get("first"), Get("second"), Get("first"), Get("third")];

        Assert.AreSequenceEqual(new[] { "first:seed", "second:seed", "first:seed", "third:created" }, values);
        Assert.AreSequenceEqual(new[] { "third" }, factoryCalls.ToArray());

        // Hits move to the end so they are evicted last; the miss reused the first free slot.
        Assert.HasCount(5, slots);
        Assert.AreSame(second, GetTarget(slots[3]!));
        Assert.AreSame(first, GetTarget(slots[4]!));
        GC.KeepAlive(first);
        GC.KeepAlive(second);

        string Get(string key)
            => (string)ProductReflection.Call(cacheType, cache, "GetOrCreateValue", [typeof(string), typeof(Func<string, string>)], key, factory)!;

        static void SetTarget(object weakReference, object entry)
            => weakReference.GetType().GetMethod("SetTarget")!.Invoke(weakReference, [entry]);

        static object? GetTarget(object weakReference)
        {
            object?[] arguments = [null];
            Assert.IsTrue((bool)weakReference.GetType().GetMethod("TryGetTarget")!.Invoke(weakReference, arguments)!);
            return arguments[0];
        }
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

    private sealed record Probe(string Value);

    private sealed class CaseInsensitiveProbeComparer : IEqualityComparer<Probe>
    {
        public bool Equals(Probe? x, Probe? y)
            => string.Equals(x?.Value, y?.Value, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(Probe obj)
            => StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Value);
    }
}
