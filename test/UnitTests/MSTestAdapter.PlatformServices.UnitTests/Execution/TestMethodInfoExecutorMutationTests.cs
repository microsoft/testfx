// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class TestMethodInfoExecutorMutationTests : TestContainer
{
    public void ExecutorIsTheTestMethodAttributeProvidedByTheTestClassAttribute()
    {
        var replacement = new ReplacementTestMethodAttribute();

        TestMethodInfo testMethodInfo = CreateTestMethodInfo(new ReplacingTestClassAttribute(replacement));

        testMethodInfo.Executor.Should().BeSameAs(replacement, because: "an extended test class attribute supplies the attribute that executes its test methods");
    }

    public void ExecutorFallsBackToTheMethodAttributeWhenTheTestClassAttributeProvidesNone()
    {
        TestMethodInfo testMethodInfo = CreateTestMethodInfo(new ReplacingTestClassAttribute(replacement: null));

        testMethodInfo.Executor.Should().BeOfType<TestMethodAttribute>();
    }

    private static TestMethodInfo CreateTestMethodInfo(TestClassAttribute classAttribute)
    {
        IPlatformServiceProvider previousProvider = PlatformServiceProvider.Instance;
        var services = new TestablePlatformServiceProvider();
        services.SetReflectionOperations(new ReflectionOperations());
        PlatformServiceProvider.Instance = services;
        try
        {
            Type fixtureType = typeof(Fixture);
            var classInfo = new TestClassInfo(fixtureType, fixtureType.GetConstructor(Type.EmptyTypes), true, classAttribute, new TestAssemblyInfo(fixtureType.Assembly));

            return new TestMethodInfo(fixtureType.GetMethod(nameof(Fixture.TestMethod))!, classInfo);
        }
        finally
        {
            PlatformServiceProvider.Instance = previousProvider;
        }
    }

    private sealed class ReplacingTestClassAttribute(TestMethodAttribute? replacement) : TestClassAttribute
    {
        public override TestMethodAttribute? GetTestMethodAttribute(TestMethodAttribute testMethodAttribute)
            => replacement;
    }

    private sealed class ReplacementTestMethodAttribute : TestMethodAttribute;

    private sealed class Fixture
    {
        [TestMethod]
        public void TestMethod()
        {
        }
    }
}
