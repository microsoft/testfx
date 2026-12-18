// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

extern alias PlatformMSBuild;

using Microsoft.Testing.Extensions.MSBuild;

using ModuleInfoRequest = PlatformMSBuild::Microsoft.Testing.Extensions.MSBuild.Serializers.ModuleInfoRequest;

namespace Microsoft.Testing.Platform.MSBuild.UnitTests;

[TestClass]
public sealed class MSBuildTargetFrameworkParserTests : EmbeddedTargetFrameworkParserTestsBase
{
    protected override Assembly ExtensionAssembly => typeof(ModuleInfoRequest).Assembly;
}

[TestClass]
public sealed class MSBuildTaskSerializerTests : EmbeddedSerializerTestsBase
{
    protected override Assembly SerializerAssembly => typeof(ModuleInfoRequest).Assembly;
}

[TestClass]
public sealed class MSBuildExtensionSerializerTests : EmbeddedSerializerTestsBase
{
    protected override Assembly SerializerAssembly => typeof(MSBuildConsumer).Assembly;
}
