// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if NETFRAMEWORK
using System.Data;
using System.Data.Common;
#endif

using System.ComponentModel;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Used to store information that is provided to unit tests.
/// </summary>
[SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "The cancellation source is intentionally not disposed, as documented on CancellationTokenSource.")]
public abstract class TestContext
{
    private static readonly AsyncLocal<TestContext?> CurrentContext = new();
    private readonly AsyncLocal<Guid?> _testAttemptId = new();

    /// <summary>
    /// Gets the current <see cref="TestContext"/> instance.
    /// </summary>
    /// <remarks>
    /// This property returns the context for the currently executing test. When accessed outside of a test execution,
    /// it returns <see langword="null"/>.
    /// <para>
    /// This API is experimental. It may change, break, or be removed at any time without notice.
    /// </para>
    /// </remarks>
    [Experimental("MSTESTEXP", UrlFormat = "https://aka.ms/mstest/diagnostics#{0}")]
    public static TestContext? Current
    {
        get => CurrentContext.Value;
        internal set => CurrentContext.Value = value;
    }

    internal static readonly string FullyQualifiedTestClassNameLabel = nameof(FullyQualifiedTestClassName);
    internal static readonly string TestNameLabel = nameof(TestName);
    internal static readonly string TestRunDirectoryLabel = nameof(TestRunDirectory);
    internal static readonly string DeploymentDirectoryLabel = nameof(DeploymentDirectory);
    internal static readonly string ResultsDirectoryLabel = nameof(ResultsDirectory);
    internal static readonly string TestRunResultsDirectoryLabel = nameof(TestRunResultsDirectory);
    internal static readonly string TestResultsDirectoryLabel = nameof(TestResultsDirectory);

    /// <summary>
    /// Gets test properties for a test.
    /// </summary>
    public abstract IDictionary<string, object?> Properties { get; }

    /// <summary>
    /// Gets or sets the cancellation token source. This token source is canceled when test times out. Also when explicitly canceled the test will be aborted.
    /// </summary>
    // Disposing isn't important per https://github.com/dotnet/runtime/issues/29970#issuecomment-717840778
    [EditorBrowsable(EditorBrowsableState.Never)]
    public virtual CancellationTokenSource CancellationTokenSource { get; protected internal set; } = new();

    /// <summary>
    /// Gets the cancellation token. This token is canceled when test times out. Also when explicitly canceled the test will be aborted.
    /// </summary>
    public CancellationToken CancellationToken => CancellationTokenSource.Token;

    /// <summary>
    /// Gets or sets the test data for the test method being executed.
    /// </summary>
    public object?[]? TestData { get; protected set; }

    /// <summary>
    /// Gets or sets the test display name for the test method being executed.
    /// </summary>
    public string? TestDisplayName { get; protected set; }

#if NETFRAMEWORK
    /// <summary>
    /// Gets the current data row when test is used for data driven testing.
    /// </summary>
    public abstract DataRow? DataRow { get; }

    /// <summary>
    /// Gets current data connection row when test is used for data driven testing.
    /// </summary>
    public abstract DbConnection? DataConnection { get; }
#endif

    #region Test run deployment directories

    /// <summary>
    /// Gets the top-level directory for the test run, under which deployed files and result files are stored.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the root of the layout used by the other deployment directory properties. A typical run produces:
    /// </para>
    /// <code>
    /// &lt;solution&gt;\TestResults\&lt;run-guid&gt;        // TestRunDirectory
    ///     \In                                  // ResultsDirectory and TestResultsDirectory
    ///         \&lt;MachineName&gt;                    // TestRunResultsDirectory
    ///     \Out                                 // DeploymentDirectory
    /// </code>
    /// <para>
    /// On modern .NET, this directory is created when deployment is enabled even if the run has no deployment items.
    /// Set <c>mstest:deployment:createDirectoriesWithoutDeploymentItems</c> to <see langword="false"/> to restore
    /// the v4 behavior for runs without deployment items.
    /// </para>
    /// <para>
    /// UWP and WinUI test hosts do not support deployment directories. All test-run directory
    /// properties return <see langword="null"/> in those hosts, even if a same-named property is present in <see cref="Properties"/>.
    /// </para>
    /// </remarks>
    public virtual string? TestRunDirectory => GetProperty<string>(TestRunDirectoryLabel);

    /// <summary>
    /// Gets the directory for files deployed for the test run (the "Out" directory). This is typically the <c>Out</c> subdirectory of <see cref="TestRunDirectory"/>.
    /// </summary>
    /// <remarks>
    /// When app domains are disabled, this can instead point at the test assembly directory.
    /// Returns <see langword="null"/> in UWP and WinUI test hosts.
    /// </remarks>
    public virtual string? DeploymentDirectory => GetProperty<string>(DeploymentDirectoryLabel);

