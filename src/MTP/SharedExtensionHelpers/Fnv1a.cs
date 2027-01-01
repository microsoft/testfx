// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Extensions;

#pragma warning disable RS0051 // Shared implementation details are compiled into multiple extension assemblies.

/// <summary>
/// The 64-bit FNV-1a primitive shared by the report extensions' deterministic ids and fingerprints. Callers keep
/// their own seeds, lane count, and folding order; only the constants and the per-value step are shared, so a
/// change here changes every persisted identifier that is derived from it.
/// </summary>
internal static class Fnv1a
{
    /// <summary>
    /// The 64-bit FNV prime.
    /// </summary>
    internal const ulong Prime = 1099511628211UL;

    /// <summary>
    /// The 64-bit FNV offset basis.
    /// </summary>
    internal const ulong OffsetBasis = 14695981039346656037UL;

    /// <summary>
    /// Folds <paramref name="value"/> into <paramref name="hash"/> with one FNV-1a step.
    /// </summary>
    internal static ulong Update(ulong hash, ulong value)
        => unchecked((hash ^ value) * Prime);
}

#pragma warning restore RS0051
