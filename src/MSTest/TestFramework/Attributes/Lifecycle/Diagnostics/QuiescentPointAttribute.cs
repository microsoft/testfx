// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Marks a method that MSTest invokes at a quiescent point: after every <see cref="TestInterval"/> completed tests,
/// the scheduler stops admitting tests, waits until every admitted test and its class or assembly fixture work has
/// completed, invokes the method, and then resumes scheduling.
/// The method to which this attribute is applied must be public, static, non-generic, have a single parameter of type
/// <see cref="TestContext"/>, and return void, a Task, or a ValueTask.
/// </summary>
/// <remarks>
/// <para>
/// Use a quiescent point to sample or reset shared process state (for example, static caches or environment variables)
/// without racing with concurrently running tests. Exceptions thrown by the method are reported as warnings and do not
/// fail any test.
/// </para>
/// <para>
/// This API is experimental. It may change, break, or be removed at any time without notice.
/// </para>
/// </remarks>
[Experimental("MSTESTEXP", UrlFormat = "https://aka.ms/mstest/diagnostics#{0}")]
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
public sealed class QuiescentPointAttribute : Attribute
{
    /// <summary>
    /// Initializes a new instance of the <see cref="QuiescentPointAttribute"/> class.
    /// </summary>
    /// <param name="testInterval">The number of completed tests between two quiescent points. Values less than or equal to zero disable the quiescent point.</param>
    public QuiescentPointAttribute(int testInterval)
        => TestInterval = testInterval;

    /// <summary>
    /// Gets the number of completed tests between two quiescent points.
    /// </summary>
    public int TestInterval { get; }
}
