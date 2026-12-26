// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Adapter;
using Microsoft.VisualStudio.TestPlatform.ObjectModel.Logging;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public class TestMethodFilterTests : TestContainer
{
    private readonly TestMethodFilter _testMethodFilter;

    public TestMethodFilterTests() => _testMethodFilter = new TestMethodFilter();

    public void PropertyProviderForFullyQualifiedNamePropertyReturnFullyQualifiedNameTestProperty()
    {
        TestProperty property = _testMethodFilter.PropertyProvider("FullyQualifiedName");
        property.Label.Should().Be("FullyQualifiedName");
    }

    public void PropertyProviderForClassNamePropertyReturnClassNameTestProperty()
    {
        TestProperty property = _testMethodFilter.PropertyProvider("ClassName");
        property.Label.Should().Be("ClassName");
    }

    public void PropertyProviderForNamePropertyReturnNameTestProperty()
    {
        TestProperty property = _testMethodFilter.PropertyProvider("Name");
        property.Label.Should().Be("Name");
    }

    public void PropertyProviderForTestCategoryPropertyReturnTestCategoryTestProperty()
    {
        TestProperty property = _testMethodFilter.PropertyProvider("TestCategory");
        property.Label.Should().Be("TestCategory");
    }

    public void PropertyProviderForPriorityPropertyReturnPriorityTestProperty()
    {
        TestProperty property = _testMethodFilter.PropertyProvider("Priority");
        property.Label.Should().Be("Priority");
    }

    public void PropertyProviderValueForInvalidTestCaseReturnsNull()
    {
        object? result = _testMethodFilter.PropertyValueProvider(null, "Hello");
        result.Should().BeNull();
    }

    public void PropertyProviderValueForInvalidPropertyNameReturnsNull()
    {
        Type type = typeof(DummyTestClassWithTestMethods);
        string fullName = $"{type.FullName}.TestMethod";
        TestCase testCase = new(fullName, EngineConstants.ExecutorUri, Assembly.GetExecutingAssembly().FullName!);

        object? result = _testMethodFilter.PropertyValueProvider(testCase, null);
        result.Should().BeNull();
    }

    public void PropertyProviderValueForSupportedPropertyNameWhichIsNotSetReturnsNull()
    {
        Type type = typeof(DummyTestClassWithTestMethods);
        string fullName = $"{type.FullName}.TestMethod";

        TestCase testCase = new(fullName, EngineConstants.ExecutorUri, Assembly.GetExecutingAssembly().FullName!);
        object? result = _testMethodFilter.PropertyValueProvider(testCase, "Priority");
        result.Should().BeNull();
    }

    public void PropertyProviderValueForValidTestAndSupportedPropertyNameReturnsValue()
    {
        Type type = typeof(DummyTestClassWithTestMethods);
        string fullName = $"{type.FullName}.TestMethod";

        TestCase testCase = new(fullName, EngineConstants.ExecutorUri, Assembly.GetExecutingAssembly().FullName!);

        object? result = _testMethodFilter.PropertyValueProvider(testCase, "FullyQualifiedName");
        fullName.Equals(result).Should().BeTrue();
    }

    public void GetFilterExpressionForNullRunContextReturnsNull()
    {
        TestableTestExecutionRecorder recorder = new();
        ITestCaseFilterExpression? filterExpression = _testMethodFilter.GetFilterExpression(null, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filterExpression.Should().BeNull();
        filterHasError.Should().BeFalse();
        recorder.Message.Should().BeNull("an absent discovery context does not require filtering");
    }

    public void GetFilterExpressionForValidRunContextReturnsValidTestCaseFilterExpression()
    {
        TestableTestExecutionRecorder recorder = new();
        var dummyFilterExpression = new TestableTestCaseFilterExpression();
        TestableRunContext runContext = new(() => dummyFilterExpression);
        ITestCaseFilterExpression? filterExpression = _testMethodFilter.GetFilterExpression(runContext, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filterExpression.Should().Be(dummyFilterExpression);
        filterHasError.Should().BeFalse();
    }

    /// <summary>
    /// GetFilterExpression should return valid test case filter expression if DiscoveryContext has GetTestCaseFilter.
    /// </summary>
    public void GetFilterExpressionForDiscoveryContextWithGetTestCaseFilterReturnsValidTestCaseFilterExpression()
    {
        TestableTestExecutionRecorder recorder = new();
        var dummyFilterExpression = new TestableTestCaseFilterExpression();
        TestableDiscoveryContextWithGetTestCaseFilter discoveryContext = new(() => dummyFilterExpression);
        ITestCaseFilterExpression? filterExpression = _testMethodFilter.GetFilterExpression(discoveryContext, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filterExpression.Should().Be(dummyFilterExpression);
        filterHasError.Should().BeFalse();
    }

    /// <summary>
    /// GetFilterExpression should return null test case filter expression in case DiscoveryContext doesn't have GetTestCaseFilter.
    /// </summary>
    public void GetFilterExpressionForDiscoveryContextWithoutGetTestCaseFilterReturnsNullTestCaseFilterExpression()
    {
        TestableTestExecutionRecorder recorder = new();
        TestableDiscoveryContextWithoutGetTestCaseFilter discoveryContext = new();
        ITestCaseFilterExpression? filterExpression = _testMethodFilter.GetFilterExpression(discoveryContext, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filterExpression.Should().BeNull();
        filterHasError.Should().BeFalse();
    }

    public void GetFilterExpressionForRunContextGetTestCaseFilterThrowingExceptionReturnsNullWithFilterHasErrorTrue()
    {
        TestableTestExecutionRecorder recorder = new();
        TestableRunContext runContext = new(() => throw new TestPlatformFormatException("DummyException"));
        ITestCaseFilterExpression? filterExpression = _testMethodFilter.GetFilterExpression(runContext, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filterExpression.Should().BeNull();
        filterHasError.Should().BeTrue();
        recorder.Message.Should().Be("DummyException");
        recorder.TestMessageLevel.Should().Be(TestMessageLevel.Error);
    }

    /// <summary>
    /// GetFilterExpression should return null filter expression and filterHasError as true in case GetTestCaseFilter throws exception.
    /// </summary>
    public void GetFilterExpressionForDiscoveryContextWithGetTestCaseFilterThrowingExceptionReturnsNullWithFilterHasErrorTrue()
    {
        TestableTestExecutionRecorder recorder = new();
        TestableDiscoveryContextWithGetTestCaseFilter discoveryContext = new(() => throw new TestPlatformFormatException("DummyException"));
        ITestCaseFilterExpression? filterExpression = _testMethodFilter.GetFilterExpression(discoveryContext, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filterExpression.Should().BeNull();
        filterHasError.Should().BeTrue();
        recorder.Message.Should().Be("DummyException");
        recorder.TestMessageLevel.Should().Be(TestMessageLevel.Error);
    }

    public void GetTestElementFilterForNullContextReturnsNull()
    {
        TestableTestExecutionRecorder recorder = new();
        ITestElementFilter? filter = _testMethodFilter.GetTestElementFilter(null, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filter.Should().BeNull();
        filterHasError.Should().BeFalse();
    }

    public void GetTestElementFilterForContextWithoutFilterReturnsNull()
    {
        TestableTestExecutionRecorder recorder = new();
        TestableDiscoveryContextWithoutGetTestCaseFilter discoveryContext = new();
        ITestElementFilter? filter = _testMethodFilter.GetTestElementFilter(discoveryContext, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filter.Should().BeNull();
        filterHasError.Should().BeFalse();
    }

    public void GetTestElementFilterMatchesElementsUsingUnderlyingFilterExpression()
    {
        TestableTestExecutionRecorder recorder = new();
        MatchingTestCaseFilterExpression matchingFilterExpression = new(testCase => testCase.DisplayName == "M1");
        TestableRunContext runContext = new(() => matchingFilterExpression);

        ITestElementFilter? filter = _testMethodFilter.GetTestElementFilter(runContext, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filter.Should().NotBeNull();
        filterHasError.Should().BeFalse();

        var matching = new UnitTestElement(new TestMethod("M1", "C", "A", displayName: "M1"));
        var nonMatching = new UnitTestElement(new TestMethod("M2", "C", "A", displayName: "M2"));

        filter!.Matches(matching).Should().BeTrue();
        filter.Matches(nonMatching).Should().BeFalse();
    }

    public void GetTestElementFilterForFilterErrorReturnsNullWithFilterHasErrorTrue()
    {
        TestableTestExecutionRecorder recorder = new();
        TestableRunContext runContext = new(() => throw new TestPlatformFormatException("DummyException"));
        ITestElementFilter? filter = _testMethodFilter.GetTestElementFilter(runContext, recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filter.Should().BeNull();
        filterHasError.Should().BeTrue();
        recorder.Message.Should().Be("DummyException");
        recorder.TestMessageLevel.Should().Be(TestMessageLevel.Error);
    }

    [DummyTestClass]
    internal class DummyTestClassWithTestMethods
    {
        public TestContext TestContext { get; set; } = null!;

        [TestMethod]
        public void TestMethod()
        {
        }
    }

    private class TestableTestExecutionRecorder : IMessageLogger
    {
        public TestMessageLevel TestMessageLevel { get; set; }

        public string? Message { get; set; }

        public void SendMessage(TestMessageLevel testMessageLevel, string message)
        {
            TestMessageLevel = testMessageLevel;
            Message = message;
        }
    }

    private sealed class TestableRunContext : IRunContext
    {
        private readonly Func<ITestCaseFilterExpression?> _getFilter;

        public TestableRunContext(Func<ITestCaseFilterExpression?> getFilter) => _getFilter = getFilter;

        public IRunSettings? RunSettings { get; }

        public bool KeepAlive { get; }

        public bool InIsolation { get; }

        public bool IsDataCollectionEnabled { get; }

        public bool IsBeingDebugged { get; }

        public string? TestRunDirectory { get; }

        public string? SolutionDirectory { get; }

        public ITestCaseFilterExpression? GetTestCaseFilter(
            IEnumerable<string>? supportedProperties,
            Func<string, TestProperty?> propertyProvider) => _getFilter();
    }

    private class TestableDiscoveryContextWithGetTestCaseFilter : IDiscoveryContext
    {
        private readonly Func<ITestCaseFilterExpression> _getFilter;

        public TestableDiscoveryContextWithGetTestCaseFilter(Func<ITestCaseFilterExpression> getFilter) => _getFilter = getFilter;

        public IRunSettings? RunSettings { get; }

        public ITestCaseFilterExpression GetTestCaseFilter(IEnumerable<string> supportedProperties, Func<string, TestProperty> propertyProvider) => _getFilter();
    }

    private class TestableDiscoveryContextWithoutGetTestCaseFilter : IDiscoveryContext
    {
        public IRunSettings? RunSettings { get; }
    }

    private sealed class TestableTestCaseFilterExpression : ITestCaseFilterExpression
    {
        public string TestCaseFilterValue => string.Empty;

        public bool MatchTestCase(TestCase testCase, Func<string, object?> propertyValueProvider) => throw new NotImplementedException();
    }

    private sealed class MatchingTestCaseFilterExpression : ITestCaseFilterExpression
    {
        private readonly Func<TestCase, bool> _matchTestCase;

        public MatchingTestCaseFilterExpression(Func<TestCase, bool> matchTestCase) => _matchTestCase = matchTestCase;

        public string TestCaseFilterValue => string.Empty;

        public bool MatchTestCase(TestCase testCase, Func<string, object?> propertyValueProvider) => _matchTestCase(testCase);
    }

    private class DummyTestClassAttribute : TestClassAttribute;

    public void TraitFilteringUsesFirstCaseInsensitiveMatchAndRejectsAbsentTraits()
    {
        var testCase = new TestCase("Namespace.Type.Method", EngineConstants.ExecutorUri, "source.dll");
        testCase.Traits.Add(new Trait("Unrelated", "ignore"));
        testCase.Traits.Add(new Trait("Platform", "first"));
        testCase.Traits.Add(new Trait("platform", "second"));

        _testMethodFilter.PropertyValueProvider(testCase, "PLATFORM").Should().Be("first");
        _testMethodFilter.PropertyValueProvider(testCase, "missing").Should().BeNull();
        _testMethodFilter.PropertyValueProvider(testCase, "Priority").Should().BeNull();
    }

    public void DiscoveryCallbackFailurePreservesTheOriginalException()
    {
        var failure = new InvalidOperationException("discovery filter failed");
        var context = new TestableDiscoveryContextWithGetTestCaseFilter(() => throw failure);
        var recorder = new TestableTestExecutionRecorder();
        Action get = () => _testMethodFilter.GetFilterExpression(context, recorder.ToAdapterMessageLogger(), out _);

        get.Should().ThrowExactly<InvalidOperationException>().Which.Should().BeSameAs(failure);
        recorder.Message.Should().BeNull();
    }

    public void IncompatibleDiscoveryFilterIsReportedAsAWarning()
    {
        var recorder = new TestableTestExecutionRecorder();

        ITestCaseFilterExpression? filter = _testMethodFilter.GetFilterExpression(
            new IncompatibleDiscoveryContext(), recorder.ToAdapterMessageLogger(), out bool filterHasError);

        filter.Should().BeNull();
        filterHasError.Should().BeFalse();
        recorder.TestMessageLevel.Should().Be(TestMessageLevel.Warning);
        recorder.Message.Should().Contain(nameof(ITestCaseFilterExpression));
    }

    private sealed class IncompatibleDiscoveryContext : IDiscoveryContext
    {
        public IRunSettings? RunSettings => null;

        public object GetTestCaseFilter(IEnumerable<string> supportedProperties, Func<string, TestProperty> propertyProvider)
            => "not a filter expression";
    }
}
