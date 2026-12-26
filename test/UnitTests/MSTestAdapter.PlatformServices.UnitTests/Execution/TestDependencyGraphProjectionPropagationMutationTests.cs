// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;

using TestFramework.ForTestingMSTest;

using ExecutionScope = Microsoft.VisualStudio.TestTools.UnitTesting.ExecutionScope;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

public sealed class TestDependencyGraphProjectionPropagationMutationTests : TestContainer
{
    public void Build_DemotesTestsThatDependOnAProjectionCycle()
    {
        const string classA = "Ns.ClassA";
        const string classB = "Ns.ClassB";
        const string classC = "Ns.ClassC";
        UnitTestElement[] tests =
        [
            CreateElement(classA, "A1"),
            CreateElement(classA, "A2", new TestDependencyInfo(classB, "B1", proceedOnFailure: false)),
            CreateElement(classB, "B1", new TestDependencyInfo(classA, "A1", proceedOnFailure: false)),
            CreateElement(classC, "C1", new TestDependencyInfo(classA, "A2", proceedOnFailure: false)),
        ];

        TestDependencyGraph graph = TestDependencyGraph.Build(tests, ExecutionScope.ClassLevel, parallelizationEnabled: true)!;

        graph.ParallelChunks.Should().BeEmpty();
        graph.SequentialTests.Select(static test => test.TestMethod.Name).Should().Equal("A1", "B1", "A2", "C1");
    }

    private static UnitTestElement CreateElement(string className, string methodName, params TestDependencyInfo[] dependencies)
        => new(new TestMethod(methodName, className, "DummyAssembly", displayName: null))
        {
            Dependencies = dependencies.Length == 0 ? null : dependencies,
        };
}
