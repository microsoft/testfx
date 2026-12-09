// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Compression;

namespace Microsoft.Testing.Platform.Acceptance.IntegrationTests;

[TestClass]
public sealed class AiPackageDependencyTests
{
    [TestMethod]
    public void PackedAiExtension_DeclaresSystemTextJsonOnlyForNetStandard()
    {
        const string packageId = "Microsoft.Testing.Platform.AI";
        string? packagePath = Directory.EnumerateFiles(Constants.ArtifactsPackagesShipping, $"{packageId}.*.nupkg")
            .Where(path => !path.EndsWith(".symbols.nupkg", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        Assert.IsNotNull(packagePath, $"Expected the '{packageId}' package. Build with '-pack' before running this test.");

        using ZipArchive archive = ZipFile.OpenRead(packagePath);
        ZipArchiveEntry? entry = archive.GetEntry($"{packageId}.nuspec");
        Assert.IsNotNull(entry);
        using Stream stream = entry.Open();
        var nuspec = XDocument.Load(stream);
        XElement? root = nuspec.Root;
        Assert.IsNotNull(root);
        XNamespace ns = root.Name.Namespace;

        XElement? dependencies = root.Element(ns + "metadata")?.Element(ns + "dependencies");
        Assert.IsNotNull(dependencies);
        IEnumerable<string?> frameworks = dependencies.Elements(ns + "group").Select(group => (string?)group.Attribute("targetFramework"));
        Assert.Contains("net10.0", frameworks);
        Assert.Contains("net11.0", frameworks);

        XElement jsonDependency = Assert.ContainsSingle(dependencies.Descendants(ns + "dependency")
            .Where(dependency => string.Equals((string?)dependency.Attribute("id"), "System.Text.Json", StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(".NETStandard2.0", (string?)jsonDependency.Parent?.Attribute("targetFramework"));

        var packagesProps = XDocument.Load(Path.Combine(Constants.Root, "Directory.Packages.props"));
        string expectedVersion = packagesProps.Descendants("DotNetRuntimePackagesVersion").Single().Value;
        Assert.AreEqual(expectedVersion, (string?)jsonDependency.Attribute("version"));
    }
}
