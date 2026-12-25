// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Collects aggregated telemetry data about MSTest API usage within a test session.
/// This data is used to understand which APIs are heavily used or unused to guide future investment.
/// </summary>
internal static class TelemetryCollector
{
    // Lazily evaluated opt-out flag. Mirrors the env-var checks performed by the adapter
    // (and by Microsoft.Testing.Platform's TelemetryManager) so the assertion hot path can
    // short-circuit when the user has opted out. Lazy<T> guarantees the env-var lookup
    // happens at most once per process.
    private static readonly Lazy<bool> IsEnabled = new(IsTelemetryEnabledFromEnvironment, LazyThreadSafetyMode.ExecutionAndPublication);

    private static ConcurrentDictionary<string, StrongBox<long>> s_assertionCallCounts = new();
    private static ConcurrentDictionary<string, StrongBox<long>> s_assertionFailureCounts = new();

    // Name of the last tracked assertion entered on this thread. Failure reporting happens on the
    // same thread as the assertion entry (except for async Throws, which re-sets it explicitly),
    // so this lets us attribute a failure to its public API without threading the name through
    // every internal failure helper.
    [ThreadStatic]
    private static string? s_currentAssertionName;

    /// <summary>
    /// Records that an assertion method was called. This is on the hot path of every assertion,
    /// so it is aggressively inlined and short-circuits when the user has opted out of telemetry
    /// via <c>TESTINGPLATFORM_TELEMETRY_OPTOUT</c> or <c>DOTNET_CLI_TELEMETRY_OPTOUT</c>.
    /// Non-fatal unexpected exceptions are swallowed so telemetry never alters user-visible
    /// test behavior.
    /// </summary>
    /// <param name="assertionName">The full name of the assertion (e.g. "Assert.AreEqual", "Assert.Contains").</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void TrackAssertionCall(string assertionName) =>
        TrackAssertionCall(assertionName, IsEnabled.Value);

#pragma warning disable RS0051 // Internal overload keeps unit tests independent from process-wide telemetry opt-out.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void TrackAssertionCall(string assertionName, bool isEnabled)
#pragma warning restore RS0051
    {
        if (!isEnabled)
        {
            return;
        }

        s_currentAssertionName = assertionName;
        Increment(s_assertionCallCounts, assertionName);
    }

    /// <summary>
    /// Sets the assertion that a subsequent <see cref="TrackAssertionFailure()"/> on this thread
    /// is attributed to, without counting a call. Used when a failure is reported after user code
    /// (that may itself call assertions) or an async continuation ran.
    /// </summary>
    /// <param name="assertionName">The full name of the assertion.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void SetCurrentAssertion(string assertionName) =>
        SetCurrentAssertion(assertionName, IsEnabled.Value);

#pragma warning disable RS0051 // Internal overload keeps unit tests independent from process-wide telemetry opt-out.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void SetCurrentAssertion(string assertionName, bool isEnabled)
#pragma warning restore RS0051
    {
        if (isEnabled)
        {
            s_currentAssertionName = assertionName;
        }
    }

    /// <summary>
    /// Records that the assertion last entered on this thread failed.
    /// </summary>
    internal static void TrackAssertionFailure() =>
        TrackAssertionFailure(IsEnabled.Value);

#pragma warning disable RS0051 // Internal overload keeps unit tests independent from process-wide telemetry opt-out.
    internal static void TrackAssertionFailure(bool isEnabled)
#pragma warning restore RS0051
    {
        if (!isEnabled)
        {
            return;
        }

        Increment(s_assertionFailureCounts, s_currentAssertionName ?? "Unknown");
    }

    /// <summary>
    /// Gets a snapshot of all assertion call counts and resets the counters.
    /// This is thread-safe but best-effort: it atomically swaps the dictionary and copies the old one.
    /// In-flight calls to <see cref="TrackAssertionCall(string)"/> that race with the swap may be lost.
    /// This is acceptable for telemetry where approximate counts are sufficient.
    /// </summary>
    /// <returns>A dictionary mapping assertion names to their (best-effort) call counts.</returns>
    internal static Dictionary<string, long> DrainAssertionCallCounts()
        => Drain(ref s_assertionCallCounts);

    /// <summary>
    /// Gets a snapshot of all assertion failure counts (keyed by assertion name) and resets the counters.
    /// Same best-effort semantics as <see cref="DrainAssertionCallCounts"/>.
    /// </summary>
    /// <returns>A dictionary mapping assertion names to their (best-effort) failure counts.</returns>
    internal static Dictionary<string, long> DrainAssertionFailureCounts()
        => Drain(ref s_assertionFailureCounts);

    private static void Increment(ConcurrentDictionary<string, StrongBox<long>> counts, string key)
    {
        try
        {
            StrongBox<long> counter = counts.GetOrAdd(key, static _ => new StrongBox<long>());
            Interlocked.Increment(ref counter.Value);
        }
        catch (Exception ex) when (
            // Stryker disable once Logical : GetOrAdd and Interlocked.Increment cannot throw any of these exception types here, so the filter is never evaluated.
            ex is not OutOfMemoryException
            and not StackOverflowException
            and not AccessViolationException
            and not AppDomainUnloadedException
            and not BadImageFormatException
            and not CannotUnloadAppDomainException
            and not InvalidProgramException
            and not ThreadAbortException)
        {
            // Telemetry must never affect test outcomes.
        }
    }

    private static Dictionary<string, long> Drain(ref ConcurrentDictionary<string, StrongBox<long>> counts)
    {
        ConcurrentDictionary<string, StrongBox<long>> old = Interlocked.Exchange(
            ref counts,
            new ConcurrentDictionary<string, StrongBox<long>>());
        var snapshot = new Dictionary<string, long>(old.Count);
        foreach ((string assertionName, StrongBox<long> counter) in old)
        {
            long count = Volatile.Read(ref counter.Value);

            // Counters are only ever incremented, so a non-zero count is positive; zero only exists in the race
            // window between GetOrAdd and Increment.
            if (count != 0)
            {
                snapshot[assertionName] = count;
            }
        }

        return snapshot;
    }

#pragma warning disable RS0051 // Internal for unit tests; the production path evaluates it once through IsEnabled.
    internal /* for testing purposes */ static bool IsTelemetryEnabledFromEnvironment()
#pragma warning restore RS0051
    {
        try
        {
            string? telemetryOptOut = Environment.GetEnvironmentVariable("TESTINGPLATFORM_TELEMETRY_OPTOUT");
            if (string.Equals(telemetryOptOut, "1", StringComparison.Ordinal) ||
                string.Equals(telemetryOptOut, "true", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string? cliTelemetryOptOut = Environment.GetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT");
            return !string.Equals(cliTelemetryOptOut, "1", StringComparison.Ordinal)
                && !string.Equals(cliTelemetryOptOut, "true", StringComparison.OrdinalIgnoreCase);
        }

        // Reading environment variables only throws under partial trust, which tests cannot simulate.
        // Stryker disable once Block,Boolean : See above.
        catch
        {
            // If we cannot read environment variables (e.g. partial-trust scenarios), treat
            // that as opted out — telemetry must never affect test behavior.
            return false;
        }
    }
}
