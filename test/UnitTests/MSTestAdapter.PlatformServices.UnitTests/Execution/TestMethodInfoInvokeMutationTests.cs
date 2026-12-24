// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Diagnostics;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;

using Moq;

using TestFramework.ForTestingMSTest;

using TestFailedException = Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel.TestFailedException;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class TestMethodInfoInvokeMutationTests : TestContainer
{
    private static readonly TimeSpan BodyDuration = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan ResultFilesDelay = TimeSpan.FromSeconds(2);

    public void ParameterTypesAreCachedAcrossCalls()
    {
        using var harness = new InvokeHarness(nameof(Fixture.TestMethodWithParameter));

        harness.Subject.ParameterTypes.Should().BeSameAs(harness.Subject.ParameterTypes);
    }

    public async Task InvokeAsyncReportsTheDurationOfTheTestBody()
    {
        using var harness = new InvokeHarness(nameof(Fixture.TestMethod));

        TestResult result = await harness.Subject.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        result.Duration.Should().BeGreaterThan(TimeSpan.Zero, because: "the stopwatch measures the test body");
    }

    public async Task InvokeAsyncStopsMeasuringTheDurationBeforeCollectingTheResultFiles()
    {
        using var harness = new InvokeHarness(nameof(Fixture.TestMethod));
        var sinceInvocation = Stopwatch.StartNew();
        TimeSpan? elapsedBeforeCollection = null;
        harness.Context.Setup(context => context.GetResultFiles()).Returns(() =>
        {
            elapsedBeforeCollection = sinceInvocation.Elapsed;
            Thread.Sleep(ResultFilesDelay);
            return null;
        });

        TestResult result = await harness.Subject.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        elapsedBeforeCollection.Should().NotBeNull(because: "the result files are collected for every attempt");
        result.Duration.Should().BeLessThanOrEqualTo(elapsedBeforeCollection!.Value, because: "collecting the result files happens after the test duration was measured");
    }

    public async Task InvokeAsyncTagsTheAttemptActivityWithTheOutcome()
    {
        using var harness = new InvokeHarness(nameof(Fixture.TestMethod));
        var activity = new RecordingActivity();
        MSTestInstrumentation.SetActivityFactory((name, _) => name == MSTestInstrumentation.ActivityNames.TestAttempt ? activity : null);

        TestResult result = await harness.Subject.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        activity.Tags.Should().ContainSingle().Which.Should().Be(new KeyValuePair<string, object?>(MSTestInstrumentation.Attributes.AttemptOutcome, nameof(UnitTestOutcome.Passed)));
    }

    // Cleanup code reads TestContext.TestException, which must be the user exception rather than the internal TestFailedException wrapper.
    public async Task InvokeAsyncExposesTheUnwrappedTestExceptionToTheTestContext()
    {
        using var harness = new InvokeHarness(nameof(Fixture.FailingTestMethod));

        TestResult result = await harness.Subject.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        result.TestFailureException.Should().BeOfType<TestFailedException>().Which.InnerException.Should().BeOfType<InvalidOperationException>();
        harness.Context.Verify(
            context => context.SetException(It.Is<Exception?>(exception => exception is InvalidOperationException && exception.Message == Fixture.FailureMessage)),
            Times.Once());
        harness.Context.Verify(context => context.SetException(It.IsAny<Exception?>()), Times.Once());
    }

    private sealed class InvokeHarness : IDisposable
    {
        private readonly IPlatformServiceProvider _previousProvider;

        public InvokeHarness(string methodName)
        {
            _previousProvider = PlatformServiceProvider.Instance;
            var services = new TestablePlatformServiceProvider();
            services.SetReflectionOperations(new ReflectionOperations());
            PlatformServiceProvider.Instance = services;

            Type fixtureType = typeof(Fixture);
            Context = new Mock<ITestContext>();
            Context.SetupGet(context => context.Context).Returns(new TestContextImplementation(null, fixtureType.FullName, new Dictionary<string, object?>(), null, null));
            var classInfo = new TestClassInfo(fixtureType, fixtureType.GetConstructor(Type.EmptyTypes), true, new TestClassAttribute(), new TestAssemblyInfo(fixtureType.Assembly));
            Subject = new TestMethodInfo(fixtureType.GetMethod(methodName)!, classInfo)
            {
                TestContext = Context.Object,
            };
        }

        public Mock<ITestContext> Context { get; }

        public TestMethodInfo Subject { get; }

        public void Dispose()
        {
            MSTestInstrumentation.SetActivityFactory(null);
            PlatformServiceProvider.Instance = _previousProvider;
        }
    }

    private sealed class RecordingActivity : IMSTestActivity
    {
        public List<KeyValuePair<string, object?>> Tags { get; } = [];

        public void SetTag(string key, object? value)
            => Tags.Add(new(key, value));

        public void SetFailed(string? description)
        {
        }

        public void RecordException(Exception exception)
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class Fixture
    {
        public const string FailureMessage = "user failure";

        public void TestMethod()
            => Thread.Sleep(BodyDuration);

        public void FailingTestMethod()
            => throw new InvalidOperationException(FailureMessage);

        public void TestMethodWithParameter(int value)
        {
        }
    }
}
