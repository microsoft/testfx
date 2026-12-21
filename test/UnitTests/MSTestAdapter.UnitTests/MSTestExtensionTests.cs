// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using TestFramework.ForTestingMSTest;

#if NET && !WIN_UI
[assembly: AssemblyMetadata("MSTest.Extension.Uid", "MSTest.Adapter.TestHost")]
#endif

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public sealed class MSTestExtensionTests : TestContainer
{
    public void ExtensionReportsItsHostIdentityAndMSTestDisplayName()
    {
        var extension = new MSTestExtension();
        extension.DisplayName.Should().Be("MSTest");
#if NET && !WIN_UI
        extension.Uid.Should().Be("MSTest.Adapter.TestHost");
#endif
    }
}
