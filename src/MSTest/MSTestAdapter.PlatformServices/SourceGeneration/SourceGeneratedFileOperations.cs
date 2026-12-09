// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration;

/// <summary>
/// Source-generator-backed implementation of <see cref="IFileOperations"/>. Assembly loading and
/// existence checks use the supplied <see cref="SourceGeneratedReflectionDataProvider"/> so registered
/// assemblies need not exist on disk. Other operations fall back to <see cref="FileOperations"/>.
/// </summary>
internal sealed class SourceGeneratedFileOperations : IFileOperations
{
    private readonly FileOperations _inner = new();

    public SourceGeneratedFileOperations(SourceGeneratedReflectionDataProvider dataProvider)
        => DataProvider = dataProvider ?? throw new ArgumentNullException(nameof(dataProvider));

    internal SourceGeneratedReflectionDataProvider DataProvider { get; }

    public Assembly LoadAssembly(string assemblyName)
        => DataProvider.TryGetAssembly(assemblyName, out Assembly? assembly)
            ? assembly
            : _inner.LoadAssembly(assemblyName);

    // Under Native AOT the test assembly is compiled into the executable and has no file on disk,
    // so an assembly served by the source generator exists even when the file check fails.
    public bool DoesFileExist(string assemblyFileName)
        => DataProvider.TryGetAssembly(assemblyFileName, out _)
            || _inner.DoesFileExist(assemblyFileName);

    public string GetFullFilePath(string assemblyFileName) => _inner.GetFullFilePath(assemblyFileName);
}
