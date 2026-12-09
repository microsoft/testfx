// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.SourceGeneration;

public sealed class SourceGeneratedFileOperationsTests : TestContainer
{
    public void RegisteredAssemblyDoesNotRequireAFileOnDisk()
    {
        Assembly assembly = typeof(SourceGeneratedFileOperationsTests).Assembly;
        string assemblyName = assembly.GetName().Name!;
        var operations = new SourceGeneratedFileOperations(new SourceGeneratedReflectionDataProvider
        {
            Assembly = assembly,
            AssemblyName = assemblyName,
        });
        string source = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), Path.GetFileName(assemblyName.ToUpperInvariant() + ".dll"));
        string fullPath = operations.GetFullFilePath(source);

        File.Exists(fullPath).Should().BeFalse();
        operations.DoesFileExist(fullPath).Should().BeTrue();
        operations.LoadAssembly(fullPath).Should().BeSameAs(assembly);
        operations.DoesFileExist(assemblyName + ".dll").Should().BeTrue();
        operations.LoadAssembly(assemblyName + ".dll").Should().BeSameAs(assembly);
    }

    public void RegisteredAssembliesAreResolvedFromTheCompositeProvider()
    {
        var provider = new CompositeSourceGeneratedReflectionDataProvider();
        var operations = new SourceGeneratedFileOperations(provider);
        Assembly[] assemblies = [typeof(SourceGeneratedFileOperationsTests).Assembly, typeof(TestContainer).Assembly];
        foreach (Assembly assembly in assemblies)
        {
            provider.Add(new SourceGeneratedReflectionDataProvider
            {
                Assembly = assembly,
                AssemblyName = assembly.GetName().Name!,
            });
        }

        foreach (Assembly assembly in assemblies)
        {
            string source = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), Path.GetFileName(assembly.GetName().Name + ".dll"));
            string fullPath = operations.GetFullFilePath(source);

            File.Exists(fullPath).Should().BeFalse();
            operations.DoesFileExist(fullPath).Should().BeTrue();
            operations.LoadAssembly(fullPath).Should().BeSameAs(assembly);
        }
    }

    public void UnregisteredAssemblyRetainsPlatformValidationAndLoading()
    {
        string assemblyName = "Unregistered" + Guid.NewGuid().ToString("N");
        var operations = new SourceGeneratedFileOperations(new SourceGeneratedReflectionDataProvider
        {
            AssemblyName = assemblyName,
        });
        var fallback = new FileOperations();
        string source = Path.Combine(Path.GetTempPath(), assemblyName + ".dll");

        operations.GetFullFilePath(source).Should().Be(fallback.GetFullFilePath(source));
        operations.DoesFileExist(source).Should().Be(fallback.DoesFileExist(source));
        Action load = () => operations.LoadAssembly(source);
        load.Should().Throw<FileNotFoundException>();
    }
}
