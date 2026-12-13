// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Describes an assembly-level or class-level fixture scope reported to <see cref="GlobalFixtureScopeStartingAttribute"/>
/// and <see cref="GlobalFixtureScopeCompletedAttribute"/> methods.
/// </summary>
/// <remarks>
/// This API is experimental. It may change, break, or be removed at any time without notice.
/// </remarks>
[Experimental("MSTESTEXP", UrlFormat = "https://aka.ms/mstest/diagnostics#{0}")]
public sealed class FixtureScopeContext
{
    internal FixtureScopeContext(FixtureScopeKind kind, string assemblyName, string? className, Guid scopeId, Exception? exception)
    {
        Kind = kind;
        AssemblyName = assemblyName;
        ClassName = className;
        ScopeId = scopeId;
        Exception = exception;
    }

    /// <summary>
    /// Gets the kind of fixture scope.
    /// </summary>
    public FixtureScopeKind Kind { get; }

    /// <summary>
    /// Gets the full name of the test assembly that owns the scope.
    /// </summary>
    public string AssemblyName { get; }

    /// <summary>
    /// Gets the fully qualified name of the test class for class-level scopes, or <see langword="null"/> for assembly-level scopes.
    /// </summary>
    public string? ClassName { get; }

    /// <summary>
    /// Gets an identifier shared by the starting and completed notifications of the same scope.
    /// </summary>
    public Guid ScopeId { get; }

    /// <summary>
    /// Gets the exception that made the fixture fail, when reported to a completed notification; otherwise <see langword="null"/>.
    /// </summary>
    public Exception? Exception { get; }
}
