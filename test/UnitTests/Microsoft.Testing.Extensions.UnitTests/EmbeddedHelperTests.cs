// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias ghactions;

namespace Microsoft.Testing.Extensions.UnitTests;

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
public sealed class HangDumpTargetFrameworkParserTests : EmbeddedTargetFrameworkParserTestsBase
{
    protected override Assembly ExtensionAssembly => typeof(HangDumpExtensions).Assembly;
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

[TestClass]
public sealed class VideoRecorderTargetFrameworkParserTests : EmbeddedTargetFrameworkParserTestsBase
{
    protected override Assembly ExtensionAssembly => typeof(VideoRecorderExtensions).Assembly;
}

[TestClass]
public sealed class HangDumpSerializerTests : EmbeddedSerializerTestsBase
{
    protected override Assembly SerializerAssembly => typeof(HangDumpExtensions).Assembly;
}

[TestClass]
public sealed class RetrySerializerTests : EmbeddedSerializerTestsBase
{
    protected override Assembly SerializerAssembly => typeof(RetryExtensions).Assembly;
}

[TestClass]
public sealed class TrxReportSerializerTests : EmbeddedSerializerTestsBase
{
    protected override Assembly SerializerAssembly => typeof(TrxReportExtensions).Assembly;
}
