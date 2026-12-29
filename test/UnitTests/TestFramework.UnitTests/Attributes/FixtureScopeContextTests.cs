// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#pragma warning disable MSTESTEXP // Tests exercise the experimental fixture diagnostics contract.

using AwesomeAssertions;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests.Attributes;

public class FixtureScopeContextTests : TestContainer
{
    public void ConstructorExposesEveryScopeValue()
    {
        var scopeId = Guid.NewGuid();
        var exception = new InvalidOperationException("fixture failed");

        var context = new FixtureScopeContext(FixtureScopeKind.ClassCleanup, "Tests.Assembly", "Tests.MyClass", scopeId, exception);

        context.Kind.Should().Be(FixtureScopeKind.ClassCleanup);
        context.AssemblyName.Should().Be("Tests.Assembly");
        context.ClassName.Should().Be("Tests.MyClass");
        context.ScopeId.Should().Be(scopeId);
        context.Exception.Should().BeSameAs(exception);
    }
}
