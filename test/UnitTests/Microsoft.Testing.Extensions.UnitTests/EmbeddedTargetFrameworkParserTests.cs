// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias ghactions;

#if NET
using System.Reflection.Emit;
using System.Runtime.Versioning;
#endif

namespace Microsoft.Testing.Extensions.UnitTests;

/// <summary>
/// TargetFrameworkParser is compiled into each extension assembly as an embedded internal copy. Tests against the
/// platform's linked copy do not exercise those copies, so each derived class runs the same contract through
/// reflection against one shipping extension assembly.
/// </summary>
public abstract class EmbeddedTargetFrameworkParserTestsBase
{
    private const BindingFlags StaticMethodBindingFlags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    protected abstract Assembly ExtensionAssembly { get; }

    [TestMethod]
    public void GetShortTargetFramework_NullReturnsNull()
        => Assert.IsNull(GetShortTargetFramework(null));

    [TestMethod]
    [DataRow(".NET Framework", ".NET Framework")]
    [DataRow(".NET Framework 4.6.2", "net462")]
    [DataRow(".NET Framework 4.7.1", "net471")]
    [DataRow(".NET Framework 4.7.2", "net472")]
    [DataRow(".NET Framework 4.8.1", "net481")]
    [DataRow(".NET Framework 5.6.2", "net56")]
    [DataRow(".NET Framework 5.7.1", "net57")]
    [DataRow(".NET Framework 5.7.2", "net57")]
    [DataRow(".NET Framework 5.8.2", "net58")]
    [DataRow(".NET Core", ".NET Core")]
    [DataRow(".NET Core 3.1", "netcoreapp3.1")]
    [DataRow(".NET Core 3.1.0", "netcoreapp3.1")]
    [DataRow(".NET 10.0.0", "net10.0")]
    [DataRow(".NET 12.3.0", "net12.3")]
    [DataRow(".NET", ".NET")]
    [DataRow(".NET ", ".NET ")]
    [DataRow(".NET .", ".NET .")]
    [DataRow(".NET .0", ".NET .0")]
    [DataRow(".NET 8.", ".NET 8.")]
    [DataRow("custom-runtime", "custom-runtime")]
    [DataRow(".net Framework 4.7.2", ".net Framework 4.7.2")]
    [DataRow(".net Core 3.1.0", ".net Core 3.1.0")]
    [DataRow(".net 8.0.0", ".net 8.0.0")]
    public void GetShortTargetFramework_ParsesOnlyTheExactKnownPrefixes(string frameworkDescription, string expected)
        => Assert.AreEqual(expected, GetShortTargetFramework(frameworkDescription));

    [TestMethod]
    [DataRow(".NET Framework 4", ".NET Framework 4")]
    [DataRow(".NET Framework 4.8", "net48")]
    [DataRow(".NET Framework 4.8.", "net48")]
    [DataRow(".NET Framework 4.8.2", "net48")]
    [DataRow(".NET Framework 4.6.1", "net46")]
    public void GetShortTargetFramework_HandlesNetFrameworkLengthBoundaries(string frameworkDescription, string expected)
        => Assert.AreEqual(expected, GetShortTargetFramework(frameworkDescription));

    [TestMethod]
    public void BuildTargetFrameworkMoniker_RequiresBothFrameworkAndPlatform()
    {
        Assert.IsNull(BuildTargetFrameworkMoniker(null, "Windows10.0"));
        Assert.AreEqual(string.Empty, BuildTargetFrameworkMoniker(string.Empty, "Windows10.0"));
        Assert.AreEqual("net8.0", BuildTargetFrameworkMoniker("net8.0", null));
        Assert.AreEqual("net8.0", BuildTargetFrameworkMoniker("net8.0", "   "));
        Assert.AreEqual("net8.0-windows10.0", BuildTargetFrameworkMoniker("net8.0", "Windows10.0"));
    }

