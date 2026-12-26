// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface.ObjectModel;

using UTF = Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;

/// <summary>
/// The main service provider class that exposes all the platform services available.
/// </summary>
internal sealed class PlatformServiceProvider : IPlatformServiceProvider
{
    private int _isGracefulStopRequested;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlatformServiceProvider"/> class - a singleton.
    /// </summary>
    private PlatformServiceProvider()
    {
    }

    /// <summary>
    /// Gets an instance to the platform service validator for data sources for tests.
    /// </summary>
    [field: AllowNull]
    [field: MaybeNull]
    [AllowNull]
    public ITestDataSource TestDataSource
    {
        get => field ??= new TestDataSource();
        private set;
    }

    /// <summary>
    /// Gets an instance to the platform service for file operations.
    /// </summary>
    [field: AllowNull]
    [field: MaybeNull]
    [AllowNull]
    public IFileOperations FileOperations
    {
        get => field ??= new FileOperations();
        private set;
    }

    /// <summary>
    /// Gets or sets an instance to the platform service for trace logging.
    /// </summary>
    public ITraceLogger AdapterTraceLogger
    {
        get => field ??= NopTraceLogger.Instance;
        set;
    }

    /// <summary>
    /// Gets an instance of the test deployment service.
    /// </summary>
    [field: AllowNull]
    [field: MaybeNull]
    [AllowNull]
    public ITestDeployment TestDeployment
    {
#if WINDOWS_UWP
        get => field ??= new UnsupportedTestDeployment();
#else
        get => field ??= CreateTestDeployment();
#endif
        private set;
    }

#if !WINDOWS_UWP
    private static ITestDeployment CreateTestDeployment()
    {
        // Kept as an if statement so only the UI-only branch is excluded from mutation testing.
#pragma warning disable IDE0046 // Convert to conditional expression
        // Stryker disable once Block,Statement: Only UI application model builds take this branch, and they are not mutation tested.
        if (!AppModelCapabilities.SupportsDeployment)
        {
            return new UnsupportedTestDeployment();
        }
#pragma warning restore IDE0046 // Convert to conditional expression

        return new TestDeployment();
    }
#endif

    /// <summary>
    /// Gets an instance to the platform service for a Settings Provider.
    /// </summary>
    [field: AllowNull]
    [field: MaybeNull]
    [AllowNull]
    public ISettingsProvider SettingsProvider
    {
        get => field ??= new MSTestSettingsProvider();
        private set;
    }

    /// <summary>
    /// Gets an instance to the platform service for thread operations.
    /// </summary>
    [field: AllowNull]
    [field: MaybeNull]
    [AllowNull]
    public IThreadOperations ThreadOperations
    {
        get => field ??= new ThreadOperations();
        private set;
    }

    /// <summary>
    /// Gets an instance to the platform service for reflection operations specific to a platform.
    /// </summary>
    [field: AllowNull]
    [field: MaybeNull]
    [AllowNull]
    public IReflectionOperations ReflectionOperations
    {
        get => field ??= new ReflectionOperations();
        private set;
    }

    /// <summary>
    /// Gets or sets an instance to the platform service for cancellation token supporting cancellation of a test run.
    /// </summary>
    public TestRunCancellationToken? TestRunCancellationToken { get; set; }

    public bool IsGracefulStopRequested
    {
        get => Volatile.Read(ref _isGracefulStopRequested) != 0;
        set => Volatile.Write(ref _isGracefulStopRequested, value ? 1 : 0);
    }

    /// <summary>
    /// Gets or sets the instance for the platform service.
    /// </summary>
    [field: AllowNull]
    [field: MaybeNull]
    [AllowNull]
    internal static IPlatformServiceProvider Instance
    {
        get => field ??= new PlatformServiceProvider();
        set;
    }

    /// <summary>
    /// Creates an instance to the platform service for a test source host.
    /// </summary>
    /// <param name="source">
    /// The source.
    /// </param>
    /// <param name="settingsXml">
    /// The run Settings for the session.
    /// </param>
    /// <returns>
    /// Returns the host for the source provided.
    /// </returns>
    public ITestSourceHost CreateTestSourceHost(
        string source,
        string? settingsXml)
    {
        var testSourceHost = new TestSourceHost(source, settingsXml);
        testSourceHost.SetupHost();

        return testSourceHost;
    }

    /// <summary>
    /// Gets the TestContext object for a platform.
    /// </summary>
    /// <param name="testMethod">
    /// The test method.
    /// </param>
    /// <param name="testClassFullName">
    /// The test class full name.
    /// </param>
    /// <param name="properties">
    /// The default set of properties the test context needs to be filled with.
    /// </param>
    /// <param name="messageLogger">The message logger.</param>
    /// <param name="outcome">The test outcome.</param>
    /// <returns>
    /// The <see cref="ITestContext"/> instance.
    /// </returns>
    /// <remarks>
    /// This was required for compatibility reasons since the TestContext object that the V1 adapter had for desktop is not .Net Core compliant.
    /// </remarks>
    public ITestContext GetTestContext(ITestMethod? testMethod, string? testClassFullName, IDictionary<string, object?> properties, IAdapterMessageLogger messageLogger, UTF.UnitTestOutcome outcome)
    {
        var testContextImplementation = new TestContextImplementation(testMethod, testClassFullName, properties, messageLogger, TestRunCancellationToken);
        testContextImplementation.SetOutcome(outcome);
        return testContextImplementation;
    }

    /// <summary>
    /// Swaps the cached <see cref="ReflectionOperations"/> and <see cref="FileOperations"/>
    /// instances for the source-generator-backed implementations. Used by
    /// <see cref="Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration.ReflectionMetadataHook"/>.
    /// </summary>
    internal void SetSourceGeneratedOperations(IReflectionOperations reflectionOperations, IFileOperations fileOperations)
    {
        ReflectionOperations = reflectionOperations ?? throw new ArgumentNullException(nameof(reflectionOperations));
        FileOperations = fileOperations ?? throw new ArgumentNullException(nameof(fileOperations));
    }
}
