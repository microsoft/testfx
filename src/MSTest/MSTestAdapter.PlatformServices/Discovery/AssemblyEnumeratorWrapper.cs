// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Discovery;

/// <summary>
/// Enumerates through an assembly to get a set of test methods.
/// </summary>
internal sealed class AssemblyEnumeratorWrapper
{
    /// <summary>
    /// Assembly name for UTF.
    /// </summary>
    private static readonly AssemblyName UnitTestFrameworkAssemblyName = typeof(TestMethodAttribute).Assembly.GetName();

    /// <summary>
    /// Gets test elements from an assembly.
    /// </summary>
    /// <returns> A collection of test elements. </returns>
    internal static ICollection<UnitTestElement>? GetTests(string? assemblyFileName, string? settingsXml, ITestSourceHandler testSourceHandler, bool isMTP, out List<string> warnings)
        => GetTests(assemblyFileName, settingsXml, testSourceHandler, isMTP, null, null, out warnings);

    internal static ICollection<UnitTestElement>? GetTests(
        string? assemblyFileName,
        string? settingsXml,
        ITestSourceHandler testSourceHandler,
        bool isMTP,
        Type[]? types,
        Action<Type, IReadOnlyList<UnitTestElement>?>? typeObserver,
        out List<string> warnings)
    {
        warnings = [];

        if (StringEx.IsNullOrEmpty(assemblyFileName))
        {
            return null;
        }

        string fullFilePath = PlatformServiceProvider.Instance.FileOperations.GetFullFilePath(assemblyFileName);

        if (!PlatformServiceProvider.Instance.FileOperations.DoesFileExist(fullFilePath))
        {
            string message = string.Format(CultureInfo.CurrentCulture, Resource.TestAssembly_FileDoesNotExist, fullFilePath);
            throw new FileNotFoundException(message);
        }

        if (!testSourceHandler.IsAssemblyReferenced(UnitTestFrameworkAssemblyName, fullFilePath))
        {
            return null;
        }

        try
        {
            // Load the assembly in isolation if required.
            AssemblyEnumerationResult result = GetTestsInIsolation(fullFilePath, settingsXml, isMTP, types, typeObserver);
            warnings.AddRange(result.Warnings);
            return result.TestElements;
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
        catch (BadImageFormatException)
        {
            if (!IsManagedAssembly(fullFilePath))
            {
                // Ignore BadImageFormatException when loading native dll in managed adapter.
                return null;
            }

            throw;
        }
    }

    private static AssemblyEnumerationResult GetTestsInIsolation(
        string fullFilePath,
        string? settingsXml,
        bool isMTP,
        Type[]? types,
        Action<Type, IReadOnlyList<UnitTestElement>?>? typeObserver)
    {
        using ITestSourceHost isolationHost = PlatformServiceProvider.Instance.CreateTestSourceHost(fullFilePath, settingsXml);
        // Stryker disable once Equality,Block: AppDomain isolation is unavailable on the scheduled Linux net10.0 mutation host.
        if (isolationHost is TestSourceHost { UsesAppDomain: true }
            && TestClassInstanceFactoryProvider.Current is not null)
        {
            // Stryker disable once Statement: This guard only applies to the .NET Framework AppDomain isolation host.
            throw new InvalidOperationException(Resource.HostedTestClassInjectionRequiresNoAppDomain);
        }

        // Create an instance of a type defined in adapter so that adapter gets loaded in the child app domain
        var assemblyEnumerator = (AssemblyEnumerator)isolationHost.CreateInstanceForType(typeof(AssemblyEnumerator), [MSTestSettings.CurrentSettings])!;

        // This method runs inside of appdomain, when appdomains are available and enabled.
        // Be careful how you pass data from the method. We were previously passing in a collection
        // of strings normally (by reference), and we were mutating that collection in the appdomain.
        // But this does not mutate the collection outside of appdomain, so we lost all warnings that happened inside.
        bool mustSerialize = !isMTP || isolationHost is TestSourceHost { UsesAppDomain: true };
        return assemblyEnumerator.EnumerateAssembly(fullFilePath, mustSerialize, useGeneratedDescriptors: isMTP, types, typeObserver);
    }

    private static bool IsManagedAssembly(string fileName)
    {
        // Copy from https://stackoverflow.com/a/15608028/5108631
        using var fileStream = new FileStream(fileName, FileMode.Open, FileAccess.Read);
        using var binaryReader = new BinaryReader(fileStream);
        // Stryker disable once Equality: A 64-byte file cannot contain the required trailing PE structures and still return true.
        if (fileStream.Length < 64)
        {
            return false;
        }

        // PE Header starts @ 0x3C (60). Its a 4 byte header.
        fileStream.Position = 0x3C;
        uint peHeaderPointer = binaryReader.ReadUInt32();
        if (peHeaderPointer == 0)
        {
            peHeaderPointer = 0x80;
        }

        // Ensure there is at least enough room for the following structures:
        //     24 byte PE Signature & Header
        //     28 byte Standard Fields         (24 bytes for PE32+)
        //     68 byte NT Fields               (88 bytes for PE32+)
        // >= 128 byte Data Dictionary Table
        if (peHeaderPointer > fileStream.Length - 256)
        {
            return false;
        }

        // Check the PE signature.  Should equal 'PE\0\0'.
        fileStream.Position = peHeaderPointer;
        uint peHeaderSignature = binaryReader.ReadUInt32();
        if (peHeaderSignature != 0x00004550)
        {
            return false;
        }

        // skip over the PEHeader fields
        fileStream.Position += 20;

        const ushort PE32 = 0x10b;
        const ushort PE32Plus = 0x20b;

        // Read PE magic number from Standard Fields to determine format.
        ushort peFormat = binaryReader.ReadUInt16();
        if (peFormat is not PE32 and not PE32Plus)
        {
            return false;
        }

        // Read the 15th Data Dictionary RVA field which contains the CLI header RVA.
        // When this is non-zero then the file contains CLI data otherwise not.
        ushort dataDictionaryStart = (ushort)(peHeaderPointer + (peFormat == PE32 ? 232 : 248));
        fileStream.Position = dataDictionaryStart;

        uint cliHeaderRva = binaryReader.ReadUInt32();
        return cliHeaderRva != 0;
    }
}
