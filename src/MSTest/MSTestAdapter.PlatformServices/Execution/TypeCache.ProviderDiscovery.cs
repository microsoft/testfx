// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Security;
#if NET && !WINDOWS_UWP
using System.Runtime.Loader;
#endif

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

internal sealed partial class TypeCache
{
    private static void DiscoverFixturesFromProviders(Assembly currentAssembly, TestAssemblyInfo assemblyInfo, TypeCache @this)
    {
#if NET && !WINDOWS_UWP
        // [AssemblyFixtureProvider] discovery walks the runtime assembly reference graph
        // (Assembly.GetReferencedAssemblies + assembly loading by name), which is not supported when
        // the runtime cannot generate dynamic code (Native AOT, Mono iOS AOT, Blazor WASM AOT).
        // Skipping the feature there keeps behavior predictable and lets the trimmer statically remove
        // the reflection path (so no IL2026/IL3050 is produced).
        if (!RuntimeFeature.IsDynamicCodeSupported)
        {
            // The compile-time MSTEST0072 analyzer covers the referenced-provider case at build time
            // (it can read referenced assemblies' metadata). At run time under AOT we cannot walk the
            // reference graph (Assembly.GetReferencedAssemblies + load-by-name is the very dynamic-code
            // path this guard avoids), so a referenced provider that has not been loaded yet is not
            // detectable here. What we can reliably and AOT-safely surface is a marker on an
            // already-loaded assembly — in particular the test assembly itself when it self-applies the
            // attribute (a documented usage). Emit a best-effort warning for every loaded assembly that
            // carries the marker so those cases are not silent.
            if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsWarningEnabled)
            {
                Assembly[] candidates = MSTestSettings.CurrentSettings.DiscoverReferencedAssemblyFixtureProviders
                    ? AppDomain.CurrentDomain.GetAssemblies()
                    : [currentAssembly];
                foreach (Assembly loaded in candidates)
                {
                    if (loaded.IsDynamic)
                    {
                        continue;
                    }

                    bool hasMarker;
                    try
                    {
                        // Metadata-only probe. Isolate per-assembly failures (unresolvable custom-attribute
                        // metadata on an unrelated assembly must not abort discovery), matching the normal
                        // discovery path's handling.
                        hasMarker = HasAssemblyFixtureProviderMarker(loaded);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (hasMarker)
                    {
                        PlatformServiceProvider.Instance.AdapterTraceLogger.Warning(
                            "TypeCache: [AssemblyFixtureProvider] is not supported when the runtime cannot generate dynamic code (Native AOT, Mono iOS AOT, Blazor WebAssembly AOT). The AssemblyInitialize/AssemblyCleanup methods it exposes from assembly {0} will not run.",
                            SafeGetAssemblyName(loaded));
                    }
                }
            }

            return;
        }
#endif

        // Snapshot which slots were filled by the in-assembly pass. Local declarations are
        // authoritative — never let a provider overwrite or even consider those slots, so the
        // provider pass stays silent when the test assembly already declared a fixture method.
        bool localProvidedInit = assemblyInfo.AssemblyInitializeMethod is not null;
        bool localProvidedCleanup = assemblyInfo.AssemblyCleanupMethod is not null;

        if (localProvidedInit && localProvidedCleanup)
        {
            return;
        }

        foreach (Assembly candidate in EnumerateCandidateAssemblies(currentAssembly))
        {
            // Cheap presence check via metadata: CustomAttributeData does not invoke the attribute
            // constructor and so cannot trip on a typeof(...) argument whose target assembly fails
            // to resolve. We only need to know whether the marker is on the assembly; if it is, an
            // instantiation failure below becomes a real diagnostic instead of a silent drop.
            bool hasMarker;
            try
            {
                hasMarker = HasAssemblyFixtureProviderMarker(candidate);
            }
            catch (Exception ex)
            {
                if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsWarningEnabled)
                {
                    PlatformServiceProvider.Instance.AdapterTraceLogger.Warning(
                        "TypeCache: Exception occurred while probing AssemblyFixtureProviderAttribute metadata from assembly {0}. {1}",
                        SafeGetAssemblyName(candidate),
                        ex);
                }

                continue;
            }

            if (!hasMarker)
            {
                continue;
            }

            object[] markers = LoadProviderMarkers(candidate);

            if (markers is null || markers.Length == 0)
            {
                continue;
            }

            foreach (object marker in markers)
            {
                if (marker is not AssemblyFixtureProviderAttribute providerAttribute)
                {
                    continue;
                }

                Type? fixtureType = providerAttribute.FixtureType;
                if (fixtureType is null)
                {
                    continue;
                }

                ProcessProviderFixtureType(fixtureType, assemblyInfo, @this, localProvidedInit, localProvidedCleanup);
            }
        }
    }

    internal static object[] LoadProviderMarkers(Assembly candidate)
    {
        try
        {
            return PlatformServiceProvider.Instance.ReflectionOperations.GetCustomAttributes(candidate, typeof(AssemblyFixtureProviderAttribute));
        }
        catch (Exception ex)
        {
            // The marker is present (CustomAttributeData saw it) but the attribute cannot be
            // instantiated. This usually means the type referenced by typeof(...) cannot be
            // loaded. [AssemblyFixtureProvider] is explicit opt-in: silently dropping the
            // marker here would let assembly init/cleanup quietly disappear. Surface as a
            // standard MSTest diagnostic so the failure is visible to the user.
            string message = string.Format(
                CultureInfo.CurrentCulture,
                Resource.UTA_AssemblyFixtureProviderLoadFailed,
                SafeGetAssemblyName(candidate) ?? "<unknown>",
                ex.Message);
            throw new TypeInspectionException(message, ex);
        }
    }

    internal static void ProcessProviderFixtureType(
        Type fixtureType,
        TestAssemblyInfo assemblyInfo,
        TypeCache @this,
        bool localProvidedInit,
        bool localProvidedCleanup)
    {
        // Reject both open generics (e.g. typeof(MyFixture<>)) and closed generics
        // (e.g. typeof(MyFixture<int>)). The documented contract of
        // [AssemblyFixtureProvider] is that the fixture type must be non-generic;
        // ContainsGenericParameters alone would miss the closed case.
        if (fixtureType.IsGenericType)
        {
            string message = string.Format(CultureInfo.CurrentCulture, Resource.UTA_AssemblyFixtureProviderTypeIsGeneric, fixtureType.FullName);
            throw new TypeInspectionException(message);
        }

        CollectFixtureMethodsFromProviderType(fixtureType, assemblyInfo, @this, localProvidedInit, localProvidedCleanup);
    }

    internal static void CollectFixtureMethodsFromProviderType(
        Type fixtureType,
        TestAssemblyInfo assemblyInfo,
        TypeCache @this,
        bool localProvidedInit,
        bool localProvidedCleanup)
    {
        MethodInfo[] methods;
        try
        {
            methods = PlatformServiceProvider.Instance.ReflectionOperations.GetDeclaredMethods(fixtureType);
        }
        catch (Exception ex)
        {
            // [AssemblyFixtureProvider] is explicit opt-in: silently dropping the provider type
            // would let a missing dependency or metadata problem make assembly init/cleanup quietly
            // disappear. Surface as a standard MSTest diagnostic instead.
            string message = string.Format(
                CultureInfo.CurrentCulture,
                Resource.UTA_AssemblyFixtureProviderTypeReflectionFailed,
                fixtureType.FullName,
                ex.Message);
            throw new TypeInspectionException(message);
        }

        foreach (MethodInfo methodInfo in methods)
        {
            // Slots filled by the in-assembly pass (local declarations) are immutable — silently
            // skip provider methods that target them. Slots left empty are filled here; the
            // setters on TestAssemblyInfo throw UTA_ErrorMultiAssemblyInit / UTA_ErrorMultiAssemblyClean
            // if two providers contribute methods for the same slot, surfacing the conflict as a
            // standard MSTest diagnostic.
            if (!localProvidedInit && @this.IsAssemblyOrClassInitializeMethod<AssemblyInitializeAttribute>(methodInfo))
            {
                assemblyInfo.AssemblyInitializeMethod = methodInfo;
                assemblyInfo.AssemblyInitializeMethodTimeoutMilliseconds = @this.TryGetTimeoutInfo(methodInfo, FixtureKind.AssemblyInitialize);
            }
            else if (!localProvidedCleanup && @this.IsAssemblyOrClassCleanupMethod<AssemblyCleanupAttribute>(methodInfo))
            {
                assemblyInfo.AssemblyCleanupMethod = methodInfo;
                assemblyInfo.AssemblyCleanupMethodTimeoutMilliseconds = @this.TryGetTimeoutInfo(methodInfo, FixtureKind.AssemblyCleanup);
            }
        }
    }

    private static IEnumerable<Assembly> EnumerateCandidateAssemblies(Assembly currentAssembly)
    {
        // A consumer can register fixtures itself even when it opts out of searching references.
        yield return currentAssembly;
        if (!MSTestSettings.CurrentSettings.DiscoverReferencedAssemblyFixtureProviders)
        {
            yield break;
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<ProviderDiscoveryNode>();
        var metadataResolver = new ProviderDiscoveryMetadataResolver();
        visited.Add(currentAssembly.FullName ?? string.Empty);

        // Inspect references as metadata first: loading an unmarked library changes user-visible runtime state.
        queue.Enqueue(new(currentAssembly, GetProviderDiscoveryReferences(currentAssembly)));

        while (queue.Count > 0)
        {
            ProviderDiscoveryNode node = queue.Dequeue();
            Assembly referrer = node.Referrer;
            foreach (AssemblyName referenceName in node.References)
            {
                string? name = referenceName.Name;
                if (name is null || IsFrameworkAssemblyName(name) || !visited.Add(referenceName.FullName))
                {
                    continue;
                }

                string? path = metadataResolver.Resolve(referrer, referenceName);
                ProviderMetadataReadResult metadata = ProviderMetadataReadResult.NoMatchingImage;
                if (path is not null)
                {
                    metadata = TryReadProviderMetadata(path, referenceName, out bool hasMarker, out AssemblyName[] metadataReferences);
                    if (metadata == ProviderMetadataReadResult.Read && !hasMarker)
                    {
                        // Keep the nearest runtime referrer for eventual provider loading, but walk
                        // unmarked intermediaries using only their metadata.
                        queue.Enqueue(new(referrer, metadataReferences));
                        continue;
                    }
                }

                if (metadata == ProviderMetadataReadResult.NoMatchingImage && PlatformServiceProvider.Instance.AdapterTraceLogger.IsInfoEnabled)
                {
                    PlatformServiceProvider.Instance.AdapterTraceLogger.Info(
                        "TypeCache: No metadata path for referenced assembly {0}; using runtime resolution for AssemblyFixtureProvider discovery.",
                        referenceName.FullName);
                }

                Assembly? referenced = TryLoadReferencedAssembly(referrer, referenceName);
                if (referenced is null || referenced.IsDynamic)
                {
                    continue;
                }

                yield return referenced;
                queue.Enqueue(new(referenced, GetProviderDiscoveryReferences(referenced)));
            }
        }
    }

    private readonly struct ProviderDiscoveryNode(Assembly referrer, AssemblyName[] references)
    {
        public Assembly Referrer { get; } = referrer;

        public AssemblyName[] References { get; } = references;
    }

    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2026:Members attributed with RequiresUnreferencedCode may break when trimming", Justification = "AssemblyFixtureProvider discovery is best-effort and only walks references retained in the published assembly. Native AOT execution uses source-generated metadata and skips this reference walk.")]
    private static AssemblyName[] GetProviderDiscoveryReferences(Assembly assembly)
    {
        try
        {
            return assembly.GetReferencedAssemblies();
        }
        catch (Exception ex)
        {
            if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsWarningEnabled)
            {
                PlatformServiceProvider.Instance.AdapterTraceLogger.Warning(
                    "TypeCache: Exception occurred while enumerating referenced assemblies of {0} for AssemblyFixtureProvider discovery. {1}",
                    SafeGetAssemblyName(assembly),
                    ex);
            }

            return [];
        }
    }

    private static Assembly? TryLoadReferencedAssembly(Assembly referrer, AssemblyName referenceName)
    {
        try
        {
#if NET && !WINDOWS_UWP
            // Resolve through the same AssemblyLoadContext as the referrer so plugin-style hosts
            // (which place the test assembly in a non-default ALC) don't end up loading a second
            // copy of the provider library into the default ALC, which would cause assembly
            // fixtures to mutate static state on the wrong assembly instance.
            AssemblyLoadContext loadContext = AssemblyLoadContext.GetLoadContext(referrer) ?? AssemblyLoadContext.Default;
            return loadContext.LoadFromAssemblyName(referenceName);
#else
            _ = referrer;
            return Assembly.Load(referenceName);
#endif
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsWarningEnabled)
            {
                PlatformServiceProvider.Instance.AdapterTraceLogger.Warning(
                    "TypeCache: Could not load referenced assembly {0} for AssemblyFixtureProvider discovery. {1}",
                    referenceName.FullName,
                    ex);
            }

            return null;
        }
    }

    internal static bool IsFrameworkAssemblyName(string name)
        => name.StartsWith("System.", StringComparison.Ordinal)
            || name.Equals("System", StringComparison.Ordinal)
            || name.Equals("mscorlib", StringComparison.Ordinal)
            || name.Equals("netstandard", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.VisualStudio.TestPlatform", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.VisualStudio.TestTools", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.TestPlatform", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Testing.", StringComparison.Ordinal)
            || name.Equals("Microsoft.Testing.Platform", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.Win32.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.NET.", StringComparison.Ordinal)
            || name.Equals("Microsoft.CSharp", StringComparison.Ordinal)
            || name.StartsWith("MSTest.", StringComparison.Ordinal)
            || name.StartsWith("MSTestAdapter.", StringComparison.Ordinal);

    private static bool HasAssemblyFixtureProviderMarker(Assembly assembly)
    {
        // Compare on the attribute type's FullName so we don't trigger attribute construction
        // (and therefore don't depend on the typeof(...) argument being resolvable). This is
        // exactly the "is the marker present at all?" probe.
        string markerFullName = typeof(AssemblyFixtureProviderAttribute).FullName!;
        foreach (CustomAttributeData data in assembly.GetCustomAttributesData())
        {
            if (string.Equals(data.AttributeType.FullName, markerFullName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string? SafeGetAssemblyName(Assembly assembly)
    {
        try
        {
            return assembly.GetName().Name;
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException or SecurityException or NotSupportedException)
        // Stryker disable once Block: The covered name-read failure still yields the same null fallback.
        {
            return null;
        }
    }
}