    /// <summary>
    /// Gets the base directory for results from the test run (the "In" directory). This is typically the <c>In</c> subdirectory of <see cref="TestRunDirectory"/>.
    /// </summary>
    /// <remarks>
    /// In the current implementation this returns the same path as <see cref="TestResultsDirectory"/> (the <c>In</c> directory).
    /// When run directory information is unavailable, the platform services layer can fall back to the application base directory.
    /// Returns <see langword="null"/> in UWP and WinUI test hosts.
    /// </remarks>
    public virtual string? ResultsDirectory => GetProperty<string>(ResultsDirectoryLabel);

    /// <summary>
    /// Gets the per-machine directory for test run result files. This is the <c>&lt;MachineName&gt;</c> subdirectory of <see cref="ResultsDirectory"/>
    /// (i.e. <c>In\&lt;MachineName&gt;</c>).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Despite the similar names, this directory is typically a <b>child</b> of <see cref="TestResultsDirectory"/>, not the other way around.
    /// For example, with <see cref="ResultsDirectory"/> set to <c>...\In</c> on a machine named <c>BUILD01</c>:
    /// </para>
    /// <code>
    /// TestResultsDirectory    => ...\In
    /// TestRunResultsDirectory => ...\In\BUILD01
    /// </code>
    /// <para>
    /// When run directory information is unavailable, the platform services layer can return the same path for both properties.
    /// UWP and WinUI test hosts return <see langword="null"/>.
    /// </para>
    /// </remarks>
    public virtual string? TestRunResultsDirectory => GetProperty<string>(TestRunResultsDirectoryLabel);

    /// <summary>
    /// Gets the directory for test result files (the "In" directory). This is the same path as <see cref="ResultsDirectory"/>
    /// and is typically the parent of <see cref="TestRunResultsDirectory"/>. When run directory information is unavailable,
    /// the platform services layer can return the same path for both properties.
    /// UWP and WinUI test hosts return <see langword="null"/>.
    /// </summary>
    public virtual string? TestResultsDirectory => GetProperty<string>(TestResultsDirectoryLabel);

    /// <summary>
    /// Gets a temporary directory unique to the currently executing test.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The directory is created on first access (lazily) and is unique to the currently executing
    /// test, including each data-driven case of a <c>[DataRow]</c>/<c>[DynamicData]</c> method.
    /// Because every test (and every data case) gets its own directory, tests can write to it
    /// concurrently without any coordination — even when the assembly runs in parallel.
    /// </para>
    /// <para>
    /// This is a *per-test* directory, so it returns <see langword="null"/> when accessed outside of
    /// a test — for example from <c>[AssemblyInitialize]</c>, <c>[ClassInitialize]</c>,
    /// <c>[ClassCleanup]</c>, or <c>[AssemblyCleanup]</c> — where there is no single owning test.
    /// </para>
    /// <para>
    /// UWP and WinUI test hosts do not provide this directory and always return <see langword="null"/>.
    /// </para>
    /// <para>
    /// The directory is deleted automatically when the test passes and retained when the test
    /// fails, so a failed test's artifacts remain available for inspection. Retention of all
    /// directories (including passing tests) can be forced for debugging via the
    /// <c>MSTEST_TEST_TEMP_DIRECTORY_RETAIN</c> environment variable. A passing test's directory is
    /// also retained when the test registers a file inside it as a result attachment via
    /// <see cref="AddResultFile(string)"/>, since the host collects that attachment after the test
    /// completes.
    /// </para>
    /// <para>
    /// Unlike <see cref="TestRunDirectory"/>, <see cref="DeploymentDirectory"/>,
    /// <see cref="ResultsDirectory"/>, <see cref="TestRunResultsDirectory"/>, and
    /// <see cref="TestResultsDirectory"/> — which are shared across tests for the whole run — this
    /// directory is private scratch space owned by a single test. Use it for files a test needs to
    /// write during execution; use the result directories for files that should be collected as
    /// run artifacts.
    /// </para>
    /// <para>
    /// On Windows the returned path is kept short enough to reserve roughly 80 characters of
    /// headroom under the classic <c>MAX_PATH</c> (260) limit for the files the test itself writes,
    /// so ordinary relative paths created inside it will not overflow <c>MAX_PATH</c>. The feature
    /// targets the 260-character limit and does not rely on long-path opt-in
    /// (<c>LongPathsEnabled</c> / the <c>\\?\</c> prefix), which is not guaranteed to be enabled and
    /// is often not honored by external tools. If the run's results directory is too deep to preserve
    /// that headroom, or cannot be written to (for example a read-only output directory), the
    /// directory is created under the system temporary directory instead.
    /// </para>
    /// </remarks>
    public virtual string? TestTempDirectory => null;

    #endregion

