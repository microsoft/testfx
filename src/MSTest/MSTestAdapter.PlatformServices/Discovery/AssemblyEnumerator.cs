// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

// Note: System.Runtime.Serialization is intentionally unconditional — SerializationException is caught
// outside the #if NETFRAMEWORK block (see catch in EnumerateAssembly).
using System.Runtime.Serialization;
#if NETFRAMEWORK
using System.Security;
#endif

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.VisualStudio.TestTools.UnitTesting.Internal;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Discovery;

/// <summary>
/// Enumerates through all types in the assembly in search of valid test methods.
/// </summary>
[SuppressMessage("Performance", "CA1852: Seal internal types", Justification = "Overrides required for testability")]
internal class AssemblyEnumerator
#if NETFRAMEWORK
    : MarshalByRefObject
#endif
{
    /// <summary>
    /// Helper for reflection API's.
    /// </summary>
    private static readonly ReflectHelper ReflectHelper = ReflectHelper.Instance;

    /// <summary>
    /// Type cache.
    /// </summary>
    private readonly TypeCache _typeCache = new(ReflectHelper);

    /// <summary>
    /// Initializes a new instance of the <see cref="AssemblyEnumerator"/> class.
    /// </summary>
    public AssemblyEnumerator()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AssemblyEnumerator"/> class.
    /// </summary>
    /// <param name="settings">The settings for the session.</param>
    /// <remarks>Use this constructor when creating this object in a new app domain so the settings for this app domain are set.</remarks>
    public AssemblyEnumerator(MSTestSettings settings) =>
        // Populate the settings into the domain(Desktop workflow) performing discovery.
        // This would just be resetting the settings to itself in non desktop workflows.
        MSTestSettings.PopulateSettings(settings);

#if NETFRAMEWORK
    /// <summary>
    /// Returns object to be used for controlling lifetime, null means infinite lifetime.
    /// </summary>
    /// <returns>
    /// The <see cref="object"/>.
    /// </returns>
    [SecurityCritical]
    public override object? InitializeLifetimeService() => null;
#endif

    /// <summary>
    /// Enumerates through all types in the assembly in search of valid test methods.
    /// </summary>
    /// <param name="assemblyFileName">The assembly file name.</param>
    /// <param name="mustSerialize">Flag set to true when parameterized test data must be serialized.</param>
    /// <returns>A collection of Test Elements.</returns>
    internal AssemblyEnumerationResult EnumerateAssembly(string assemblyFileName, bool mustSerialize)
        => EnumerateAssembly(assemblyFileName, mustSerialize, useGeneratedDescriptors: false);

    /// <summary>
    /// Enumerates through all types in the assembly in search of valid test methods.
    /// </summary>
    /// <param name="assemblyFileName">The assembly file name.</param>
    /// <param name="mustSerialize">Flag set to true when parameterized test data must be serialized.</param>
    /// <param name="useGeneratedDescriptors">Whether native MTP discovery may consume complete source-generated descriptors.</param>
    /// <returns>A collection of Test Elements.</returns>
    internal AssemblyEnumerationResult EnumerateAssembly(string assemblyFileName, bool mustSerialize, bool useGeneratedDescriptors)
        => EnumerateAssembly(assemblyFileName, mustSerialize, useGeneratedDescriptors, null, null);

    internal AssemblyEnumerationResult EnumerateAssembly(
        string assemblyFileName,
        bool mustSerialize,
        bool useGeneratedDescriptors,
        Type[]? types,
        Action<Type, IReadOnlyList<UnitTestElement>?>? typeObserver)
    {
        List<string> warnings = [];
        DebugEx.Assert(!StringEx.IsNullOrWhiteSpace(assemblyFileName), "Invalid assembly file name.");
        var tests = new List<UnitTestElement>();

        Assembly assembly = PlatformServiceProvider.Instance.FileOperations.LoadAssembly(assemblyFileName);

        types ??= GetTypes(assembly);
        bool discoverInternals = ReflectHelper.HasDiscoverInternalsAttribute(assembly);

        TestDataSourceUnfoldingStrategy dataSourcesUnfoldingStrategy = ReflectHelper.GetTestDataSourceOptions(assembly)?.UnfoldingStrategy switch
        {
            // When strategy is auto we want to unfold
            TestDataSourceUnfoldingStrategy.Auto => TestDataSourceUnfoldingStrategy.Unfold,
            // When strategy is set, let's use it
            { } value => value,
            // When the attribute is not set, let's look at the legacy attribute
            null => ReflectHelper.GetTestDataSourceDiscoveryOption(assembly) switch
            {
                TestDataSourceDiscoveryOption.DuringExecution => TestDataSourceUnfoldingStrategy.Fold,
                _ => TestDataSourceUnfoldingStrategy.Unfold,
            },
        };

        foreach (Type type in types)
        {
            typeObserver?.Invoke(type, null);
            List<UnitTestElement> testsInType = DiscoverTestsInType(assemblyFileName, type, warnings, discoverInternals,
                dataSourcesUnfoldingStrategy, mustSerialize, useGeneratedDescriptors);
            typeObserver?.Invoke(type, testsInType);
            tests.AddRange(testsInType);
        }

        return new AssemblyEnumerationResult(tests, warnings);
    }

    /// <summary>
    /// Gets the types defined in an assembly.
    /// </summary>
    /// <param name="assembly">The reflected assembly.</param>
    /// <returns>Gets the types defined in the provided assembly.</returns>
    internal static Type[] GetTypes(Assembly assembly)
    {
        try
        {
            return PlatformServiceProvider.Instance.ReflectionOperations.GetDefinedTypes(assembly);
        }
        catch (ReflectionTypeLoadException ex)
        {
            if (ex.LoaderExceptions is not null)
            {
                if (ex.LoaderExceptions.Length == 1 && ex.LoaderExceptions[0] is { } singleLoaderException)
                {
                    // This exception might be more clear than the ReflectionTypeLoadException, so we throw it.
                    throw singleLoaderException;
                }

                // If we have multiple loader exceptions, we log them all as errors, and then throw the original exception.
                foreach (Exception? loaderEx in ex.LoaderExceptions)
                {
                    if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsErrorEnabled)
                    {
                        PlatformServiceProvider.Instance.AdapterTraceLogger.Error("{0}", loaderEx);
                    }
                }
            }

            throw;
        }
    }

    /// <summary>
    /// Returns an instance of the <see cref="TypeEnumerator"/> class.
    /// </summary>
    /// <param name="type">The type to enumerate.</param>
    /// <param name="assemblyFileName">The reflected assembly name.</param>
    /// <param name="discoverInternals">True to discover test classes which are declared internal in
    /// addition to test classes which are declared public.</param>
    /// <returns>a TypeEnumerator instance.</returns>
    internal virtual TypeEnumerator GetTypeEnumerator(Type type, string assemblyFileName, bool discoverInternals)
    {
        var typeValidator = new TypeValidator(ReflectHelper, discoverInternals);
        var testMethodValidator = new TestMethodValidator(ReflectHelper, discoverInternals);

        return new TypeEnumerator(type, assemblyFileName, ReflectHelper, typeValidator, testMethodValidator);
    }

    private List<UnitTestElement> DiscoverTestsInType(
        string assemblyFileName,
        Type type,
        List<string> warningMessages,
        bool discoverInternals,
        TestDataSourceUnfoldingStrategy dataSourcesUnfoldingStrategy,
        bool mustSerialize,
        bool useGeneratedDescriptors)
    {
        string? typeFullName = null;
        var tests = new List<UnitTestElement>();

        try
        {
            typeFullName = type.FullName;
            TypeEnumerator testTypeEnumerator = GetTypeEnumerator(type, assemblyFileName, discoverInternals);
            List<UnitTestElement>? unitTestCases = useGeneratedDescriptors
                ? testTypeEnumerator.Enumerate(warningMessages, useGeneratedDescriptors: true)
                : testTypeEnumerator.Enumerate(warningMessages);

            if (unitTestCases is not null)
            {
                foreach (UnitTestElement test in unitTestCases)
                {
                    if (_typeCache.GetTestMethodInfoForDiscovery(test.TestMethod) is { } testMethodInfo)
                    {
                        if (TryUnfoldITestDataSources(test, testMethodInfo, dataSourcesUnfoldingStrategy, tests, mustSerialize))
                        {
                            continue;
                        }
                    }

                    tests.Add(test);
                }
            }
        }
        catch (Exception exception)
        {
            // If we fail to discover type from a class, then don't abort the discovery
            // Move to the next type.
            string message = string.Format(CultureInfo.CurrentCulture, Resource.CouldNotInspectTypeDuringDiscovery, typeFullName, assemblyFileName, exception.Message);
            if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsInfoEnabled)
            {
                PlatformServiceProvider.Instance.AdapterTraceLogger.Info($"AssemblyEnumerator: {message}");
            }

            warningMessages.Add(message);
        }

        return tests;
    }

    private static bool TryUnfoldITestDataSources(UnitTestElement test, DiscoveryTestMethodInfo testMethodInfo, TestDataSourceUnfoldingStrategy dataSourcesUnfoldingStrategy, List<UnitTestElement> tests, bool mustSerialize)
    {
        // It should always be `true`, but if any part of the chain is obsolete; it might not contain those.
        // Since we depend on those properties, if they don't exist, we bail out early.
        if (!test.TestMethod.HasManagedMethodAndTypeProperties)
        {
            return false;
        }

        // If the global strategy is to fold and local uses Auto then return false
        if (dataSourcesUnfoldingStrategy == TestDataSourceUnfoldingStrategy.Fold
            && test.UnfoldingStrategy == TestDataSourceUnfoldingStrategy.Auto)
        {
            return false;
        }

        // If the data source specifies the unfolding strategy as fold then return false
        if (test.UnfoldingStrategy == TestDataSourceUnfoldingStrategy.Fold)
        {
            return false;
        }

        // PERF: Access the cached attribute array directly to avoid allocating two iterator state machines
        // for GetAttributes<Attribute>().OfType<ITestDataSource>() on every data-driven test during discovery.
        Attribute[] allAttributes = ReflectHelper.GetCustomAttributesCached(testMethodInfo.MethodInfo);

        // We need to use a temporary list to avoid adding tests to the main list if we fail to expand any data source.
        List<UnitTestElement> tempListOfTests = [];

        try
        {
            bool isDataDriven = false;
            int globalTestCaseIndex = 0;
            foreach (Attribute attribute in allAttributes)
            {
                if (attribute is not ITestDataSource dataSource)
                {
                    continue;
                }

                isDataDriven = true;
                if (!TryUnfoldITestDataSource(dataSource, test, new(testMethodInfo.MethodInfo, test.TestMethod.DisplayName), tempListOfTests, ref globalTestCaseIndex, mustSerialize))
                {
                    // The multi-source design could be improved.
                    // Ideally we would want to consider each data source separately but when one source cannot be expanded,
                    // we will run all sources from the given method so we need to bail-out "globally".
                    return false;
                }
            }

            if (tempListOfTests.Count > 0)
            {
                tests.AddRange(tempListOfTests);
            }

#if !WINDOWS_UWP
            if (isDataDriven && MSTestTelemetryDataCollector.Current is { } collector)
            {
                collector.TrackDataDrivenTest(globalTestCaseIndex, allAttributes);

                // Only empty-source placeholders (not counted as rows) can re-enter folded execution.
                if (tempListOfTests.Count > globalTestCaseIndex)
                {
                    var trackedBy = new WeakReference<MSTestTelemetryDataCollector>(collector);
                    foreach (UnitTestElement discoveredTest in tempListOfTests)
                    {
                        if (discoveredTest.TestMethod.DataType == DynamicDataType.None)
                        {
                            discoveredTest.TestMethod.DataShapeTrackedBy = trackedBy;
                        }
                    }
                }
            }
#endif

            return isDataDriven;
        }
        catch (Exception ex)
        {
            string message = string.Format(CultureInfo.CurrentCulture, Resource.CannotEnumerateIDataSourceAttribute, test.TestMethod.ManagedTypeName, test.TestMethod.ManagedMethodName, ex);
            if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsInfoEnabled)
            {
                PlatformServiceProvider.Instance.AdapterTraceLogger.Info($"DynamicDataEnumerator: {message}");
            }

            if (tempListOfTests.Count > 0)
            {
                tests.AddRange(tempListOfTests);
            }

            return false;
        }
    }

    private static bool TryUnfoldITestDataSource(ITestDataSource dataSource, UnitTestElement test, ReflectionTestMethodInfo methodInfo, List<UnitTestElement> tests, ref int globalTestCaseIndex, bool mustSerialize)
    {
        // Otherwise, unfold the data source and verify it can be serialized.

        // This code is to discover tests. To run the tests code is in TestMethodRunner.TryExecuteFoldedDataDrivenTestsAsync.
        // Any change made here should be reflected in TestMethodRunner.TryExecuteFoldedDataDrivenTestsAsync as well.
        IEnumerable<object?[]> dataEnumerable = dataSource.GetData(methodInfo);
        string? sourceLevelIgnoreMessage = (dataSource as ITestDataSourceIgnoreCapability)?.IgnoreMessage;

        var discoveredTests = new List<UnitTestElement>();
        bool dataSourceHasData = false;
        // PERF: Hoist outside the loop — MethodInfo.GetParameters() returns a fresh array copy on each
        // call (CLR safety guarantee), so calling it per row allocates N identical arrays for N data rows.
        ParameterInfo[] parameters = methodInfo.GetParameters();

        foreach (object?[] dataOrTestDataRow in dataEnumerable)
        {
            dataSourceHasData = true;
            object?[] d = dataOrTestDataRow;

            // The effective ignore message for this row is the row-level ignore message (from
            // TestDataRow<T>), falling back to the whole-source ignore message. It must be
            // recomputed per row so an ignore message on one row does not leak to later rows.
            string? testDataSourceIgnoreMessage = sourceLevelIgnoreMessage;
            if (TestDataSourceHelpers.TryHandleITestDataRow(d, parameters, out d, out string? ignoreMessageFromTestDataRow, out string? displayNameFromTestDataRow, out IList<string>? testCategoriesFromTestDataRow, out string? argumentsDisplayNameFromTestDataRow))
            {
                testDataSourceIgnoreMessage = ignoreMessageFromTestDataRow ?? sourceLevelIgnoreMessage;
            }
            else if (TestDataSourceHelpers.IsDataConsideredSingleArgumentValue(d, parameters))
            {
                // SPECIAL CASE:
                // This condition is a duplicate of the condition in GetInvokeResultAsync.
                //
                // The known scenario we know of that shows importance of that check is if we have DynamicData using this member
                //
                // public static IEnumerable<object[]> GetData()
                // {
                //     yield return new object[] { ("Hello", "World") };
                // }
                //
                // If the test method has a single parameter which is 'object[]', then we should pass the tuple array as is.
                // Note that normally, the array in this code path represents the arguments of the test method.
                // However, GetInvokeResultAsync uses the above check to mean "the whole array is the single argument to the test method"
            }
            else if (d?.Length == 1 && TestDataSourceHelpers.TryHandleTupleDataSource(d[0], parameters, out object?[] tupleExpandedToArray))
            {
                d = tupleExpandedToArray;
            }

            UnitTestElement discoveredTest = test.Clone();
            discoveredTest.TestMethod.DisplayName = displayNameFromTestDataRow
                ?? (!StringEx.IsNullOrWhiteSpace(argumentsDisplayNameFromTestDataRow)
                    ? TestDataSourceUtilities.ComputeDisplayName(methodInfo, argumentsDisplayNameFromTestDataRow)
                    : null)
                ?? dataSource.GetDisplayName(methodInfo, d)
                ?? TestDataSourceUtilities.ComputeDefaultDisplayName(methodInfo, d)
                ?? discoveredTest.TestMethod.DisplayName;

            // Merge test categories from the test data row with the existing categories
            if (testCategoriesFromTestDataRow is { Count: > 0 })
            {
                discoveredTest.TestCategory =
                    // Stryker disable once Equality: An empty existing category array contributes no values to this merge.
                    discoveredTest.TestCategory is { Length: > 0 }
                    ? [.. testCategoriesFromTestDataRow, .. discoveredTest.TestCategory]
                    : [.. testCategoriesFromTestDataRow];
            }

            try
            {
                if (mustSerialize)
                {
                    discoveredTest.TestMethod.SerializedData = DataSerializationHelper.Serialize(d);
                }

                discoveredTest.TestMethod.ActualData = d;
                discoveredTest.TestMethod.TestCaseIndex = globalTestCaseIndex;
                discoveredTest.TestMethod.TestDataSourceIgnoreMessage = testDataSourceIgnoreMessage;
                discoveredTest.TestMethod.DataType = DynamicDataType.ITestDataSource;
            }
            catch (SerializationException ex)
            {
                string warning = string.Format(CultureInfo.CurrentCulture, Resource.CannotExpandIDataSourceAttribute_CannotSerialize, globalTestCaseIndex, discoveredTest.TestMethod.DisplayName);
                warning += Environment.NewLine;
                warning += ex.ToString();
                warning = string.Format(CultureInfo.CurrentCulture, Resource.CannotExpandIDataSourceAttribute, test.TestMethod.ManagedTypeName, test.TestMethod.ManagedMethodName, warning);
                if (PlatformServiceProvider.Instance.AdapterTraceLogger.IsWarningEnabled)
                {
                    PlatformServiceProvider.Instance.AdapterTraceLogger.Warning($"DynamicDataEnumerator: {warning}");
                }

                // Serialization failed for the type, bail out. Caller will handle adding the original test.
                return false;
            }

            discoveredTests.Add(discoveredTest);
            globalTestCaseIndex++;
        }

        if (!dataSourceHasData)
        {
            if (!MSTestSettings.CurrentSettings.ConsiderEmptyDataSourceAsInconclusive)
            {
                throw dataSource.GetExceptionForEmptyDataSource(methodInfo);
            }

            UnitTestElement discoveredTest = test.Clone();
            // Make the test not data driven, because it had no data.
            discoveredTest.TestMethod.DataType = DynamicDataType.None;
            discoveredTest.TestMethod.TestDataSourceIgnoreMessage = sourceLevelIgnoreMessage;
            discoveredTest.TestMethod.DisplayName = dataSource.GetDisplayName(methodInfo, null) ?? discoveredTest.TestMethod.DisplayName;
            tests.Add(discoveredTest);

            return true;
        }

        tests.AddRange(discoveredTests);

        return true;
    }
}