    [TestMethod]
    public void GetTargetPlatformName_NullAssemblyReturnsNull()
        => Assert.IsNull(GetTargetPlatformName(null));

    [TestMethod]
    public void GetTargetFrameworkFromAssembly_NullAssemblyReturnsNull()
        => Assert.IsNull(GetTargetFrameworkFromAssembly(null));

#if NET
    [TestMethod]
    public void GetTargetFrameworkFromAssembly_NoAttributeReturnsNull()
        => Assert.IsNull(GetTargetFrameworkFromAssembly(CreateAssembly(frameworkName: null)));

    [TestMethod]
    [DataRow(".NETFramework,Version=v4.7.2", null, "net472")]
    [DataRow(".NETFramework,Version=v4.8", null, "net48")]
    [DataRow(".NETCoreApp,Version=v3.1", null, "netcoreapp3.1")]
    [DataRow(".NETCoreApp,Version=v5.0", null, "net5.0")]
    [DataRow(".NETCoreApp,Version=v8.0", null, "net8.0")]
    [DataRow(" .NETCoreApp , version=v8.0 ", null, "net8.0")]
    [DataRow(".NETStandard,Version=v2.0", null, "netstandard2.0")]
    [DataRow(".NETCoreApp,Version=v8.0", "Windows10.0.19041.0", "net8.0-windows10.0.19041.0")]
    public void GetTargetFrameworkFromAssembly_MapsDeclaredTargetFramework(string frameworkName, string? platformName, string expected)
        => Assert.AreEqual(expected, GetTargetFrameworkFromAssembly(CreateAssembly(frameworkName, platformName: platformName)));

    [TestMethod]
    [DataRow(" ")]
    [DataRow("Foo,Version=v1.0")]
    [DataRow(".NETCoreApp")]
    [DataRow(".NETCoreApp,Version=v8.0,Profile=Client")]
    [DataRow(".NETCoreApp,Profile=v8.0")]
    [DataRow(".NETCoreApp,Version=vabc")]
    public void GetTargetFrameworkFromAssembly_UnrecognizedFrameworkNameReturnsNull(string frameworkName)
        => Assert.IsNull(GetTargetFrameworkFromAssembly(CreateAssembly(frameworkName)));

    [TestMethod]
    public void GetTargetPlatformName_RejectsOtherSingleArgumentAttributes()
        => Assert.IsNull(GetTargetPlatformName(CreateAssembly(".NETCoreApp,Version=v8.0")));

    [TestMethod]
    public void GetTargetPlatformName_ReturnsExactTargetPlatformAttributeValue()
        => Assert.AreEqual("Windows10.0.22621.0", GetTargetPlatformName(CreateAssembly(frameworkName: null, platformName: "Windows10.0.22621.0")));

    [TestMethod]
    [DataRow("")]
    [DataRow("   ")]
    public void GetTargetPlatformName_EmptyOrWhitespaceValueReturnsNull(string platformName)
        => Assert.IsNull(GetTargetPlatformName(CreateAssembly(frameworkName: null, platformName: platformName)));

    [TestMethod]
    public void GetShortTargetFrameworkIncludingPlatform_UsesDeclaredDisplayName()
        => Assert.AreEqual(
            "net48",
            GetShortTargetFrameworkIncludingPlatform(CreateAssembly(".NETFramework,Version=v4.8", frameworkDisplayName: ".NET Framework 4.8")));

    [TestMethod]
    public void GetShortTargetFrameworkIncludingPlatform_EmptyDisplayNameFallsBackToRuntimeFramework()
    {
        Assembly assembly = CreateAssembly(".NETCoreApp,Version=v8.0", frameworkDisplayName: string.Empty, platformName: "BrowserWasm1.0");

        Assert.AreEqual(
            $"net{Environment.Version.Major}.{Environment.Version.Minor}-browserwasm1.0",
            GetShortTargetFrameworkIncludingPlatform(assembly));
    }

