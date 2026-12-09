// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Identifies the kind of fixture scope reported to <see cref="GlobalFixtureScopeStartingAttribute"/> and
/// <see cref="GlobalFixtureScopeCompletedAttribute"/> methods.
/// </summary>
/// <remarks>
/// This API is experimental. It may change, break, or be removed at any time without notice.
/// </remarks>
[Experimental("MSTESTEXP", UrlFormat = "https://aka.ms/mstest/diagnostics#{0}")]
public enum FixtureScopeKind
{
    /// <summary>
    /// The assembly initialization scope.
    /// </summary>
    AssemblyInitialize,

    /// <summary>
    /// The assembly cleanup scope.
    /// </summary>
    AssemblyCleanup,

    /// <summary>
    /// A class initialization scope.
    /// </summary>
    ClassInitialize,

    /// <summary>
    /// A class cleanup scope.
    /// </summary>
    ClassCleanup,
}
