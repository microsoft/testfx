// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.Capabilities.TestFramework;

/// <summary>
/// A capability declaring that the test framework can execute an explicit, ordered list of tests one at a time.
/// This is used by extensions that replay a recorded sequence of tests, for example to reproduce an
/// order-dependent failure.
/// </summary>
/// <remarks>
/// <para>
/// When <see cref="IsSupported"/> is <see langword="true"/> and an extension has called <see cref="Enable"/>, the test
/// framework must execute every subsequent run request whose filter is a
/// <see cref="Requests.TestNodeUidListFilter"/> serially, without running two tests concurrently, in the order of
/// <see cref="Requests.TestNodeUidListFilter.TestNodeUids"/>. Extensions call <see cref="Enable"/> no later than the
/// test session starting callbacks (<c>ITestSessionLifetimeHandler.OnTestSessionStartingAsync</c>), which run before
/// the framework receives its first run request, so a framework must read the activation when it handles a run
/// request rather than when it is created. Ordering settings such as randomization or ordering by
/// name do not apply. Tests are not reordered to satisfy dependencies between tests. Run requests with other filters
/// keep the framework's usual behavior.
/// </para>
/// <para>
/// When the capability is not provided, or <see cref="IsSupported"/> is <see langword="false"/>, extensions must not
/// assume any execution order for a <see cref="Requests.TestNodeUidListFilter"/>; the list is only a selection.
/// </para>
/// <para>
/// This API is experimental. It may change, break, or be removed at any time without notice.
/// </para>
/// </remarks>
[Experimental("TPEXP", UrlFormat = "https://aka.ms/testingplatform/diagnostics#{0}")]
public interface IOrderedTestExecutionCapability : ITestFrameworkCapability
{
    /// <summary>
    /// Gets a value indicating whether the test framework supports executing an ordered list of tests serially.
    /// </summary>
    bool IsSupported { get; }

    /// <summary>
    /// Requests ordered, serial execution of <see cref="Requests.TestNodeUidListFilter"/> run requests for the
    /// current test session.
    /// </summary>
    void Enable();
}