    private static AssemblyBuilder CreateAssembly(string? frameworkName, string? frameworkDisplayName = null, string? platformName = null)
    {
        var builder = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName($"EmbeddedTargetFrameworkParserTests_{Guid.NewGuid():N}"),
            AssemblyBuilderAccess.RunAndCollect);
        if (frameworkName is not null)
        {
            ConstructorInfo frameworkConstructor = typeof(TargetFrameworkAttribute).GetConstructor([typeof(string)])!;
            PropertyInfo displayNameProperty = typeof(TargetFrameworkAttribute).GetProperty(nameof(TargetFrameworkAttribute.FrameworkDisplayName))!;
            builder.SetCustomAttribute(frameworkDisplayName is null
                ? new CustomAttributeBuilder(frameworkConstructor, [frameworkName])
                : new CustomAttributeBuilder(frameworkConstructor, [frameworkName], [displayNameProperty], [frameworkDisplayName]));
        }

        if (platformName is not null)
        {
            ConstructorInfo platformConstructor = typeof(TargetPlatformAttribute).GetConstructor([typeof(string)])!;
            builder.SetCustomAttribute(new CustomAttributeBuilder(platformConstructor, [platformName]));
        }

        return builder;
    }
#endif

    private string? GetShortTargetFramework(string? frameworkDescription)
        => Invoke(nameof(GetShortTargetFramework), frameworkDescription);

    private string? GetShortTargetFrameworkIncludingPlatform(Assembly? assembly)
        => Invoke(nameof(GetShortTargetFrameworkIncludingPlatform), assembly);

    private string? BuildTargetFrameworkMoniker(string? framework, string? platform)
        => Invoke(nameof(BuildTargetFrameworkMoniker), framework, platform);

    private string? GetTargetPlatformName(Assembly? assembly)
        => Invoke(nameof(GetTargetPlatformName), assembly);

    private string? GetTargetFrameworkFromAssembly(Assembly? assembly)
        => Invoke(nameof(GetTargetFrameworkFromAssembly), assembly);

    private string? Invoke(string methodName, params object?[] arguments)
        => (string?)ExtensionAssembly
            .GetType("Microsoft.Testing.Platform.OutputDevice.TargetFrameworkParser", throwOnError: true)!
            .GetMethod(methodName, StaticMethodBindingFlags)!
            .Invoke(null, arguments);
}

[TestClass]
public sealed class AzureDevOpsReportTargetFrameworkParserTests : EmbeddedTargetFrameworkParserTestsBase
{
    protected override Assembly ExtensionAssembly => typeof(AzureDevOpsExtensions).Assembly;
}

[TestClass]
public sealed class CtrfReportTargetFrameworkParserTests : EmbeddedTargetFrameworkParserTestsBase
{
    protected override Assembly ExtensionAssembly => typeof(CtrfReportExtensions).Assembly;
}

[TestClass]
public sealed class GitHubActionsReportTargetFrameworkParserTests : EmbeddedTargetFrameworkParserTestsBase
{
    protected override Assembly ExtensionAssembly => typeof(ghactions::Microsoft.Testing.Extensions.GitHubActionsExtensions).Assembly;
}

[TestClass]
public sealed class HtmlReportTargetFrameworkParserTests : EmbeddedTargetFrameworkParserTestsBase
{
    protected override Assembly ExtensionAssembly => typeof(HtmlReportExtensions).Assembly;
}

[TestClass]
public sealed class JUnitReportTargetFrameworkParserTests : EmbeddedTargetFrameworkParserTestsBase
{
    protected override Assembly ExtensionAssembly => typeof(JUnitReportExtensions).Assembly;
}

[TestClass]
public sealed class TrxReportTargetFrameworkParserTests : EmbeddedTargetFrameworkParserTestsBase
{
    protected override Assembly ExtensionAssembly => typeof(TrxReportExtensions).Assembly;
}