    /// <summary>
    /// Gets the Fully-qualified name of the class containing the test method currently being executed.
    /// </summary>
    public virtual string FullyQualifiedTestClassName => GetProperty<string>(FullyQualifiedTestClassNameLabel)
        ?? throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, FrameworkMessages.InvalidAccessToTestContextProperty, nameof(FullyQualifiedTestClassName)));

    /// <summary>
    /// Gets the name of the test method currently being executed.
    /// </summary>
    public virtual string TestName => GetProperty<string>(TestNameLabel)
        ?? throw new InvalidOperationException(string.Format(CultureInfo.InvariantCulture, FrameworkMessages.InvalidAccessToTestContextProperty, nameof(TestName)));

    /// <summary>
    /// Gets the current test outcome.
    /// </summary>
    public virtual UnitTestOutcome CurrentTestOutcome => UnitTestOutcome.Unknown;

    /// <summary>
    /// Gets or sets the exception that occurred in the TestInitialize or TestMethod steps.
    /// </summary>
    /// <remarks>
    /// The property is always <c>null</c> when accessed during the TestInitialize or TestMethod steps.
    /// </remarks>
    public Exception? TestException { get; protected set; }

    /// <summary>
    /// Gets the current attempt of the test run. This property is relevant when
    /// using <see cref="RetryAttribute"/> (or any implementation of <see cref="RetryBaseAttribute"/>).
    /// On the first run, this property is set to 1.
    /// On subsequent retries, the value is incremented.
    /// </summary>
    public int TestRunCount { get; internal set; }

    /// <summary>
    /// Gets the unique identity of the current test invocation, including its initialization and cleanup.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each data row and retry receives a new identity, even when display names are identical.
    /// Use <see cref="TestRunCount"/> for the one-based in-process retry attempt number.
    /// Returns <see langword="null"/> outside a test invocation, in assembly or class lifecycle methods,
    /// or when the adapter does not provide attempt identity.
    /// </para>
    /// <para>
    /// The identity flows with the execution context and remains associated with continuations from that
    /// invocation; its presence does not indicate that the invocation is still running. Capture and pass
    /// the value explicitly when suppressing execution-context flow or using unsafe work queues.
    /// </para>
    /// <para>
    /// This API is experimental. It may change, break, or be removed at any time without notice.
    /// </para>
    /// </remarks>
    [Experimental("MSTESTEXP", UrlFormat = "https://aka.ms/mstest/diagnostics#{0}")]
    public Guid? TestAttemptId
    {
        get => _testAttemptId.Value;
        internal set => _testAttemptId.Value = value;
    }

    /// <summary>
    /// Adds a file name to the list in TestResult.ResultFileNames.
    /// </summary>
    /// <param name="fileName">
    /// The file Name.
    /// </param>
    public abstract void AddResultFile(string fileName);

    /// <summary>
    /// Used to write trace messages while the test is running.
    /// </summary>
    /// <param name="message">formatted message string.</param>
    public abstract void Write(string? message);

    /// <summary>
    /// Used to write trace messages while the test is running.
    /// </summary>
    /// <param name="format">format string.</param>
    /// <param name="args">the arguments.</param>
    public abstract void Write(string format, params object?[] args);

    /// <summary>
    /// Used to write trace messages while the test is running.
    /// </summary>
    /// <param name="message">formatted message string.</param>
    public abstract void WriteLine(string? message);

    /// <summary>
    /// Used to write trace messages while the test is running.
    /// </summary>
    /// <param name="format">format string.</param>
    /// <param name="args">the arguments.</param>
    public abstract void WriteLine(string format, params object?[] args);

    /// <summary>
    /// Used to write trace messages while the test is running.
    /// </summary>
    /// <param name="messageLevel">The message level.</param>
    /// <param name="message">The message.</param>
    public abstract void DisplayMessage(MessageLevel messageLevel, string message);

    private T? GetProperty<T>(string name)
        where T : class
    {
        // Stryker disable once all : debug-only invariant; DebugEx.Assert is compiled out of release builds.
        DebugEx.Assert(Properties is not null, "Properties is null");

        // Use TryGetValue rather than the indexer so a missing key returns null instead of throwing,
        // regardless of the IDictionary implementation a custom subclass provides.
        // Stryker disable once Block : TryGetValue leaves propertyValue null on a miss, and the code below also returns null for it.
        if (!Properties.TryGetValue(name, out object? propertyValue))
        {
            return null;
        }

        // If propertyValue has a value, but it's not the right type
        if (propertyValue is not null and not T)
        {
            Debug.Fail("How did an invalid value get in here?");
            throw new InvalidCastException(string.Format(CultureInfo.CurrentCulture, FrameworkMessages.InvalidPropertyType, name, propertyValue.GetType(), typeof(T)));
        }

        return (T?)propertyValue;
    }
}
