// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Reflection;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Helpers;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class TypeCacheDiagnosticHooksMutationTests : TestContainer
{
    private static readonly MethodInfo DiscoverDiagnosticHooksMethod = typeof(TypeCache)
        .GetMethod("DiscoverDiagnosticHooks", BindingFlags.NonPublic | BindingFlags.Static)!;

    public void DoesNotDiscoverPrivateQuiescentPointMethods()
    {
        TestAssemblyInfo assemblyInfo = Discover("PrivateQuiescentPoint");

        assemblyInfo.QuiescentPoints.Should().BeEmpty();
    }

    public void IgnoresQuiescentPointMethodsWithoutParameters()
    {
        TestAssemblyInfo assemblyInfo = Discover(nameof(HookFixtures.QuiescentPointWithoutParameters));

        assemblyInfo.QuiescentPoints.Should().BeEmpty();
    }

    public void DoesNotTreatFixtureScopeHookWithTestContextAsQuiescentPoint()
    {
        TestAssemblyInfo assemblyInfo = Discover(nameof(HookFixtures.ScopeStartingWithTestContext));

        assemblyInfo.QuiescentPoints.Should().BeEmpty();
        assemblyInfo.FixtureScopeStartingHooks.Should().BeEmpty();
    }

    public void IgnoresQuiescentPointsWithZeroInterval()
    {
        TestAssemblyInfo assemblyInfo = Discover(nameof(HookFixtures.ZeroIntervalQuiescentPoint));

        assemblyInfo.QuiescentPoints.Should().BeEmpty();
    }

    public void DoesNotLoadMethodMetadataWhenNoDiagnosticHookExists()
    {
        var method = new Mock<MethodInfo>();
        method.SetupGet(value => value.Attributes).Returns(MethodAttributes.Public | MethodAttributes.Static);
        method.SetupGet(value => value.IsGenericMethod).Returns(false);
        method.SetupGet(value => value.DeclaringType).Returns(typeof(HookFixtures));
        method.SetupGet(value => value.ReturnType).Returns(typeof(Task));
        method.Setup(value => value.GetParameters()).Throws(new TypeLoadException("A method parameter type is unavailable."));

        var reflectionHelper = new Mock<ReflectHelper>();
        reflectionHelper.Setup(helper => helper.GetFirstAttributeOrDefault<QuiescentPointAttribute>(method.Object))
            .Returns((QuiescentPointAttribute?)null);
        reflectionHelper.Setup(helper => helper.IsAttributeDefined<GlobalFixtureScopeStartingAttribute>(method.Object))
            .Returns(false);
        reflectionHelper.Setup(helper => helper.IsAttributeDefined<GlobalFixtureScopeCompletedAttribute>(method.Object))
            .Returns(false);

        DiscoverDiagnosticHooksMethod.Invoke(
            null,
            [new TypeCache(reflectionHelper.Object), method.Object, new TestAssemblyInfo(typeof(HookFixtures).Assembly)]);

        method.Verify(value => value.GetParameters(), Times.Never);
    }

    private static TestAssemblyInfo Discover(string methodName)
    {
        MethodInfo method = typeof(HookFixtures).GetMethod(
            methodName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!;
        var assemblyInfo = new TestAssemblyInfo(typeof(HookFixtures).Assembly);
        DiscoverDiagnosticHooksMethod.Invoke(null, [new TypeCache(), method, assemblyInfo]);
        return assemblyInfo;
    }

#pragma warning disable MSTESTEXP
    public static class HookFixtures
    {
        [QuiescentPoint(1)]
#pragma warning disable IDE0051
        private static void PrivateQuiescentPoint(TestContext context)
        {
        }
#pragma warning restore IDE0051

        [QuiescentPoint(1)]
        public static void QuiescentPointWithoutParameters()
        {
        }

        [GlobalFixtureScopeStarting]
        public static void ScopeStartingWithTestContext(TestContext context)
        {
        }

        [QuiescentPoint(0)]
        public static void ZeroIntervalQuiescentPoint(TestContext context)
        {
        }
    }
#pragma warning restore MSTESTEXP
}
