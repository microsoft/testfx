// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if NET && !WIN_UI
using AwesomeAssertions;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests;

public sealed class MSTestExtensionDefaultUidTests : TestContainer
{
    public void ExtensionUsesItsDefaultUidWhenTheHostDoesNotSpecifyOne()
        => new MSTestExtension().Uid.Should().Be("MSTestExtension");
}
#endif
