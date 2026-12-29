// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if DEBUG && NET
using System.Runtime.Loader;

using AwesomeAssertions;

using Microsoft.Testing.TestInfrastructure;

using TestFramework.ForTestingMSTest;

namespace System.IO.Hashing.Tests;

public sealed class XxHashSharedStaticConstructorTests : TestContainer
{
    // The class constructor validates the hard-coded secret tables once per loaded copy, usually before any test can
    // observe it. Loading a private copy runs those invariant checks deterministically inside this test.
    public void ClassConstructorOfAFreshCopyValidatesTheDefaultSecretWithoutAssertionFailures()
    {
        Assembly assembly = typeof(XxHashShared).Assembly;
        AssemblyLoadContext context = new(nameof(XxHashSharedStaticConstructorTests), isCollectible: true);
        try
        {
            Type copy = context.LoadFromAssemblyPath(assembly.Location).GetType(typeof(XxHashShared).FullName!, throwOnError: true)!;
            copy.Should().NotBeSameAs(typeof(XxHashShared));

            var assertions = new List<string?>();
            using (new DiagnosticAssertionObserver(assertions.Add))
            {
                RuntimeHelpers.RunClassConstructor(copy.TypeHandle);
            }

            assertions.Should().BeEmpty();
        }
        finally
        {
            context.Unload();
        }
    }
}
#endif
