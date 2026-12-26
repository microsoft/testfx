// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if NETFRAMEWORK
using System.Data;
using System.Data.Common;
#endif

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Resources;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;

using Moq;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

/// <summary>
/// The test method info tests.
/// </summary>
public class TestMethodInfoTests : TestContainer
{
    private sealed class MockResultFilesTestContext : TestContext, ITestContext
    {
        private readonly IList<string> _resultFiles;

        public MockResultFilesTestContext(IList<string> resultFiles)
            => _resultFiles = resultFiles;

        public TestContext Context => this;

        public override IDictionary<string, object?> Properties => new Dictionary<string, object?>();

#if NETFRAMEWORK
        public override DataRow? DataRow => null;

        public override DbConnection? DataConnection => null;
#endif

        public void AddProperty(string propertyName, string propertyValue)
        {
        }

        public override void AddResultFile(string fileName)
        {
        }

        public void ClearDiagnosticMessages()
        {
        }

        public override void DisplayMessage(MessageLevel messageLevel, string message)
        {
        }

        public string? GetDiagnosticMessages()
            => null;

        public IList<string>? GetResultFiles()
            => _resultFiles;

        public void SetDataConnection(object? dbConnection)
        {
        }

        public void SetDataRow(object? dataRow)
        {
        }

        public void SetDisplayName(string? displayName)
        {
        }

        public void SetException(Exception? exception)
        {
        }

        public void SetOutcome(UnitTestOutcome outcome)
        {
        }

        public void SetTestData(object?[]? data)
        {
        }

        public bool TryGetPropertyValue(string propertyName, out object? propertyValue)
        {
            propertyValue = null;
            return false;
        }

        public override void Write(string? message)
        {
        }

        public override void Write(string format, params object?[] args)
        {
        }

        public override void WriteLine(string? message)
        {
        }

        public override void WriteLine(string format, params object?[] args)
        {
        }
    }

    private readonly TestMethodInfo _testMethodInfo;

    private readonly MethodInfo _methodInfo;

    private readonly TestClassAttribute _classAttribute;

    private readonly TestMethodAttribute _testMethodAttribute;

    private readonly TestAssemblyInfo _testAssemblyInfo;

    private readonly ConstructorInfo _constructorInfo;

    private readonly TestContextImplementation _testContextImplementation;
    private readonly IDisposable _scopedTestContextDisposable;
    private readonly TestClassInfo _testClassInfo;

    public TestMethodInfoTests()
    {
        _constructorInfo = typeof(DummyTestClass).GetConstructor([])!;
        _methodInfo = typeof(DummyTestClass).GetMethods().Single(m => m.Name.Equals("DummyTestMethod", StringComparison.Ordinal));
        _classAttribute = new TestClassAttribute();
        _testMethodAttribute = new TestMethodAttribute();

        _testAssemblyInfo = new TestAssemblyInfo(typeof(DummyTestClass).Assembly);
        var testMethod = new TestMethod("dummyTestName", "dummyClassName", "dummyAssemblyName", displayName: null);
        _testContextImplementation = new TestContextImplementation(testMethod, null, new Dictionary<string, object?>(), null, null);
        _scopedTestContextDisposable = TestContextImplementation.SetCurrentTestContext(_testContextImplementation);
        _testClassInfo = new TestClassInfo(typeof(DummyTestClass), _constructorInfo, true, _classAttribute, _testAssemblyInfo);

        _testMethodInfo = new TestMethodInfo(
            _methodInfo,
            parent: _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        // Reset test hooks
        DummyTestClass.TestConstructorMethodBody = () => { };
        DummyTestClass.TestContextSetterBody = value => { };
        DummyTestClass.TestInitializeMethodBody = value => { };
        DummyTestClass.TestInitializeMethodBodyAsync = _ => Task.CompletedTask;
        DummyTestClass.TestMethodBody = instance => { };
        DummyTestClass.DummyAsyncTestMethodBody = () => Task.CompletedTask;
        DummyTestClass.TestCleanupMethodBody = value => { };
        DummyTestClass.TestCleanupMethodBodyAsync = _ => Task.CompletedTask;
        DummyTestClass.GlobalTestInitializeMethodBodyAsync = _ => Task.CompletedTask;
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ => Task.CompletedTask;
    }

    protected override void Dispose(bool disposing)
    {
        if (!IsDisposed)
        {
            _scopedTestContextDisposable.Dispose();
            base.Dispose(disposing);
        }
    }

    public void SetArgumentsShouldSetArgumentsNeededForCurrentTestRun()
    {
        object[] arguments = [10, 20, 30];
        _testMethodInfo.SetArguments(arguments);

        _testMethodInfo.Arguments!.Length.Should().Be(3);
        ((int?)_testMethodInfo.Arguments[0]).Should().Be(10);
        ((int?)_testMethodInfo.Arguments[1]).Should().Be(20);
        ((int?)_testMethodInfo.Arguments[2]).Should().Be(30);
    }

    public async Task InvokeAsyncKeepsAttemptIdentityThroughHooksAndDoesNotRelabelEarlierContinuations()
    {
        var observations = new List<(string Phase, Guid? Id)>();
        ExecutionContext? capturedExecutionContext = null;
        DummyTestClass.GlobalTestInitializeMethodBodyAsync = _ =>
        {
            observations.Add(("global initialize", _testContextImplementation.TestAttemptId));
            return Task.CompletedTask;
        };
        DummyTestClass.TestConstructorMethodBody = () => observations.Add(("constructor", _testContextImplementation.TestAttemptId));
        DummyTestClass.TestInitializeMethodBody = _ => observations.Add(("initialize", _testContextImplementation.TestAttemptId));
        DummyTestClass.TestMethodBody = _ =>
        {
            observations.Add(("body", _testContextImplementation.TestAttemptId));
            capturedExecutionContext ??= ExecutionContext.Capture();
        };
        DummyTestClass.TestCleanupMethodBody = _ => observations.Add(("cleanup", _testContextImplementation.TestAttemptId));
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ =>
        {
            observations.Add(("global cleanup", _testContextImplementation.TestAttemptId));
            return Task.CompletedTask;
        };
        _testAssemblyInfo.GlobalTestInitializations.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyNonAsyncGlobalTestInitializeMethod))!, null));
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestInitializeMethod))!;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testMethodInfo.TestContext = _testContextImplementation;

        foreach (TimeoutInfo timeout in new[]
        {
            TimeoutInfo.FromTimeout(0),
            TimeoutInfo.FromTimeout(30_000),
            TimeoutInfo.FromTimeoutAttribute(new TimeoutAttribute(30_000) { CooperativeCancellation = true }),
        })
        {
            _testMethodInfo.TimeoutInfo = timeout;
            observations.Clear();
            capturedExecutionContext = null;

            TestResult firstResult = await _testMethodInfo.InvokeAsync(null);
            firstResult.Outcome.Should().Be(UnitTestOutcome.Passed, firstResult.ExceptionMessage);
            _testContextImplementation.TestAttemptId.Should().BeNull("an invocation must not leak its identity to its caller");

            using ExecutionContext? earlierContext = capturedExecutionContext;

            TestResult secondResult = await _testMethodInfo.InvokeAsync(null);
            secondResult.Outcome.Should().Be(UnitTestOutcome.Passed, secondResult.ExceptionMessage);
            _testContextImplementation.TestAttemptId.Should().BeNull("an invocation must not leak its identity to its caller");

            observations.Select(o => o.Phase).Should().Equal(
                "global initialize", "constructor", "initialize", "body", "cleanup", "global cleanup",
                "global initialize", "constructor", "initialize", "body", "cleanup", "global cleanup");
            Guid? firstId = observations[0].Id;
            Guid? secondId = observations[6].Id;
            firstId.Should().NotBeNull().And.NotBe(Guid.Empty);
            secondId.Should().NotBeNull().And.NotBe(Guid.Empty).And.NotBe(firstId.GetValueOrDefault());
            observations.Take(6).Select(o => o.Id).Should().OnlyContain(id => id == firstId);
            observations.Skip(6).Select(o => o.Id).Should().OnlyContain(id => id == secondId);
            ExecutionContext.Run(
                earlierContext!,
                _ => _testContextImplementation.TestAttemptId.Should().Be(firstId, "earlier asynchronous work must retain its own attempt identity"),
                null);
        }
    }

    public async Task InvokeAsyncUsesTheCustomDisplayNameForTheAttemptActivity()
    {
        const string displayName = "custom attempt display";
        TestContextImplementation context = new(
            new TestMethod("dummyTestName", "dummyClassName", "dummyAssemblyName", displayName),
            null,
            new Dictionary<string, object?>(),
            null,
            null);
        context.SetDisplayName(displayName);

        List<KeyValuePair<string, object?>>? attemptTags = null;
        Guid? attemptId = null;
        MSTestInstrumentation.SetActivityFactory((name, tags) =>
        {
            if (name == MSTestInstrumentation.ActivityNames.TestAttempt)
            {
                attemptTags = tags is null ? [] : [.. tags];
                attemptId = context.TestAttemptId;
            }

            return null;
        });

        _testMethodInfo.TestContext = context;
        using IDisposable contextScope = TestContextImplementation.SetCurrentTestContext(context);

        try
        {
            TestResult result = await _testMethodInfo.InvokeAsync(null);

            result.Outcome.Should().Be(UnitTestOutcome.Passed);
            attemptTags.Should().Contain(new KeyValuePair<string, object?>(MSTestInstrumentation.Attributes.TestMethod, displayName));
            attemptId.Should().NotBeNull();
            attemptTags.Should().Contain(new KeyValuePair<string, object?>(
                MSTestInstrumentation.Attributes.AttemptId,
                attemptId!.Value.ToString("D")));
        }
        finally
        {
            MSTestInstrumentation.SetActivityFactory(null);
        }
    }

    public async Task InvokeAsyncInjectsCurrentCancellationTokenForSupportedReturnTypes()
    {
        string[] methodNames =
        [
            nameof(CancellationTokenInvocationFixture.TokenOnly),
            nameof(CancellationTokenInvocationFixture.TaskTokenOnly),
            nameof(CancellationTokenInvocationFixture.ValueTaskTokenOnly),
        ];
        foreach (string methodName in methodNames)
        {
            foreach (object?[]? arguments in new object?[]?[] { null, [] })
            {
                CancellationToken expectedToken = _testContextImplementation.CancellationToken;
                int bodyCalls = 0;
                int cancellations = 0;
                CancellationTokenInvocationFixture instance = new()
                {
                    Body = token =>
                    {
                        bodyCalls++;
                        token.Should().Be(expectedToken);
                        token.IsCancellationRequested.Should().BeFalse();
                        using CancellationTokenRegistration registration = token.Register(() => cancellations++);

                        _testContextImplementation.CancellationTokenSource.Cancel();

                        cancellations.Should().Be(1);
                        token.IsCancellationRequested.Should().BeTrue();
                    },
                };
                TestMethodInfo method = CreateCancellationTokenTestMethod(methodName);
                using IDisposable factoryScope = UseCancellationTokenInstances(instance);

                TestResult result = await method.InvokeAsync(arguments);

                result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
                bodyCalls.Should().Be(1);
                cancellations.Should().Be(1);
                method.Arguments.Should().BeNull();
                _testContextImplementation.TestData.Should().BeNull();
            }
        }
    }

    public async Task InvokeAsyncBindsCancellationTokenAfterInitializeAndInsideTimeoutScope()
    {
        foreach (bool cooperativeTimeout in new[] { false, true })
        {
            foreach (bool retainedExecutionContext in new[] { false, true })
            {
                CancellationToken originalToken = _testContextImplementation.CancellationToken;
                using CancellationTokenSource initializedSource = new();
                int bodyCalls = 0;
                int cancellations = 0;
                CancellationTokenInvocationFixture instance = new()
                {
                    InitializeBody = () => _testContextImplementation.CancellationTokenSource = initializedSource,
                    Body = token =>
                    {
                        bodyCalls++;
                        token.Should().Be(initializedSource.Token).And.NotBe(originalToken);
                        token.Should().Be(_testContextImplementation.CancellationToken);
                        using CancellationTokenRegistration registration = token.Register(() => cancellations++);

                        initializedSource.Cancel();

                        cancellations.Should().Be(1);
                    },
                };
                TestMethodInfo method = CreateCancellationTokenTestMethod(nameof(CancellationTokenInvocationFixture.TokenOnly));
                method.Parent.TestInitializeMethod = typeof(CancellationTokenInvocationFixture).GetMethod(nameof(CancellationTokenInvocationFixture.Initialize))!;
                if (cooperativeTimeout)
                {
                    method.TimeoutInfo = TimeoutInfo.FromTimeoutAttribute(new TimeoutAttribute(60_000) { CooperativeCancellation = true });
                }

                using IDisposable factoryScope = UseCancellationTokenInstances(instance);
                if (retainedExecutionContext)
                {
                    typeof(TestMethodInfo).GetField("_executionContext", BindingFlags.Instance | BindingFlags.NonPublic)!
                        .SetValue(method, ExecutionContext.Capture()!);
                }

                TestResult result = await method.InvokeAsync(null);

                result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
                bodyCalls.Should().Be(1, "cooperative timeout: {0}, retained context: {1}", cooperativeTimeout, retainedExecutionContext);
                cancellations.Should().Be(1);
            }
        }
    }

    public async Task InvokeAsyncRefreshesInjectedCancellationTokenForRepeatedRows()
    {
        List<CancellationToken> observedTokens = [];
        int cancellations = 0;
        Action<CancellationToken> body = token =>
        {
            token.Should().Be(_testContextImplementation.CancellationToken);
            token.IsCancellationRequested.Should().BeFalse();
            observedTokens.Add(token);
            using CancellationTokenRegistration registration = token.Register(() => cancellations++);
            _testContextImplementation.CancellationTokenSource.Cancel();
        };
        CancellationTokenInvocationFixture first = new() { Body = body };
        CancellationTokenInvocationFixture second = new() { Body = body };
        TestMethodInfo method = CreateCancellationTokenTestMethod(nameof(CancellationTokenInvocationFixture.DataAndToken));
        object?[] userData = [41];
        method.SetArguments(userData);
        _testContextImplementation.SetTestData(userData);
        using IDisposable factoryScope = UseCancellationTokenInstances(first, second);

        TestResult firstResult = await method.InvokeAsync(null);
        TestResult secondResult = await method.InvokeAsync(null);

        firstResult.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", firstResult.TestFailureException);
        secondResult.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", secondResult.TestFailureException);
        first.ReceivedData.Should().Equal(41);
        second.ReceivedData.Should().Equal(41);
        observedTokens.Should().HaveCount(2);
        observedTokens[1].Should().NotBe(observedTokens[0]);
        cancellations.Should().Be(2);
        userData.Should().Equal(41);
        method.Arguments.Should().Equal(41);
        _testContextImplementation.TestData.Should().Equal(41);
    }

    public async Task InvokeAsyncPreservesExplicitCancellationTokenArguments()
    {
        (string Method, object Data, object?[] ExpectedData)[] cases =
        [
            (nameof(CancellationTokenInvocationFixture.DataAndToken), 43, [43]),
            (nameof(CancellationTokenInvocationFixture.SingleArrayAndToken), new object?[] { 17, "array" }, [17, "array"]),
            (nameof(CancellationTokenInvocationFixture.OptionalSingleArrayAndToken), new object?[] { 17, "array" }, [17, "array"]),
        ];
        foreach ((string methodName, object data, object?[] expectedData) in cases)
        {
            using CancellationTokenSource suppliedSource = new();
            foreach (object? suppliedValue in new object?[] { suppliedSource.Token, CancellationToken.None, null })
            {
                CancellationToken expectedToken = suppliedValue is CancellationToken token ? token : CancellationToken.None;
                int bodyCalls = 0;
                int cancellations = 0;
                CancellationTokenInvocationFixture instance = new()
                {
                    Body = actualToken =>
                    {
                        bodyCalls++;
                        actualToken.Should().Be(expectedToken).And.NotBe(_testContextImplementation.CancellationToken);
                        using CancellationTokenRegistration registration = actualToken.Register(() => cancellations++);

                        suppliedSource.Cancel();

                        cancellations.Should().Be(expectedToken.CanBeCanceled ? 1 : 0);
                        _testContextImplementation.CancellationToken.IsCancellationRequested.Should().BeFalse();
                    },
                };
                TestMethodInfo method = CreateCancellationTokenTestMethod(methodName);
                using IDisposable factoryScope = UseCancellationTokenInstances(instance);

                TestResult result = await method.InvokeAsync([data, suppliedValue]);

                result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
                instance.ReceivedData.Should().Equal(expectedData);
                bodyCalls.Should().Be(1);
            }
        }
    }

    public async Task InvokeAsyncResolvesOptionalDataButInjectsOmittedOptionalCancellationToken()
    {
        (object?[] Data, object?[] Expected)[] cases =
        [
            ([], [7, "fallback"]),
            ([11], [11, "fallback"]),
            ([13, "provided"], [13, "provided"]),
        ];
        foreach ((object?[] data, object?[] expected) in cases)
        {
            foreach (bool storedArguments in new[] { false, true })
            {
                int cancellations = 0;
                CancellationTokenInvocationFixture instance = new()
                {
                    Body = token =>
                    {
                        token.Should().Be(_testContextImplementation.CancellationToken).And.NotBe(CancellationToken.None);
                        using CancellationTokenRegistration registration = token.Register(() => cancellations++);
                        _testContextImplementation.CancellationTokenSource.Cancel();
                    },
                };
                TestMethodInfo method = CreateCancellationTokenTestMethod(nameof(CancellationTokenInvocationFixture.OptionalDataAndToken));
                if (storedArguments)
                {
                    method.SetArguments(data);
                }

                using IDisposable factoryScope = UseCancellationTokenInstances(instance);

                TestResult result = await method.InvokeAsync(storedArguments ? null : data);

                result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
                instance.ReceivedData.Should().Equal(expected);
                cancellations.Should().Be(1);
                data.Should().NotContain(item => item is CancellationToken);
            }
        }
    }

    public async Task InvokeAsyncPreservesSingleObjectArrayDataBeforeInjectingCancellationToken()
    {
        CancellationToken? receivedToken = null;
        CancellationTokenInvocationFixture instance = new() { Body = token => receivedToken = token };
        TestMethodInfo method = CreateCancellationTokenTestMethod(nameof(CancellationTokenInvocationFixture.SingleArrayAndToken));
        object?[] userData = [17, "array"];
        method.SetArguments(userData);
        _testContextImplementation.SetTestData(userData);
        using IDisposable factoryScope = UseCancellationTokenInstances(instance);

        TestResult result = await method.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        instance.ReceivedData.Should().Equal(17, "array");
        receivedToken.Should().Be(_testContextImplementation.CancellationToken);
        userData.Should().Equal(17, "array");
        method.Arguments.Should().Equal(17, "array");
        _testContextImplementation.TestData.Should().Equal(17, "array");
    }

    public async Task InvokeAsyncPacksSingletonObjectArrayBeforeInjectingCancellationToken()
    {
        foreach (string methodName in new[] { nameof(CancellationTokenInvocationFixture.SingleArrayAndToken), nameof(CancellationTokenInvocationFixture.OptionalSingleArrayAndToken) })
        {
            foreach (bool storedArguments in new[] { false, true })
            {
                CancellationToken? receivedToken = null;
                CancellationTokenInvocationFixture instance = new() { Body = token => receivedToken = token };
                TestMethodInfo method = CreateCancellationTokenTestMethod(methodName);
                object?[] userData = [7];
                if (storedArguments)
                {
                    method.SetArguments(userData);
                }

                _testContextImplementation.SetTestData(userData);
                using IDisposable factoryScope = UseCancellationTokenInstances(instance);

                TestResult result = await method.InvokeAsync(storedArguments ? null : userData);

                result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
                instance.ReceivedData.Should().Equal(7);
                receivedToken.Should().Be(_testContextImplementation.CancellationToken);
                userData.Should().Equal(7);
                _testContextImplementation.TestData.Should().BeSameAs(userData);
            }
        }
    }

    public async Task InvokeAsyncPreservesWrappedObjectArrayBeforeInjectingCancellationToken()
    {
        string[] methodNames =
        [
            nameof(CancellationTokenInvocationFixture.SingleArrayAndToken),
            nameof(CancellationTokenInvocationFixture.OptionalSingleArrayAndToken),
        ];
        foreach (string methodName in methodNames)
        {
            foreach (object?[] values in new object?[][] { [17, "array"], [], [new object[] { 19, "nested" }] })
            {
                foreach (bool storedArguments in new[] { false, true })
                {
                    CancellationToken? receivedToken = null;
                    CancellationTokenInvocationFixture instance = new() { Body = token => receivedToken = token };
                    TestMethodInfo method = CreateCancellationTokenTestMethod(methodName);
                    object?[] userData = [values];
                    if (storedArguments)
                    {
                        method.SetArguments(userData);
                    }

                    _testContextImplementation.SetTestData(userData);
                    using IDisposable factoryScope = UseCancellationTokenInstances(instance);

                    TestResult result = await method.InvokeAsync(storedArguments ? null : userData);

                    result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
                    instance.ReceivedData.Should().BeSameAs(values);
                    instance.ReceivedData.Should().Equal(values);
                    receivedToken.Should().Be(_testContextImplementation.CancellationToken);
                    userData.Should().ContainSingle().Which.Should().BeSameAs(values);
                    _testContextImplementation.TestData.Should().BeSameAs(userData);
                    if (storedArguments)
                    {
                        method.Arguments.Should().BeSameAs(userData);
                    }
                }
            }
        }
    }

    public async Task InvokeAsyncInfersGenericDataBeforeInjectingCancellationToken()
    {
        foreach ((object value, Type expectedType) in new (object, Type)[] { (19, typeof(int)), ("generic", typeof(string)) })
        {
            CancellationToken? receivedToken = null;
            CancellationTokenInvocationFixture instance = new() { Body = token => receivedToken = token };
            TestMethodInfo method = CreateCancellationTokenTestMethod(nameof(CancellationTokenInvocationFixture.GenericDataAndToken));
            method.SetArguments([value]);
            using IDisposable factoryScope = UseCancellationTokenInstances(instance);

            TestResult result = await method.InvokeAsync(null);

            result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
            instance.ReceivedData.Should().Equal(value);
            instance.GenericType.Should().Be(expectedType);
            receivedToken.Should().Be(_testContextImplementation.CancellationToken);
        }
    }

    public async Task InvokeAsyncPreservesParamsCancellationTokenArrays()
    {
        using CancellationTokenSource suppliedSource = new();
        object?[][] rows = [[], [CancellationToken.None], [suppliedSource.Token, new CancellationToken(canceled: true)]];
        foreach (object?[] data in rows)
        {
            int bodyCalls = 0;
            CancellationTokenInvocationFixture instance = new() { Body = _ => bodyCalls++ };
            TestMethodInfo method = CreateCancellationTokenTestMethod(nameof(CancellationTokenInvocationFixture.ParamsTokens));
            method.SetArguments(data);
            _testContextImplementation.SetTestData(data);
            using IDisposable factoryScope = UseCancellationTokenInstances(instance);

            TestResult result = await method.InvokeAsync(null);

            result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
            bodyCalls.Should().Be(1);
            instance.ReceivedData.Should().ContainSingle().Which.Should().BeOfType<CancellationToken[]>()
                .Which.Should().Equal(data.Cast<CancellationToken>());
            method.Arguments.Should().ContainSingle().Which.Should().BeOfType<CancellationToken[]>()
                .Which.Should().Equal(data.Cast<CancellationToken>());
            _testContextImplementation.TestData.Should().Equal(data);
            _testContextImplementation.CancellationToken.IsCancellationRequested.Should().BeFalse();
        }
    }

    public async Task InvokeAsyncDoesNotInjectUnsupportedShapesOrRepairInvalidData()
    {
        (string Method, object?[]? Data)[] cases =
        [
            (nameof(CancellationTokenInvocationFixture.NullableToken), null),
            (nameof(CancellationTokenInvocationFixture.TokenSource), null),
            (nameof(CancellationTokenInvocationFixture.ByRefToken), null),
            (nameof(CancellationTokenInvocationFixture.NonTrailingToken), [23]),
            (nameof(CancellationTokenInvocationFixture.TwoDataAndToken), [23]),
            (nameof(CancellationTokenInvocationFixture.DataAndToken), ["wrong"]),
            (nameof(CancellationTokenInvocationFixture.DataAndToken), [23, CancellationToken.None, "extra"]),
        ];
        foreach ((string methodName, object?[]? data) in cases)
        {
            int bodyCalls = 0;
            CancellationTokenInvocationFixture instance = new() { Body = _ => bodyCalls++ };
            TestMethodInfo method = CreateCancellationTokenTestMethod(methodName);
            using IDisposable factoryScope = UseCancellationTokenInstances(instance);

            TestResult result = await method.InvokeAsync(data);

            result.Outcome.Should().Be(UnitTestOutcome.Error, "invalid case {0}: {1}", methodName, result.TestFailureException);
            result.TestFailureException.Should().BeOfType<TestFailedException>().Which.Outcome.Should().Be(UnitTestOutcome.Error);
            bodyCalls.Should().Be(0, "invalid case {0} must not reach user code", methodName);
        }
    }

    public async Task InvokeAsyncDoesNotInjectCancellationTokenIntoLifecycleMethods()
    {
        foreach (bool initialize in new[] { false, true })
        {
            int bodyCalls = 0;
            CancellationTokenInvocationFixture instance = new() { Body = _ => bodyCalls++ };
            TestMethodInfo method = CreateCancellationTokenTestMethod(nameof(CancellationTokenInvocationFixture.TokenOnly));
            MethodInfo tokenMethod = typeof(CancellationTokenInvocationFixture).GetMethod(nameof(CancellationTokenInvocationFixture.TokenOnly))!;
            if (initialize)
            {
                method.Parent.TestInitializeMethod = tokenMethod;
            }
            else
            {
                method.Parent.TestCleanupMethod = tokenMethod;
            }

            using IDisposable factoryScope = UseCancellationTokenInstances(instance);

            TestResult result = await method.InvokeAsync(null);

            result.Outcome.Should().Be(UnitTestOutcome.Error);
            result.TestFailureException.Should().BeOfType<TestFailedException>().Which.Outcome.Should().Be(UnitTestOutcome.Error);
            bodyCalls.Should().Be(initialize ? 0 : 1, "the lifecycle method must not receive an injected token");
        }
    }

    public void TestMethodInfoCtorShouldSetRetryAttributeToNullWhenNoRetryAttributeExists()
    {
        TestMethodInfo testMethodInfo = CreateTestMethodInfoForRetryAttributeTests(nameof(DummyTestClassWithRetryAttributeMethods.MethodWithoutRetryAttribute));

        testMethodInfo.RetryAttribute.Should().BeNull();
    }

    public void TestMethodInfoCtorShouldSetRetryAttributeWhenSingleRetryAttributeExists()
    {
        TestMethodInfo testMethodInfo = CreateTestMethodInfoForRetryAttributeTests(nameof(DummyTestClassWithRetryAttributeMethods.MethodWithRetryAttribute));

        testMethodInfo.RetryAttribute.Should().BeOfType<RetryAttribute>();
        ((RetryAttribute)testMethodInfo.RetryAttribute!).MaxRetryAttempts.Should().Be(3);
    }

    public void TestMethodInfoCtorShouldThrowWhenMultipleRetryBaseAttributesExist()
    {
        Action action = () => _ = CreateTestMethodInfoForRetryAttributeTests(nameof(DummyTestClassWithRetryAttributeMethods.MethodWithMultipleRetryAttributes));

        TypeInspectionException exception = action.Should().Throw<TypeInspectionException>().Which;
        exception.Message.Should().Be(string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_MultipleAttributesOnTestMethod,
            typeof(DummyTestClassWithRetryAttributeMethods).FullName,
            nameof(DummyTestClassWithRetryAttributeMethods.MethodWithMultipleRetryAttributes),
            nameof(RetryBaseAttribute)));
    }

    public void TestMethodInfoCtorShouldUseClassLevelRetryAttributeWhenMethodHasNone()
    {
        TestMethodInfo testMethodInfo = CreateTestMethodInfoForRetryAttributeTests<DummyTestClassWithClassLevelRetry>(
            nameof(DummyTestClassWithClassLevelRetry.MethodWithoutRetryAttribute));

        testMethodInfo.RetryAttribute.Should().BeOfType<RetryAttribute>();
        ((RetryAttribute)testMethodInfo.RetryAttribute!).MaxRetryAttempts.Should().Be(4);
    }

    public void TestMethodInfoCtorShouldPreferMethodLevelRetryAttributeOverClassLevel()
    {
        TestMethodInfo testMethodInfo = CreateTestMethodInfoForRetryAttributeTests<DummyTestClassWithClassLevelRetry>(
            nameof(DummyTestClassWithClassLevelRetry.MethodWithRetryAttribute));

        testMethodInfo.RetryAttribute.Should().BeOfType<RetryAttribute>();
        ((RetryAttribute)testMethodInfo.RetryAttribute!).MaxRetryAttempts.Should().Be(7);
    }

    public void TestMethodInfoCtorShouldPreferMethodLevelRetryEvenWhenSmallerThanClassLevel()
    {
        TestMethodInfo testMethodInfo = CreateTestMethodInfoForRetryAttributeTests<DummyTestClassWithClassLevelRetry>(
            nameof(DummyTestClassWithClassLevelRetry.MethodWithSmallerRetryAttribute));

        testMethodInfo.RetryAttribute.Should().BeOfType<RetryAttribute>();
        ((RetryAttribute)testMethodInfo.RetryAttribute!).MaxRetryAttempts.Should().Be(1);
    }

    public void TestMethodInfoCtorShouldNotInheritRetryAttributeFromBaseClass()
    {
        TestMethodInfo testMethodInfo = CreateTestMethodInfoForRetryAttributeTests<DerivedFromClassWithClassLevelRetry>(
            nameof(DerivedFromClassWithClassLevelRetry.MethodInDerivedClass));

        testMethodInfo.RetryAttribute.Should().BeNull();
    }

    public void TestMethodInfoCtorShouldThrowWhenMultipleClassLevelRetryBaseAttributesExist()
    {
        Action action = () => _ = CreateTestMethodInfoForRetryAttributeTests<DummyTestClassWithMultipleClassLevelRetryAttributes>(
            nameof(DummyTestClassWithMultipleClassLevelRetryAttributes.TestMethod));

        TypeInspectionException exception = action.Should().Throw<TypeInspectionException>().Which;
        exception.Message.Should().Be(string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_MultipleAttributesOnTestClass,
            typeof(DummyTestClassWithMultipleClassLevelRetryAttributes).FullName,
            nameof(RetryBaseAttribute)));
    }

    public void TestMethodInfoCtorShouldThrowOnMultipleClassLevelRetryEvenWhenMethodHasItsOwnRetry()
    {
        Action action = () => _ = CreateTestMethodInfoForRetryAttributeTests<DummyTestClassWithMultipleClassLevelRetryAttributes>(
            nameof(DummyTestClassWithMultipleClassLevelRetryAttributes.TestMethodWithOwnRetry));

        TypeInspectionException exception = action.Should().Throw<TypeInspectionException>().Which;
        exception.Message.Should().Be(string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_MultipleAttributesOnTestClass,
            typeof(DummyTestClassWithMultipleClassLevelRetryAttributes).FullName,
            nameof(RetryBaseAttribute)));
    }

    #region TestMethod invoke scenarios

    public async Task TestMethodInfoInvokeShouldWaitForAsyncTestMethodsToComplete()
    {
        bool methodCalled = false;
        DummyTestClass.DummyAsyncTestMethodBody = () => Task.Run(() => methodCalled = true);
        MethodInfo asyncMethodInfo = typeof(DummyTestClass).GetMethod("DummyAsyncTestMethod")!;

        var method = new TestMethodInfo(asyncMethodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await method.InvokeAsync(null);

        methodCalled.Should().BeTrue();
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task TestMethodInfoInvokeAsyncShouldHandleThrowAssertInconclusive()
    {
        DummyTestClass.DummyAsyncTestMethodBody = () => Task.Run(() => throw new AssertInconclusiveException());
        MethodInfo asyncMethodInfo = typeof(DummyTestClass).GetMethod("DummyAsyncTestMethod")!;

        var method = new TestMethodInfo(
            asyncMethodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await method.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
    }

    public async Task TestMethodInfoInvokeAsyncShouldHandleAssertInconclusive()
    {
#pragma warning disable RS0030 // Do not use banned APIs
        DummyTestClass.DummyAsyncTestMethodBody = () => Task.Run(() => Assert.Inconclusive());
#pragma warning restore RS0030 // Do not use banned APIs
        MethodInfo asyncMethodInfo = typeof(DummyTestClass).GetMethod("DummyAsyncTestMethod")!;

        var method = new TestMethodInfo(
            asyncMethodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await method.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
    }

    public async Task TestMethodInfoInvokeShouldHandleThrowAssertInconclusive()
    {
        DummyTestClass.TestMethodBody = d => throw new AssertInconclusiveException();
        MethodInfo dummyMethodInfo = typeof(DummyTestClass).GetMethod("DummyTestMethod")!;

        var method = new TestMethodInfo(
            dummyMethodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await method.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
    }

    public async Task TestMethodInfoInvokeShouldHandleAssertInconclusive()
    {
#pragma warning disable RS0030 // Do not use banned APIs
        DummyTestClass.TestMethodBody = d => Assert.Inconclusive();
#pragma warning restore RS0030 // Do not use banned APIs
        MethodInfo dummyMethodInfo = typeof(DummyTestClass).GetMethod("DummyTestMethod")!;

        var method = new TestMethodInfo(
            dummyMethodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await method.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
    }

    public async Task TestMethodInfoInvokeShouldReportTestContextMessages()
    {
        DummyTestClass.TestMethodBody = o => _testContextImplementation.WriteLine("TestContext");

        var method = new TestMethodInfo(
            _methodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await method.InvokeAsync(null);

        result.TestContextMessages!.Contains("TestContext").Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldClearTestContextMessagesAfterReporting()
    {
        DummyTestClass.TestMethodBody = o => _testContextImplementation.WriteLine("TestContext");

        var method = new TestMethodInfo(
            _methodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await method.InvokeAsync(null);

        result.TestContextMessages!.Contains("TestContext").Should().BeTrue();

        DummyTestClass.TestMethodBody = o => _testContextImplementation.WriteLine("SeaShore");

        result = await method.InvokeAsync(null);

        result.TestContextMessages!.Contains("SeaShore").Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldClearStdOutAfterReporting()
    {
        DummyTestClass.TestMethodBody = o => _testContextImplementation.StandardOutputBuilder.Append("output1");

        var method = new TestMethodInfo(
            _methodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result1 = await method.InvokeAsync(null);
        result1.LogOutput.Should().Contain("output1");

        DummyTestClass.TestMethodBody = o => _testContextImplementation.StandardOutputBuilder.Append("output2");
        TestResult result2 = await method.InvokeAsync(null);

        result2.LogOutput.Should().Contain("output2");
        result2.LogOutput.Should().NotContain("output1", "StdOut should be cleared between invocations to prevent O(n^2) output accumulation in data-driven tests");
    }

    public async Task TestMethodInfoInvokeShouldClearStdErrAfterReporting()
    {
        DummyTestClass.TestMethodBody = o => _testContextImplementation.StandardErrorBuilder.Append("error1");

        var method = new TestMethodInfo(
            _methodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result1 = await method.InvokeAsync(null);
        result1.LogError.Should().Contain("error1");

        DummyTestClass.TestMethodBody = o => _testContextImplementation.StandardErrorBuilder.Append("error2");
        TestResult result2 = await method.InvokeAsync(null);

        result2.LogError.Should().Contain("error2");
        result2.LogError.Should().NotContain("error1", "StdErr should be cleared between invocations to prevent O(n^2) output accumulation in data-driven tests");
    }

    public async Task TestMethodInfoInvokeShouldClearDebugTraceAfterReporting()
    {
        DummyTestClass.TestMethodBody = o => _testContextImplementation.TraceBuilder.Append("trace1");

        var method = new TestMethodInfo(
            _methodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result1 = await method.InvokeAsync(null);
        result1.DebugTrace.Should().Contain("trace1");

        DummyTestClass.TestMethodBody = o => _testContextImplementation.TraceBuilder.Append("trace2");
        TestResult result2 = await method.InvokeAsync(null);

        result2.DebugTrace.Should().Contain("trace2");
        result2.DebugTrace.Should().NotContain("trace1", "DebugTrace should be cleared between invocations to prevent O(n^2) output accumulation in data-driven tests");
    }

    public async Task Invoke_WhenTestMethodThrowsMissingMethodException_TestOutcomeIsFailedAndExceptionIsPreserved()
    {
        DummyTestClass.TestMethodBody = _ =>
        {
            var input = new
            {
                Field1 = "StringWith\0Null",
                Field2 = "NormalString",
            };

            Activator.CreateInstance(input.GetType());
        };

        var method = new TestMethodInfo(
            _methodInfo,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await method.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        result.TestFailureException.Should().BeOfType<TestFailedException>();
        result.TestFailureException.InnerException.Should().BeOfType<MissingMethodException>();
    }

    #endregion

    #region TestClass constructor setup

    public async Task TestMethodInfoInvokeShouldCreateNewInstanceOfTestClassOnEveryCall()
    {
        int ctorCallCount = 0;
        DummyTestClass.TestConstructorMethodBody = () => ctorCallCount++;

        TestResult result = await _testMethodInfo.InvokeAsync(null);
        await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        ctorCallCount.Should().Be(2);
    }

    public async Task TestMethodInfoInvokeWithoutCleanupPreservesTestContextCancellationTokenSource()
    {
        CancellationTokenSource originalCancellationTokenSource = _testContextImplementation.CancellationTokenSource;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        _testContextImplementation.CancellationTokenSource.Should().BeSameAs(originalCancellationTokenSource);
    }

    public async Task NonCooperativeTimeoutWithoutCleanupRefreshesCancellationForNextInvocation()
    {
        CancellationTokenSource originalCancellationTokenSource = _testContextImplementation.CancellationTokenSource;
        using ManualResetEventSlim firstInvocationStarted = new();
        using ManualResetEventSlim releaseFirstInvocation = new();
        int invocationCount = 0;
        DummyTestClass.TestMethodBody = _ =>
        {
            if (Interlocked.Increment(ref invocationCount) == 1)
            {
                firstInvocationStarted.Set();
                releaseFirstInvocation.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
            }
        };
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(1_000);

        TestResult firstResult = await _testMethodInfo.InvokeAsync(null);
        firstInvocationStarted.IsSet.Should().BeTrue();
        TestResult secondResult = await _testMethodInfo.InvokeAsync(null);

        firstResult.Outcome.Should().Be(UnitTestOutcome.Timeout);
        secondResult.Outcome.Should().Be(UnitTestOutcome.Passed);
        _testContextImplementation.CancellationTokenSource.Should().NotBeSameAs(originalCancellationTokenSource);
        _testContextImplementation.CancellationTokenSource.IsCancellationRequested.Should().BeFalse();
        releaseFirstInvocation.Set();
    }

    public async Task NonCooperativeTimeoutDoesNotUseTheCooperativeGracePeriod()
    {
        const int TestTimeoutMilliseconds = 1_000;
        const int GracePeriodMilliseconds = 100;
        const int WorkerCleanupTimeoutMilliseconds = 30_000;
        MSTestSettings originalSettings = MSTestSettings.CurrentSettings;
        TimeoutInfo originalTimeoutInfo = _testMethodInfo.TimeoutInfo;
        using var releaseBody = new ManualResetEventSlim();
        var bodyStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var bodyCompleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        MSTestSettings.PopulateSettings(
            $"""
            <RunSettings>
              <MSTest>
                <TestTimeoutGracePeriod>{GracePeriodMilliseconds}</TestTimeoutGracePeriod>
              </MSTest>
            </RunSettings>
            """,
            logger: null,
            configuration: null);
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(TestTimeoutMilliseconds);
        DummyTestClass.TestMethodBody = _ =>
        {
            bodyStarted.TrySetResult(true);
            releaseBody.Wait();
            bodyCompleted.TrySetResult(true);
        };

        try
        {
            Task<TestResult> invocation = _testMethodInfo.InvokeAsync(null);
            Task started = bodyStarted.Task;
            if (await Task.WhenAny(started, Task.Delay(WorkerCleanupTimeoutMilliseconds)) != started)
            {
                throw new TimeoutException("The non-cooperative test body did not start.");
            }

            TestResult result = await invocation.ConfigureAwait(false);
            releaseBody.Set();

            Task completed = bodyCompleted.Task;
            if (await Task.WhenAny(completed, Task.Delay(WorkerCleanupTimeoutMilliseconds)) != completed)
            {
                throw new TimeoutException("The non-cooperative test body did not finish after release.");
            }

            result.Outcome.Should().Be(UnitTestOutcome.Timeout);
            result.IsUnresponsive.Should().BeFalse();
        }
        finally
        {
            releaseBody.Set();
            _testMethodInfo.TimeoutInfo = originalTimeoutInfo;
            MSTestSettings.PopulateSettings(originalSettings);
        }
    }

    public async Task NonCooperativeTimeoutAndNextInvocationDisposeTheirOwnLeasesExactlyOnce()
    {
        var firstInstance = new DummyTestClass();
        var secondInstance = new DummyTestClass();
        var firstLease = new CountingTestClassInstanceLease(firstInstance);
        var secondLease = new CountingTestClassInstanceLease(secondInstance);
        var factory = new QueueTestClassInstanceFactory(firstLease, secondLease);
        using ManualResetEventSlim firstInvocationStarted = new();
        using ManualResetEventSlim releaseFirstInvocation = new();
        DummyTestClass.TestMethodBody = instance =>
        {
            if (ReferenceEquals(instance, firstInstance))
            {
                firstInvocationStarted.Set();
                releaseFirstInvocation.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
            }
        };
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(1_000);

        using (TestClassInstanceFactoryProvider.Push(factory))
        {
            TestResult firstResult = await _testMethodInfo.InvokeAsync(null);
            firstInvocationStarted.IsSet.Should().BeTrue();
            firstResult.Outcome.Should().Be(UnitTestOutcome.Timeout);

            TestResult secondResult = await _testMethodInfo.InvokeAsync(null);
            secondResult.Outcome.Should().Be(UnitTestOutcome.Passed);
        }

        releaseFirstInvocation.Set();
        await WaitForCompletionAsync(Task.WhenAll(firstLease.DisposalCompleted, secondLease.DisposalCompleted));
        firstLease.DisposeCount.Should().Be(1);
        secondLease.DisposeCount.Should().Be(1);
    }

    public async Task NonCooperativeTimeoutDefersCleanupWhileTestContextSetterIsRunning()
    {
        var lease = new CountingTestClassInstanceLease(new DummyTestClass());
        using ManualResetEventSlim testContextSetterStarted = new();
        using ManualResetEventSlim releaseTestContextSetter = new();
        int cleanupCount = 0;
        DummyTestClass.TestContextSetterBody = _ =>
        {
            testContextSetterStarted.Set();
            releaseTestContextSetter.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
        };
        DummyTestClass.TestCleanupMethodBody = _ => cleanupCount++;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(1_000);

        using (TestClassInstanceFactoryProvider.Push(new QueueTestClassInstanceFactory(lease)))
        {
            TestResult result = await _testMethodInfo.InvokeAsync(null);

            testContextSetterStarted.IsSet.Should().BeTrue();
            result.Outcome.Should().Be(UnitTestOutcome.Timeout);
            lease.DisposeCount.Should().Be(0);
            releaseTestContextSetter.Set();
            await WaitForCompletionAsync(lease.DisposalCompleted);
        }

        cleanupCount.Should().Be(1);
        lease.DisposeCount.Should().Be(1);
    }

    public async Task TestMethodInfoInvokeShouldNotDisposePreviousLeaseWhenNextActivationFails()
    {
        var lease = new CountingTestClassInstanceLease(new DummyTestClass());
        var factory = new SequencedTestClassInstanceFactory(
            lease,
            new InvalidOperationException("second activation failed"));

        using (TestClassInstanceFactoryProvider.Push(factory))
        {
            TestResult firstResult = await _testMethodInfo.InvokeAsync(null);
            TestResult secondResult = await _testMethodInfo.InvokeAsync(null);

            firstResult.Outcome.Should().Be(UnitTestOutcome.Passed);
            secondResult.Outcome.Should().Be(UnitTestOutcome.Failed);
        }

        lease.DisposeCount.Should().Be(1);
    }

    public async Task TestMethodInfoInvokeShouldPreserveTestContextFailureWhenLeaseDisposalFails()
    {
        DummyTestClass.TestContextSetterBody = _ => throw new InvalidOperationException("test context failure");
        var lease = new CountingTestClassInstanceLease(
            new DummyTestClass(),
            new InvalidOperationException("lease disposal failure"));
        var factory = new SequencedTestClassInstanceFactory(
            lease,
            new InvalidOperationException("unexpected second activation"));

        TestResult result;
        using (TestClassInstanceFactoryProvider.Push(factory))
        {
            result = await _testMethodInfo.InvokeAsync(null);
        }

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        AggregateException aggregateException = result.TestFailureException.Should().BeOfType<AggregateException>().Subject;
        aggregateException.InnerExceptions.Should().HaveCount(2);
        aggregateException.InnerExceptions[0].ToString().Should().Contain("test context failure");
        aggregateException.InnerExceptions[1].Message.Should().Be("lease disposal failure");
        lease.DisposeCount.Should().Be(1);
    }

    public async Task TestMethodInfoInvokeShouldMarkOutcomeFailedIfTestClassConstructorThrows()
    {
        DummyTestClass.TestConstructorMethodBody = () => throw new NotImplementedException();

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
    }

    public async Task TestMethodInfoInvokeShouldSetErrorMessageIfTestClassConstructorThrows()
    {
        DummyTestClass.TestConstructorMethodBody = () => throw new NotImplementedException("dummyExceptionMessage");

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        string errorMessage = string.Format(
            CultureInfo.InvariantCulture,
            Resource.UTA_InstanceCreationError,
            typeof(DummyTestClass).FullName,
            "System.NotImplementedException: dummyExceptionMessage");
        result.TestFailureException!.Message.Should().Be(errorMessage);
    }

    public async Task TestMethodInfoInvokeShouldSetErrorMessageIfTestClassConstructorThrowsWithoutInnerException()
    {
        ConstructorInfo ctorInfo = typeof(DummyTestClassWithParameterizedCtor).GetConstructors().Single();
        var testClass = new TestClassInfo(typeof(DummyTestClassWithParameterizedCtor), ctorInfo, true, _classAttribute, _testAssemblyInfo);
        var method = new TestMethodInfo(_methodInfo, testClass)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await method.InvokeAsync(null);
        string errorMessage = string.Format(
            CultureInfo.InvariantCulture,
            Resource.UTA_InstanceCreationError,
            typeof(DummyTestClassWithParameterizedCtor).FullName,
            "System.Reflection.TargetParameterCountException: Parameter count mismatch.");

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        result.TestFailureException!.Message.Should().Be(errorMessage);
    }

    public async Task TestMethodInfoInvokeShouldSetStackTraceInformationIfTestClassConstructorThrows()
    {
        DummyTestClass.TestConstructorMethodBody = () => throw new NotImplementedException("dummyExceptionMessage");

        var exception = (await _testMethodInfo.InvokeAsync(null)).TestFailureException as TestFailedException;

        exception.Should().NotBeNull();
        exception.StackTraceInformation.Should().NotBeNull();
        exception.StackTraceInformation.ErrorStackTrace.StartsWith(
            "   at Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.<>c.<TestMethodInfoInvokeShouldSetStackTraceInformationIfTestClassConstructorThrows>b__", StringComparison.Ordinal).Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldSetStackTraceInformationIfTestClassConstructorThrowsWithoutInnerException()
    {
        ConstructorInfo ctorInfo = typeof(DummyTestClassWithParameterizedCtor).GetConstructors().Single();
        var testClass = new TestClassInfo(typeof(DummyTestClassWithParameterizedCtor), ctorInfo, true, _classAttribute, _testAssemblyInfo);
        var method = new TestMethodInfo(_methodInfo, testClass)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        var exception = (await method.InvokeAsync(null)).TestFailureException as TestFailedException;

        exception.Should().NotBeNull();
        exception.StackTraceInformation.Should().NotBeNull();
        // NOTE: On net8.0 and later, the first frame is System.Reflection.MethodBaseInvoker.ThrowTargetParameterCountException()
        // So, we do a consistent Contains check to check that the stack trace is there.
        exception.StackTraceInformation.ErrorStackTrace.Contains(
            "   at System.Reflection.RuntimeConstructorInfo.Invoke(BindingFlags invokeAttr, Binder binder, Object[] parameters, CultureInfo culture)", StringComparison.Ordinal).Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldSetResultFilesIfTestContextHasAttachments()
    {
        var method = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        using (TestContextImplementation.SetCurrentTestContext(new MockResultFilesTestContext(["C:\\temp.txt"])))
        {
            TestResult result = await method.InvokeAsync(null);
            result.ResultFiles!.Contains("C:\\temp.txt").Should().BeTrue();
        }
    }

    public async Task TestMethodInfoInvoke_WhenCtorHasOneParameterOfTypeTestContext_SetsItToTestContext()
    {
        ConstructorInfo ctorInfo = typeof(DummyTestClass).GetConstructor([typeof(TestContext)])!;
        var testClassInfo = new TestClassInfo(typeof(DummyTestClass), ctorInfo, false, _classAttribute, _testAssemblyInfo);
        var testMethodInfo = new TestMethodInfo(_methodInfo, testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    #endregion

    #region TestClass.TestContext property setup

    public async Task TestMethodInfoInvokeShouldNotThrowIfTestContextIsNotPresent()
    {
        var testClass = new TestClassInfo(typeof(DummyTestClass), _constructorInfo, true, _classAttribute, _testAssemblyInfo);
        var method = new TestMethodInfo(_methodInfo, testClass)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

#pragma warning disable IDE0059 // Unnecessary assignment of a value - fp
        TestResult result = null!;
#pragma warning restore IDE0059 // Unnecessary assignment of a value
        async Task RunMethod() => result = await method.InvokeAsync(null);

        await RunMethod();
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task TestMethodInfoInvokeShouldNotThrowIfTestContextDoesNotHaveASetter()
    {
        var testClass = new TestClassInfo(typeof(DummyTestClass), _constructorInfo, true, _classAttribute, _testAssemblyInfo);
        var method = new TestMethodInfo(_methodInfo, testClass)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

#pragma warning disable IDE0059 // Unnecessary assignment of a value - fp
        TestResult result = null!;
#pragma warning restore IDE0059 // Unnecessary assignment of a value
        async Task RunMethod() => result = await method.InvokeAsync(null);

        await RunMethod();
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task TestMethodInfoInvokeShouldSetTestContextForTestClassInstance()
    {
        TestContext? testContext = null;
        DummyTestClass.TestContextSetterBody = context => testContext = context as TestContext;

        await _testMethodInfo.InvokeAsync(null);

        _testContextImplementation.Equals(testContext).Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldMarkOutcomeFailedIfSetTestContextThrows()
    {
        DummyTestClass.TestContextSetterBody = value => throw new NotImplementedException();

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
    }

    public async Task TestMethodInfoInvokeShouldSetErrorMessageIfSetTestContextThrows()
    {
        DummyTestClass.TestContextSetterBody = value => throw new NotImplementedException("dummyExceptionMessage");

        var exception = (await _testMethodInfo.InvokeAsync(null)).TestFailureException as TestFailedException;

        string errorMessage = string.Format(
            CultureInfo.InvariantCulture,
            Resource.UTA_TestContextSetError,
            typeof(DummyTestClass).FullName,
            "System.NotImplementedException: dummyExceptionMessage");
        exception.Should().NotBeNull();
        exception?.Message.Should().Be(errorMessage);
    }

    public async Task TestMethodInfoInvokeShouldSetInnerExceptionToRealExceptionIfSetTestContextThrows()
    {
        var thrownException = new NotImplementedException("dummyExceptionMessage");
        DummyTestClass.TestContextSetterBody = value => throw thrownException;

        TestFailedException exception = (await _testMethodInfo.InvokeAsync(null)).TestFailureException as TestFailedException
            ?? throw new InvalidOperationException("Expected a TestFailedException when setting TestContext throws.");

        // The real user exception must be preserved as the inner exception so that callers/loggers
        // relying on the exception chain (e.g. IDEs, TRX viewers) can still get to the original cause.
        exception.InnerException.Should().BeSameAs(thrownException);
    }

    public async Task TestMethodInfoInvokeShouldSetStackTraceInformationIfSetTestContextThrows()
    {
        DummyTestClass.TestConstructorMethodBody = () => throw new NotImplementedException("dummyExceptionMessage");

        var exception = (await _testMethodInfo.InvokeAsync(null)).TestFailureException as TestFailedException;

        exception.Should().NotBeNull();
        exception.StackTraceInformation.Should().NotBeNull();
        exception.StackTraceInformation.ErrorStackTrace.StartsWith(
            "   at Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.<>c.<TestMethodInfoInvokeShouldSetStackTraceInformationIfSetTestContextThrows>b__", StringComparison.Ordinal).Should().BeTrue();
    }

    public async Task TestMethodInfoInvoke_WhenCtorHasOneParameterOfTypeTestContextAndTestContextProperty_InitializeBothTestContexts()
    {
        ConstructorInfo ctorInfo = typeof(DummyTestClass).GetConstructor([typeof(TestContext)])!;
        var testClassInfo = new TestClassInfo(typeof(DummyTestClass), ctorInfo, false, _classAttribute, _testAssemblyInfo);
        var testMethodInfo = new TestMethodInfo(_methodInfo, testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };
        TestContext? testContext = null;
        DummyTestClass.TestContextSetterBody = context => testContext = context as TestContext;

        TestResult result = await testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        _testContextImplementation.Equals(testContext).Should().BeTrue();
    }

    #endregion

    #region TestInitialize method setup

    public async Task TestMethodInfoInvokeShouldCallTestInitialize()
    {
        bool testInitializeCalled = false;
        DummyTestClass.TestInitializeMethodBody = classInstance => testInitializeCalled = true;
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        testInitializeCalled.Should().BeTrue();
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task TestMethodInfoInvokeShouldCallAsyncTestInitializeAndWaitForCompletion()
    {
        bool testInitializeCalled = false;
        DummyTestClass.DummyAsyncTestMethodBody = () => Task.Run(() => testInitializeCalled = true);
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyAsyncTestMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        testInitializeCalled.Should().BeTrue();
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task TestMethodInfo_AsyncTestInitialize_PreservesSynchronizationContextForTestMethod()
    {
        // Arrange
        SynchronizationContext? capturedContextInTestMethod = null;

        DummyTestClass.TestInitializeMethodBodyAsync = async _ => await Task.Delay(1);
        DummyTestClass.TestMethodBody = _ => capturedContextInTestMethod = SynchronizationContext.Current;
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethodAsync")!;

        // Create a TestMethodInfo without a timeout so we go through ExecuteInternalAsync directly
        // (not the non-cooperative timeout path which runs on a separate thread pool thread).
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        // Assert: the SynchronizationContext should be preserved in the test method even after async TestInitialize
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        capturedContextInTestMethod.Should().BeSameAs(syncContext);
    }

    public async Task TestMethodInfo_AsyncTestCleanup_PreservesSynchronizationContextForTestCleanup()
    {
        // Arrange
        SynchronizationContext? capturedContextInTestCleanup = null;

        DummyTestClass.TestInitializeMethodBodyAsync = async _ => await Task.Delay(1);
        DummyTestClass.TestCleanupMethodBodyAsync = async _ =>
        {
            capturedContextInTestCleanup = SynchronizationContext.Current;
            await Task.Delay(1);
        };
        DummyTestClass.TestMethodBody = _ => { };
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethodAsync")!;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethodAsync")!;

        // Create a TestMethodInfo without a timeout so we go through ExecuteInternalAsync directly
        // (not the non-cooperative timeout path which runs on a separate thread pool thread).
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        // Assert: the SynchronizationContext should be preserved at the start of TestCleanup
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        capturedContextInTestCleanup.Should().BeSameAs(syncContext);
    }

    public async Task TestMethodInfo_YieldingTestCleanup_PreservesSynchronizationContextForLaterCleanupSteps()
    {
        // Arrange: the test cleanup returns a task that completes off the test's synchronization context (#12561).
        CountingTestClassInstanceLease? lease = null;
        using IDisposable factoryScope = TestClassInstanceFactoryProvider.Push(
            new CallbackTestClassInstanceFactory(() => lease = new CountingTestClassInstanceLease(new DummyTestClass())));
        SynchronizationContext? baseCleanupContext = null;
        SynchronizationContext? globalCleanupContext = null;
        DummyTestClass.DummyAsyncTestMethodBody = YieldFixtureAsync;
        DummyTestClassBase.BaseTestClassMethodBody = _ => baseCleanupContext = SynchronizationContext.Current;
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ =>
        {
            globalCleanupContext = SynchronizationContext.Current;
            return Task.CompletedTask;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyAsyncTestMethod))!;
        _testClassInfo.BaseTestCleanupMethodsQueue.Add(typeof(DummyTestClassBase).GetMethod(nameof(DummyTestClassBase.DummyBaseTestClassMethod))!);
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        // Act
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        // Assert
        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        baseCleanupContext.Should().BeSameAs(syncContext);
        lease.Should().NotBeNull();
        lease!.DisposalContext.Should().BeSameAs(syncContext);
        globalCleanupContext.Should().BeSameAs(syncContext);
    }

    public async Task TestMethodInfo_YieldingBaseTestCleanup_PreservesSynchronizationContextForDisposalAndGlobalTestCleanup()
    {
        // Arrange: the base test cleanup returns a task that completes off the test's synchronization context (#12561).
        CountingTestClassInstanceLease? lease = null;
        using IDisposable factoryScope = TestClassInstanceFactoryProvider.Push(
            new CallbackTestClassInstanceFactory(() => lease = new CountingTestClassInstanceLease(new DummyTestClass())));
        SynchronizationContext? globalCleanupContext = null;
        DummyTestClass.DummyAsyncTestMethodBody = YieldFixtureAsync;
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ =>
        {
            globalCleanupContext = SynchronizationContext.Current;
            return Task.CompletedTask;
        };
        _testClassInfo.BaseTestCleanupMethodsQueue.Add(typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyAsyncTestMethod))!);
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        // Act
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        // Assert
        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        lease.Should().NotBeNull();
        lease!.DisposalContext.Should().BeSameAs(syncContext);
        globalCleanupContext.Should().BeSameAs(syncContext);
    }

    public async Task TestMethodInfo_YieldingTestClassDisposal_PreservesSynchronizationContextForGlobalTestCleanup()
    {
        // Arrange: disposing the test class instance completes off the test's synchronization context (#12561).
        using IDisposable factoryScope = TestClassInstanceFactoryProvider.Push(
            new CallbackTestClassInstanceFactory(() => new YieldingTestClassInstanceLease(new DummyTestClass())));
        SynchronizationContext? globalCleanupContext = null;
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ =>
        {
            globalCleanupContext = SynchronizationContext.Current;
            return Task.CompletedTask;
        };
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        // Act
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        // Assert
        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        globalCleanupContext.Should().BeSameAs(syncContext);
    }

    public async Task TestMethodInfo_YieldingGlobalTestCleanup_PreservesSynchronizationContextForNextGlobalTestCleanup()
    {
        // Arrange: the first global test cleanup returns a task that completes off the test's synchronization context (#12561).
        int globalCleanupCount = 0;
        SynchronizationContext? secondGlobalCleanupContext = null;
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ =>
        {
            if (++globalCleanupCount == 1)
            {
                return YieldFixtureAsync();
            }

            secondGlobalCleanupContext = SynchronizationContext.Current;
            return Task.CompletedTask;
        };
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyNonAsyncGlobalTestCleanupMethod))!, null));
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummySecondGlobalTestCleanupMethod))!, null));
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        // Act
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        // Assert
        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        globalCleanupCount.Should().Be(2);
        secondGlobalCleanupContext.Should().BeSameAs(syncContext);
    }

    public async Task TestMethodInfo_YieldingBaseTestInitialize_PreservesSynchronizationContextForTestInitialize()
    {
        // Arrange: the base test initialize returns a task that completes off the test's synchronization context (#12561).
        SynchronizationContext? testInitializeContext = null;
        DummyTestClass.DummyAsyncTestMethodBody = YieldFixtureAsync;
        DummyTestClass.TestInitializeMethodBody = _ => testInitializeContext = SynchronizationContext.Current;
        _testClassInfo.BaseTestInitializeMethodsQueue.Add(typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyAsyncTestMethod))!);
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestInitializeMethod))!;
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        // Act
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        // Assert
        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        testInitializeContext.Should().BeSameAs(syncContext);
    }

    public async Task TestMethodInfo_YieldingGlobalTestInitialize_PreservesSynchronizationContextForTestClassAndTestMethod()
    {
        // Arrange: the global test initialize returns a task that completes off the test's synchronization context (#12561).
        SynchronizationContext? constructorContext = null;
        SynchronizationContext? testMethodContext = null;
        DummyTestClass.GlobalTestInitializeMethodBodyAsync = _ => YieldFixtureAsync();
        DummyTestClass.TestConstructorMethodBody = () => constructorContext = SynchronizationContext.Current;
        DummyTestClass.TestMethodBody = _ => testMethodContext = SynchronizationContext.Current;
        _testAssemblyInfo.GlobalTestInitializations.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyNonAsyncGlobalTestInitializeMethod))!, null));
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        // Act
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        // Assert
        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        constructorContext.Should().BeSameAs(syncContext);
        testMethodContext.Should().BeSameAs(syncContext);
    }

    public async Task TestMethodInfo_SynchronizationContextInstalledByTestInitialize_IsNotUsedToResumeTestCleanup()
    {
        // Arrange: the test starts without a synchronization context and its test initialize installs one that is never pumped,
        // so resuming the yielding test cleanup on it would hang the test (#12561).
        var nonPumpingContext = new NonPumpingSynchronizationContextForTesting();
        var releaseCleanup = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        SynchronizationContext? testCleanupContext = null;
        DummyTestClass.TestInitializeMethodBody = _ => SynchronizationContext.SetSynchronizationContext(nonPumpingContext);
        DummyTestClass.DummyAsyncTestMethodBody = () =>
        {
            testCleanupContext = SynchronizationContext.Current;
            return releaseCleanup.Task;
        };
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestInitializeMethod))!;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyAsyncTestMethod))!;
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        // Act
        Task<TestResult> invocation = Task.Run(() =>
        {
            Task<TestResult> resultTask = testMethodInfo.InvokeAsync(null);
            releaseCleanup.SetResult(true);
            return resultTask;
        });
        await WaitForCompletionAsync(invocation);
        TestResult result = await invocation;

        // Assert
        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        testCleanupContext.Should().BeSameAs(nonPumpingContext);
        nonPumpingContext.PostCount.Should().Be(0);
    }

    public async Task TestMethodInfo_SynchronizationContextReplacedByTestInitialize_IsNotUsedToResumeTestCleanup()
    {
        // Arrange: the test starts on a pumped synchronization context and its test initialize replaces it with one that is never pumped,
        // so resuming the yielding test cleanup on the replacement would hang the test (#12561).
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        var nonPumpingContext = new NonPumpingSynchronizationContextForTesting();
        SynchronizationContext? testCleanupContext = null;
        DummyTestClass.TestInitializeMethodBody = _ => SynchronizationContext.SetSynchronizationContext(nonPumpingContext);
        DummyTestClass.DummyAsyncTestMethodBody = () =>
        {
            testCleanupContext = SynchronizationContext.Current;
            return YieldFixtureAsync(syncContext);
        };
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestInitializeMethod))!;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyAsyncTestMethod))!;
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            Executor = _testMethodAttribute,
        };

        // Act
        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        // Assert
        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        testCleanupContext.Should().BeSameAs(nonPumpingContext);
        nonPumpingContext.PostCount.Should().Be(0);
    }

    public async Task NonCooperativeTimeoutPreservesSynchronizationContextAcrossAsyncLifecycle()
    {
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        var stages = new List<string>();
        async Task RecordStageAsync(string stage)
        {
            SynchronizationContext.Current.Should().BeSameAs(syncContext);
            TaskScheduler.Current.Should().BeSameAs(TaskScheduler.Default);
            stages.Add(stage + " before await");
            await Task.Yield();
            SynchronizationContext.Current.Should().BeSameAs(syncContext);
            TaskScheduler.Current.Should().BeSameAs(TaskScheduler.Default);
            stages.Add(stage + " after await");
        }

        DummyTestClass.TestInitializeMethodBodyAsync = _ => RecordStageAsync("initialize");
        DummyTestClass.DummyAsyncTestMethodBody = () => RecordStageAsync("test");
        DummyTestClass.TestCleanupMethodBodyAsync = _ => RecordStageAsync("cleanup");
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestInitializeMethodAsync))!;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethodAsync))!;
        var testMethodInfo = new TestMethodInfo(
            typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyAsyncTestMethod))!,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(30_000),
        };

        TestResult result = await RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        stages.Should().Equal(
            "initialize before await", "initialize after await",
            "test before await", "test after await",
            "cleanup before await", "cleanup after await");
    }

    public async Task NonCooperativeTimeoutPreservesTestFailureAndSynchronizationContextForCleanup()
    {
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        var failure = new InvalidOperationException("UI test failure");
        SynchronizationContext? cleanupContext = null;
        DummyTestClass.TestMethodBody = _ => throw failure;
        DummyTestClass.TestCleanupMethodBodyAsync = async _ =>
        {
            await Task.Yield();
            cleanupContext = SynchronizationContext.Current;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethodAsync))!;

        TestResult result = await RunInvokeAsyncOnContextAsync(_testMethodInfo, syncContext);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        result.TestFailureException.Should().BeOfType<TestFailedException>().Which.InnerException.Should().BeSameAs(failure);
        cleanupContext.Should().BeSameAs(syncContext);
    }

    public async Task NonCooperativeTimeoutOnSynchronizationContextWhenAlreadyCanceledDoesNotInvokeTest()
    {
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        bool invoked = false;
        DummyTestClass.TestMethodBody = _ => invoked = true;
        _testContextImplementation.CancellationTokenSource.Cancel();

        TestResult result = await RunInvokeAsyncOnContextAsync(_testMethodInfo, syncContext);

        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        result.TestFailureException!.Message.Should().Be(
            string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Cancelled, _testMethodInfo.TestMethodName));
        invoked.Should().BeFalse();
    }

    public async Task NonCooperativeTimeoutPreservesDefaultSchedulerForTimeoutCleanup()
    {
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskScheduler? cleanupScheduler = null;
        SynchronizationContext? cleanupContext = null;
        Task<SynchronizationContext?>? nestedWork = null;
        DummyTestClass.DummyAsyncTestMethodBody = () => release.Task;
        DummyTestClass.TestCleanupMethodBodyAsync = _ =>
        {
            cleanupScheduler = TaskScheduler.Current;
            cleanupContext = SynchronizationContext.Current;
            nestedWork = Task.Factory.StartNew<SynchronizationContext?>(() => SynchronizationContext.Current);
            release.TrySetResult(true);
            return Task.CompletedTask;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethodAsync))!;
        var testMethodInfo = new TestMethodInfo(
            typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyAsyncTestMethod))!,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(1_000),
        };
        Task<TestResult> invocation = RunInvokeAsyncOnContextAsync(testMethodInfo, syncContext);

        try
        {
            (await invocation).Outcome.Should().Be(UnitTestOutcome.Timeout);
        }
        finally
        {
            release.TrySetResult(true);
            await WaitForCompletionAsync(invocation);
            await WaitForCompletionAsync(Task.WhenAll(syncContext.DispatchedTasks));
        }

        cleanupContext.Should().BeSameAs(syncContext);
        cleanupScheduler.Should().BeSameAs(TaskScheduler.Default);
        nestedWork.Should().NotBeNull();
        (await nestedWork!).Should().BeNull("nested work must use the thread pool, not the dispatcher");
    }

    public Task NonCooperativeTimeoutWithoutCleanupDoesNotWaitForBlockedSynchronizationContext()
        => VerifyNonCooperativeTimeoutDoesNotWaitForBlockedSynchronizationContextAsync(hasCleanup: false, requiresDisposal: false, blockInCleanup: false);

    public Task NonCooperativeTimeoutWithCleanupDoesNotWaitForBlockedSynchronizationContext()
        => VerifyNonCooperativeTimeoutDoesNotWaitForBlockedSynchronizationContextAsync(hasCleanup: true, requiresDisposal: false, blockInCleanup: false);

    public Task NonCooperativeTimeoutWithDisposalDoesNotWaitForBlockedSynchronizationContext()
        => VerifyNonCooperativeTimeoutDoesNotWaitForBlockedSynchronizationContextAsync(hasCleanup: false, requiresDisposal: true, blockInCleanup: false);

    public Task NonCooperativeTimeoutDoesNotWaitForAlreadyRunningCleanupOnSynchronizationContext()
        => VerifyNonCooperativeTimeoutDoesNotWaitForBlockedSynchronizationContextAsync(hasCleanup: true, requiresDisposal: true, blockInCleanup: true);

    public Task NonCooperativeTimeoutDefersCleanupWhileUiConstructorIsRunning()
        => VerifyNonCooperativeTimeoutDefersCleanupWhileUiSetupIsRunningAsync(blockConstructor: true);

    public Task NonCooperativeTimeoutDefersCleanupWhileUiTestContextSetterIsRunning()
        => VerifyNonCooperativeTimeoutDefersCleanupWhileUiSetupIsRunningAsync(blockConstructor: false);

    private async Task VerifyNonCooperativeTimeoutDoesNotWaitForBlockedSynchronizationContextAsync(
        bool hasCleanup,
        bool requiresDisposal,
        bool blockInCleanup)
    {
        CountingTestClassInstanceLease? lease = requiresDisposal ? new(new DummyTestClass()) : null;
        using IDisposable? factoryScope = lease is null
            ? null
            : TestClassInstanceFactoryProvider.Push(new QueueTestClassInstanceFactory(lease));
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workerWaitExpired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        SynchronizationContext? cleanupContext = null;
        int cleanupCount = 0;
        // This guard is longer than the test timeout and only prevents a regression from hanging the suite.
        var blockedWorkerLimit = TimeSpan.FromSeconds(10);
        void BlockDispatcher()
        {
            started.TrySetResult(true);
            if (!release.Wait(blockedWorkerLimit))
            {
                workerWaitExpired.TrySetResult(true);
                release.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
            }
        }

        DummyTestClass.TestMethodBody = _ =>
        {
            if (!blockInCleanup)
            {
                BlockDispatcher();
            }
        };
        DummyTestClass.TestCleanupMethodBody = _ =>
        {
            cleanupContext = SynchronizationContext.Current;
            Interlocked.Increment(ref cleanupCount);
            if (blockInCleanup)
            {
                BlockDispatcher();
            }
        };
        if (hasCleanup)
        {
            _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        }

        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(1_000);
        Task<TestResult> invocation = RunInvokeAsyncOnContextAsync(_testMethodInfo, syncContext);
        try
        {
            await WaitForCompletionAsync(started.Task);
            Task completed = await Task.WhenAny(invocation, workerWaitExpired.Task);
            completed.Should().BeSameAs(invocation, "timeout bookkeeping must not wait for the blocked dispatcher");
            (await invocation).Outcome.Should().Be(UnitTestOutcome.Timeout);
            Volatile.Read(ref cleanupCount).Should().Be(blockInCleanup ? 1 : 0);
            lease?.DisposeCount.Should().Be(0);
            if (blockInCleanup)
            {
                syncContext.DispatchedTasks.Should().HaveCount(1, "already-owned cleanup must not be dispatched again");
            }
        }
        finally
        {
            release.Set();
            await WaitForCompletionAsync(invocation);
            await WaitForCompletionAsync(Task.WhenAll(syncContext.DispatchedTasks));
        }

        cleanupCount.Should().Be(hasCleanup ? 1 : 0);
        if (hasCleanup)
        {
            cleanupContext.Should().BeSameAs(syncContext);
        }

        if (lease is not null)
        {
            lease.DisposeCount.Should().Be(1);
            lease.DisposalContext.Should().BeSameAs(syncContext);
        }
    }

    private async Task VerifyNonCooperativeTimeoutDefersCleanupWhileUiSetupIsRunningAsync(bool blockConstructor)
    {
        using var release = new ManualResetEventSlim();
        var setupStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CountingTestClassInstanceLease? lease = null;
        using IDisposable factoryScope = TestClassInstanceFactoryProvider.Push(
            new CallbackTestClassInstanceFactory(() => lease = new CountingTestClassInstanceLease(new DummyTestClass())));
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        SynchronizationContext? cleanupContext = null;
        int cleanupCount = 0;
        void BlockSetup()
        {
            setupStarted.TrySetResult(true);
            release.Wait(TimeSpan.FromSeconds(30)).Should().BeTrue();
        }

        if (blockConstructor)
        {
            DummyTestClass.TestConstructorMethodBody = BlockSetup;
        }
        else
        {
            DummyTestClass.TestContextSetterBody = _ => BlockSetup();
        }

        DummyTestClass.TestCleanupMethodBody = _ =>
        {
            cleanupContext = SynchronizationContext.Current;
            cleanupCount++;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(1_000);
        Task<TestResult> invocation = RunInvokeAsyncOnContextAsync(_testMethodInfo, syncContext);
        try
        {
            await WaitForCompletionAsync(setupStarted.Task);
            (await invocation).Outcome.Should().Be(UnitTestOutcome.Timeout);
            cleanupCount.Should().Be(0);
            lease?.DisposeCount.Should().Be(0);
        }
        finally
        {
            release.Set();
            await WaitForCompletionAsync(invocation);
            await WaitForCompletionAsync(Task.WhenAll(syncContext.DispatchedTasks));
        }

        cleanupCount.Should().Be(1);
        cleanupContext.Should().BeSameAs(syncContext);
        lease.Should().NotBeNull();
        lease!.DisposeCount.Should().Be(1);
        lease.DisposalContext.Should().BeSameAs(syncContext);
    }

    public async Task TestMethodInfoInvokeShouldCallTestInitializeOfAllBaseClasses()
    {
        var callOrder = new List<string>();
        DummyTestClassBase.BaseTestClassMethodBody = classInstance => callOrder.Add("baseTestInitializeCalled2");
        DummyTestClass.DummyAsyncTestMethodBody = () => Task.Run(() => callOrder.Add("baseAsyncTestInitializeCalled1"));
        DummyTestClass.TestInitializeMethodBody = classInstance => callOrder.Add("classTestInitializeCalled");
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethod")!;
        _testClassInfo.BaseTestInitializeMethodsQueue.Add(typeof(DummyTestClassBase).GetMethod("DummyBaseTestClassMethod")!);
        _testClassInfo.BaseTestInitializeMethodsQueue.Add(typeof(DummyTestClass).GetMethod("DummyAsyncTestMethod")!);

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        var expectedCallOrder = new List<string>
                                    {
                                        "baseAsyncTestInitializeCalled1",
                                        "baseTestInitializeCalled2",
                                        "classTestInitializeCalled",
                                    };
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        expectedCallOrder.SequenceEqual(callOrder).Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldNotThrowIfTestInitializeIsNull()
    {
        _testClassInfo.TestInitializeMethod = null;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task TestMethodInfoInvokeShouldNotThrowIfTestInitializeForBaseClassIsNull()
    {
        _testClassInfo.BaseTestInitializeMethodsQueue.Add(null!);

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task TestMethodInfoInvokeWhenTestThrowsReturnsExpectedResult()
    {
        // Arrange.
        DummyTestClass.TestInitializeMethodBody = classInstance => throw new ArgumentException("Some exception message", new InvalidOperationException("Inner exception message"));
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethod")!;
        string errorMessage = string.Format(
            CultureInfo.InvariantCulture,
            Resource.UTA_InitMethodThrows,
            typeof(DummyTestClass).FullName,
            _testClassInfo.TestInitializeMethod!.Name,
            "System.ArgumentException: Some exception message ---> System.InvalidOperationException: Inner exception message");

        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        // Act.
        TestResult result = await testMethodInfo.InvokeAsync(null);

        // Assert.
        result.Outcome.Should().Be(UnitTestOutcome.Failed);

        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception.Message.Should().Be(errorMessage);
        exception.Outcome.Should().Be(UnitTestOutcome.Failed);
        exception.InnerException.Should().BeOfType<ArgumentException>();
        exception.InnerException.InnerException.Should().BeOfType<InvalidOperationException>();
        exception.StackTraceInformation!.ErrorStackTrace.Should().Contain(
            "Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.DummyTestClass.DummyTestInitializeMethod");
    }

    public async Task TestInitialize_WhenTestReturnsTaskFromException_DisplayProperException()
    {
        // Arrange.
        DummyTestClass.TestInitializeMethodBodyAsync = async classInstance => await Task.FromException<Exception>(new Exception("Outer", new InvalidOperationException("Inner")));
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethodAsync")!;
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        // Act.
        TestResult result = await testMethodInfo.InvokeAsync(null);

        // Assert.
        result.Outcome.Should().Be(UnitTestOutcome.Failed);

        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception.Outcome.Should().Be(UnitTestOutcome.Failed);
        exception.InnerException.Should().BeOfType<Exception>();
        exception.InnerException.InnerException.Should().BeOfType<InvalidOperationException>();

        string expectedErrorMessage = string.Format(
            CultureInfo.InvariantCulture,
            Resource.UTA_InitMethodThrows,
            typeof(DummyTestClass).FullName,
            _testClassInfo.TestInitializeMethod!.Name,
            "System.Exception: Outer ---> System.InvalidOperationException: Inner");
        exception.Message.Should().Be(expectedErrorMessage);
        exception.StackTraceInformation.Should().NotBeNull();
    }

    public async Task TestMethodInfoInvokeWhenTestThrowsAssertFailReturnsExpectedResult()
    {
        // Arrange.
#pragma warning disable RS0030 // Do not use banned APIs
        DummyTestClass.TestInitializeMethodBody = classInstance => Assert.Fail("dummyFailMessage");
#pragma warning restore RS0030 // Do not use banned APIs
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethod")!;
        string errorMessage = string.Format(
            CultureInfo.InvariantCulture,
            Resource.UTA_InitMethodThrows,
            typeof(DummyTestClass).FullName,
            _testClassInfo.TestInitializeMethod!.Name,
            $"Assertion failed.{Environment.NewLine}dummyFailMessage");

        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        // Act.
        TestResult result = await testMethodInfo.InvokeAsync(null);

        // Assert.
        result.Outcome.Should().Be(UnitTestOutcome.Failed);

        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception.Message.Should().Be(errorMessage);
        exception.Outcome.Should().Be(UnitTestOutcome.Failed);
        exception.InnerException.Should().BeOfType<AssertFailedException>();
        exception.StackTraceInformation!.ErrorStackTrace.Should().Contain(
            "Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.DummyTestClass.DummyTestInitializeMethod");
    }

    public async Task TestMethodInfoInvokeWhenTestThrowsAssertInconclusiveReturnsExpectedResult()
    {
        // Arrange.
#pragma warning disable RS0030 // Do not use banned APIs
        DummyTestClass.TestInitializeMethodBody = classInstance => Assert.Inconclusive("dummyFailMessage");
#pragma warning restore RS0030 // Do not use banned APIs
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethod")!;
        string errorMessage = string.Format(
            CultureInfo.InvariantCulture,
            Resource.UTA_InitMethodThrows,
            typeof(DummyTestClass).FullName,
            _testClassInfo.TestInitializeMethod!.Name,
            "Assert.Inconclusive. dummyFailMessage");

        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        // Act.
        TestResult result = await testMethodInfo.InvokeAsync(null);

        // Assert.
        result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);

        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception.Message.Should().Be(errorMessage);
        exception.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
        exception.InnerException.Should().BeOfType<AssertInconclusiveException>();
        exception.StackTraceInformation!.ErrorStackTrace.Should().Contain(
            "Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.DummyTestClass.DummyTestInitializeMethod");
    }

    public async Task TestMethodInfoInvokeShouldPreserveTimeoutOutcomeForGlobalTestInitialize()
    {
        DummyTestClass.GlobalTestInitializeMethodBodyAsync = async testContext =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), testContext.CancellationTokenSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when the framework signals cancellation/timeout.
            }
        };
        _testAssemblyInfo.GlobalTestInitializations.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestInitializeMethod))!, TimeoutInfo.FromTimeout(1)));

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception!.Outcome.Should().Be(UnitTestOutcome.Timeout);
        exception.Message.Should().Contain("DummyGlobalTestInitializeMethod");
        exception.Message.Should().Contain("timed out after 1ms");
    }

    public async Task TestMethodInfoInvokeWhenConstructorThrowsAssertInconclusiveReturnsExpectedResult()
    {
        // Arrange.
#pragma warning disable RS0030 // Do not use banned APIs
        DummyTestClass.TestConstructorMethodBody = () => Assert.Inconclusive("dummyInconclusiveMessage");
#pragma warning restore RS0030 // Do not use banned APIs

        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        // Act.
        TestResult result = await testMethodInfo.InvokeAsync(null);

        // Assert.
        result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);

        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception.Message.Should().Be("Assert.Inconclusive. dummyInconclusiveMessage");
        exception.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
        exception.InnerException.Should().BeOfType<AssertInconclusiveException>();
#if DEBUG
        exception.StackTraceInformation!.ErrorStackTrace.Contains(
            "   at Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.<>c.<TestMethodInfoInvokeWhenConstructorThrowsAssertInconclusiveReturnsExpectedResult>b__", StringComparison.Ordinal).Should().BeTrue();
#endif
    }

    #endregion

    #region TestCleanup method setup

    public async Task TestCleanup_WhenTestReturnsTaskFromException_DisplayProperException()
    {
        // Arrange.
        DummyTestClass.TestCleanupMethodBodyAsync = async classInstance => await Task.FromException<Exception>(new Exception("Outer", new InvalidOperationException("Inner")));
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethodAsync")!;
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        // Act.
        TestResult result = await testMethodInfo.InvokeAsync(null);

        // Assert.
        result.Outcome.Should().Be(UnitTestOutcome.Failed);

        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception.Outcome.Should().Be(UnitTestOutcome.Failed);
        exception.InnerException.Should().BeOfType<Exception>();
        exception.InnerException.InnerException.Should().BeOfType<InvalidOperationException>();

        string errorMessage = string.Format(
            CultureInfo.InvariantCulture,
            Resource.UTA_CleanupMethodThrows,
            typeof(DummyTestClass).FullName,
            _testClassInfo.TestCleanupMethod!.Name,
            "System.Exception: Outer ---> System.InvalidOperationException: Inner");
        exception.Message.Should().Be(errorMessage);

        if (exception.StackTraceInformation is null)
        {
            throw new Exception("Expected stack trace not to be empty.");
        }
    }

    public async Task TestMethodInfoInvokeShouldCallTestCleanup()
    {
        bool cleanupMethodCalled = false;
        DummyTestClass.DummyAsyncTestMethodBody = () => Task.Run(() => cleanupMethodCalled = true);
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyAsyncTestMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        cleanupMethodCalled.Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldCallAsyncTestCleanup()
    {
        bool cleanupMethodCalled = false;
        DummyTestClass.TestCleanupMethodBody = classInstance => cleanupMethodCalled = true;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        cleanupMethodCalled.Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldNotThrowIfTestCleanupMethodIsNull()
    {
        _testClassInfo.TestCleanupMethod = null;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task TestMethodInfoInvokeShouldCallTestCleanupForBaseTestClasses()
    {
        var callOrder = new List<string>();
        DummyTestClassBase.BaseTestClassMethodBody = classInstance => callOrder.Add("baseTestCleanupCalled" + callOrder.Count);
        DummyTestClass.TestCleanupMethodBody = classInstance => callOrder.Add("classTestCleanupCalled");
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;
        _testClassInfo.BaseTestCleanupMethodsQueue.Add(typeof(DummyTestClassBase).GetMethod("DummyBaseTestClassMethod")!);
        _testClassInfo.BaseTestCleanupMethodsQueue.Add(typeof(DummyTestClassBase).GetMethod("DummyBaseTestClassMethod")!);

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        var expectedCallOrder = new List<string>
                                    {
                                        "classTestCleanupCalled",
                                        "baseTestCleanupCalled1",
                                        "baseTestCleanupCalled2",
                                    };
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        expectedCallOrder.SequenceEqual(callOrder).Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldCallTestCleanupForBaseTestClassesAlways()
    {
        var callOrder = new List<string>();
        DummyTestClassBase.BaseTestClassMethodBody = classInstance => callOrder.Add("baseTestCleanupCalled" + callOrder.Count);
        DummyTestClass.TestCleanupMethodBody = classInstance => callOrder.Add("classTestCleanupCalled");
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;
        _testClassInfo.BaseTestCleanupMethodsQueue.Add(typeof(DummyTestClassBase).GetMethod("DummyBaseTestClassMethod")!);
        _testClassInfo.BaseTestCleanupMethodsQueue.Add(typeof(DummyTestClassBase).GetMethod("DummyBaseTestClassMethod")!);

        await _testMethodInfo.InvokeAsync(null);
        TestResult result = await _testMethodInfo.InvokeAsync(null);

        var expectedCallOrder = new List<string>
                                    {
                                        "classTestCleanupCalled",
                                        "baseTestCleanupCalled1",
                                        "baseTestCleanupCalled2",
                                        "classTestCleanupCalled",
                                        "baseTestCleanupCalled4",
                                        "baseTestCleanupCalled5",
                                    };

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        expectedCallOrder.SequenceEqual(callOrder).Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeWhenTestCleanupThrowsReturnsExpectedResult()
    {
        DummyTestClass.TestCleanupMethodBody = classInstance => throw new ArgumentException("Some exception message", new InvalidOperationException("Inner exception message"));
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        string expectedErrorMessage = string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_CleanupMethodThrows,
            typeof(DummyTestClass).FullName,
            _testClassInfo.TestCleanupMethod!.Name,
            "System.ArgumentException: Some exception message ---> System.InvalidOperationException: Inner exception message");

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);

        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception.Outcome.Should().Be(UnitTestOutcome.Failed);
        exception.Message.Should().Be(expectedErrorMessage);
        exception.InnerException.Should().BeOfType<ArgumentException>();
        exception.InnerException.InnerException.Should().BeOfType<InvalidOperationException>();
        exception.StackTraceInformation!.ErrorStackTrace.Should().Contain(
            "Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.DummyTestClass.DummyTestCleanupMethod");
    }

    public async Task TestMethodInfoInvokeWhenTestCleanupThrowsAssertInconclusiveReturnsExpectedResult()
    {
#pragma warning disable RS0030 // Do not use banned APIs
        DummyTestClass.TestCleanupMethodBody = classInstance => Assert.Inconclusive("Test inconclusive");
#pragma warning restore RS0030 // Do not use banned APIs
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        string expectedErrorMessage = string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_CleanupMethodThrows,
            typeof(DummyTestClass).FullName,
            _testClassInfo.TestCleanupMethod.Name,
            "Microsoft.VisualStudio.TestTools.UnitTesting.AssertInconclusiveException: Assert.Inconclusive. Test inconclusive");

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);

        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
        exception.Message.Should().Be(expectedErrorMessage);
        exception.InnerException.Should().BeOfType<AssertInconclusiveException>();
        exception.StackTraceInformation!.ErrorStackTrace.Should().Contain(
            "Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.DummyTestClass.DummyTestCleanupMethod");
    }

    public async Task TestMethodInfoInvokeWhenTestCleanupThrowsAssertFailedReturnsExpectedResult()
    {
#pragma warning disable RS0030 // Do not use banned APIs
        DummyTestClass.TestCleanupMethodBody = classInstance => Assert.Fail("Test failed");
#pragma warning restore RS0030 // Do not use banned APIs
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        string expectedErrorMessage = string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_CleanupMethodThrows,
            typeof(DummyTestClass).FullName,
            _testClassInfo.TestCleanupMethod!.Name,
            $"Microsoft.VisualStudio.TestTools.UnitTesting.AssertFailedException: Assertion failed.{Environment.NewLine}Test failed");

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);

        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception.Outcome.Should().Be(UnitTestOutcome.Failed);
        exception.Message.Should().Be(expectedErrorMessage);
        exception.InnerException.Should().BeOfType<AssertFailedException>();
        exception.StackTraceInformation!.ErrorStackTrace.Should().Contain(
            "Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.DummyTestClass.DummyTestCleanupMethod");
    }

    public async Task TestMethodInfoInvokeShouldAppendErrorMessagesIfBothTestMethodAndTestCleanupThrows()
    {
        DummyTestClass.TestCleanupMethodBody = classInstance => throw new NotImplementedException("dummyErrorMessage");
        DummyTestClass.TestMethodBody = classInstance => throw new NotImplementedException("dummyMethodError");
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);
        var exception = result.TestFailureException as AggregateException;
        string errorMessage = string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_TestMethodThrows,
            typeof(DummyTestClass).FullName,
            _testMethodInfo.TestMethodName,
            "System.NotImplementedException: dummyMethodError");
        string cleanupError = string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_CleanupMethodThrows,
            typeof(DummyTestClass).FullName,
            _testClassInfo.TestCleanupMethod!.Name,
            "System.NotImplementedException: dummyErrorMessage");

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        exception.Should().NotBeNull();
        exception.InnerExceptions[0].Message.Contains(errorMessage).Should().BeTrue();
        exception.InnerExceptions[1].Message.Contains(cleanupError).Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldAppendStackTraceInformationIfBothTestMethodAndTestCleanupThrows()
    {
        DummyTestClass.TestCleanupMethodBody = classInstance => throw new NotImplementedException();
        DummyTestClass.TestMethodBody = classInstance => throw new NotImplementedException("dummyMethodError");
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);
        var exception = result.TestFailureException as AggregateException;

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        exception.Should().NotBeNull();
        ((TestFailedException)exception.InnerExceptions[0]).StackTraceInformation!.ErrorStackTrace.Contains("Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.DummyTestClass.DummyTestMethod()").Should().BeTrue();
        ((TestFailedException)exception.InnerExceptions[1]).StackTraceInformation!.ErrorStackTrace.Contains("Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.TestMethodInfoTests.DummyTestClass.DummyTestCleanupMethod()").Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldSetOutcomeAsInconclusiveIfTestCleanupIsInconclusive()
    {
        DummyTestClass.TestCleanupMethodBody = classInstance => throw new AssertInconclusiveException();
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);
        var exception = result.TestFailureException as TestFailedException;

        result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
        exception.Should().NotBeNull();
        exception.Message.Contains("Microsoft.VisualStudio.TestTools.UnitTesting.AssertInconclusiveException").Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldSetMoreImportantOutcomeIfTestCleanupIsInconclusiveButTestMethodFails()
    {
        DummyTestClass.TestCleanupMethodBody = classInstance => throw new AssertInconclusiveException();
        DummyTestClass.TestMethodBody = classInstance => throw new Exception();
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
    }

    public Task GlobalCleanupAfterLocalCancellationRunsAndPreservesFailure()
        => VerifyGlobalCleanupAfterLocalCancellationAsync(throwCancellation: false);

    public Task GlobalCleanupAfterLocalCancellationExceptionRunsAndPreservesFailure()
        => VerifyGlobalCleanupAfterLocalCancellationAsync(throwCancellation: true);

    public Task GlobalCleanupAfterLocalCancellationKeepsOriginalUnrelatedFailure()
        => VerifyGlobalCleanupAfterLocalCancellationAsync(throwCancellation: false, throwUnrelatedFailure: true);

    public Task GlobalCleanupFailureDoesNotMaskLocalCancellation()
        => VerifyGlobalCleanupAfterLocalCancellationAsync(throwCancellation: true, throwGlobalFailure: true);

    public Task GlobalCleanupFailureDoesNotMaskLocalUnrelatedFailureAfterCancellation()
        => VerifyGlobalCleanupAfterLocalCancellationAsync(throwCancellation: false, throwUnrelatedFailure: true, throwGlobalFailure: true);

    public Task GlobalCleanupFailureDoesNotMaskUncancelledLocalFailure()
        => VerifyGlobalCleanupAfterLocalCancellationAsync(throwCancellation: false, throwUnrelatedFailure: true, throwGlobalFailure: true, cancelLocal: false);

    public async Task GlobalCleanupFailureFailsInconclusiveLocalCleanup()
    {
        DummyTestClass.TestCleanupMethodBody = _ => throw new AssertInconclusiveException("local cleanup was inconclusive");
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ => throw new InvalidOperationException("global cleanup failed");
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        AggregateException failures = result.TestFailureException.Should().BeOfType<AggregateException>().Subject;
        failures.InnerExceptions.Should().HaveCount(2);
        failures.InnerExceptions[0].Should().BeOfType<TestFailedException>().Which.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
        failures.InnerExceptions[1].Should().BeOfType<TestFailedException>().Which.Outcome.Should().Be(UnitTestOutcome.Failed);
    }

    public Task GlobalCleanupAfterLocalCancellationKeepsInheritedCleanupFailFast()
        => VerifyGlobalCleanupAfterLocalCancellationAsync(throwCancellation: true, hasBaseCleanup: true);

    public Task NonCooperativeTimeoutWaitsForGlobalCleanupAfterLocalCancellation()
        => VerifyNonCooperativeGlobalCleanupAsync(useSynchronizationContext: false, expireDeadline: false);

    public Task NonCooperativeTimeoutOnSynchronizationContextWaitsForGlobalCleanupAfterLocalCancellation()
        => VerifyNonCooperativeGlobalCleanupAsync(useSynchronizationContext: true, expireDeadline: false);

    public Task NonCooperativeTimeoutCancelsRenewedGlobalCleanupAtOriginalDeadline()
        => VerifyNonCooperativeGlobalCleanupAsync(useSynchronizationContext: false, expireDeadline: true);

    public Task NonCooperativeTimeoutReportsTerminalLocalCleanupCancellation()
        => VerifyNonCooperativeTerminalCleanupCancellationAsync(globalCleanup: false, useSynchronizationContext: false);

    public Task NonCooperativeTimeoutOnSynchronizationContextReportsTerminalLocalCleanupCancellation()
        => VerifyNonCooperativeTerminalCleanupCancellationAsync(globalCleanup: false, useSynchronizationContext: true);

    public Task NonCooperativeTimeoutReportsTerminalGlobalCleanupCancellation()
        => VerifyNonCooperativeTerminalCleanupCancellationAsync(globalCleanup: true, useSynchronizationContext: false);

    public Task NonCooperativeTimeoutOnSynchronizationContextReportsTerminalGlobalCleanupCancellation()
        => VerifyNonCooperativeTerminalCleanupCancellationAsync(globalCleanup: true, useSynchronizationContext: true);

    public Task NonCooperativeBodyCancellationDoesNotCancelRenewedCleanup()
        => VerifyNonCooperativeBodyCancellationAsync(cancelRunDuringCleanup: false, expireDeadline: false);

    public Task NonCooperativeBodyCancellationPreservesActiveRunCancellation()
        => VerifyNonCooperativeBodyCancellationAsync(cancelRunDuringCleanup: true, expireDeadline: false);

    public Task NonCooperativeBodyCancellationRetainsCleanupDeadline()
        => VerifyNonCooperativeBodyCancellationAsync(cancelRunDuringCleanup: false, expireDeadline: true);

    public Task NonCooperativeBodyCancellationDoesNotRestartElapsedCleanupDeadline()
        => VerifyNonCooperativeBodyCancellationAsync(cancelRunDuringCleanup: false, expireDeadline: true, expireBeforeMonitorReturns: true);

    public async Task GlobalCleanupRenewedSourceRemainsUsableAfterInvocation()
    {
        DummyTestClass.TestCleanupMethodBody = _ => _testContextImplementation.CancellationTokenSource.Cancel();
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        int cancellationCalls = 0;
        using CancellationTokenRegistration registration = _testContextImplementation.CancellationToken.Register(() => cancellationCalls++);
        _testContextImplementation.CancellationTokenSource.Cancel();
        cancellationCalls.Should().Be(1);
    }

    public async Task GlobalCleanupDoesNotRefreshHealthyToken()
    {
        CancellationTokenSource originalSource = _testContextImplementation.CancellationTokenSource;
        CancellationTokenSource? globalSource = null;
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = context =>
        {
            globalSource = context.CancellationTokenSource;
            return Task.CompletedTask;
        };
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Passed);
        globalSource.Should().BeSameAs(originalSource);
        originalSource.IsCancellationRequested.Should().BeFalse();
    }

    public async Task GlobalCleanupRetainsActiveTestDeadlineAfterLocalCancellation()
    {
        CancellationToken globalToken = default;
        DummyTestClass.TestCleanupMethodBody = _ =>
        {
            _testContextImplementation.CancellationTokenSource.Cancel();
            _testContextImplementation.CancellationToken.ThrowIfCancellationRequested();
        };
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = async context =>
        {
            globalToken = context.CancellationToken;
            await Task.Delay(Timeout.Infinite, globalToken);
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));

        TestResult result = await InvokeWithTestDeadlineAsync();

        globalToken.CanBeCanceled.Should().BeTrue();
        globalToken.IsCancellationRequested.Should().BeTrue();
        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        result.ExceptionMessage.Should().Contain(nameof(DummyTestClass.DummyTestCleanupMethod));
    }

    public async Task GlobalCleanupDoesNotRestartExpiredTestDeadline()
    {
        CancellationTokenSource originalSource = _testContextImplementation.CancellationTokenSource;
        bool globalEntered = false;
        DummyTestClass.TestCleanupMethodBody = _ => Task.Delay(Timeout.Infinite, _testContextImplementation.CancellationToken).GetAwaiter().GetResult();
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ =>
        {
            globalEntered = true;
            return Task.CompletedTask;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));

        TestResult result = await InvokeWithTestDeadlineAsync();

        globalEntered.Should().BeFalse();
        _testContextImplementation.CancellationTokenSource.Should().BeSameAs(originalSource);
        originalSource.IsCancellationRequested.Should().BeTrue();
        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
    }

    public async Task GlobalCleanupAfterLocalCancellationIgnoresAlreadyExpiredTestDeadline()
    {
        CancellationTokenSource? localSource = null;
        CancellationTokenSource? globalSource = null;
        DummyTestClass.TestMethodBody = _ => Task.Delay(Timeout.Infinite, _testContextImplementation.CancellationToken).GetAwaiter().GetResult();
        DummyTestClass.TestCleanupMethodBody = _ =>
        {
            localSource = _testContextImplementation.CancellationTokenSource;
            localSource.Cancel();
            _testContextImplementation.CancellationToken.ThrowIfCancellationRequested();
        };
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = context =>
        {
            globalSource = context.CancellationTokenSource;
            return Task.CompletedTask;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));

        TestResult result = await InvokeWithTestDeadlineAsync();

        globalSource.Should().NotBeNull().And.NotBeSameAs(localSource);
        globalSource!.IsCancellationRequested.Should().BeFalse();
        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        result.TestFailureException.Should().BeOfType<AggregateException>().Which.InnerExceptions.Should().HaveCount(2);
    }

    public async Task GlobalCleanupDoesNotRestartRunCancellation()
    {
        var runCancellation = new TestRunCancellationToken();
        IPlatformServiceProvider services = PlatformServiceProvider.Instance;
        TestRunCancellationToken? previousRunCancellation = services.TestRunCancellationToken;
        using var context = new TestContextImplementation(null, typeof(DummyTestClass).FullName, new Dictionary<string, object?>(), null, runCancellation);
        _testMethodInfo.TestContext = context;
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);
        CancellationTokenSource originalSource = context.CancellationTokenSource;
        bool globalEntered = false;
        DummyTestClass.TestCleanupMethodBody = _ =>
        {
            runCancellation.Cancel();
            context.CancellationToken.ThrowIfCancellationRequested();
        };
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ =>
        {
            globalEntered = true;
            return Task.CompletedTask;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        services.TestRunCancellationToken = runCancellation;
        try
        {
            TestResult result = await _testMethodInfo.InvokeAsync(null);

            globalEntered.Should().BeFalse();
            context.CancellationTokenSource.Should().BeSameAs(originalSource);
            originalSource.IsCancellationRequested.Should().BeTrue();
            result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        }
        finally
        {
            services.TestRunCancellationToken = previousRunCancellation;
        }
    }

    public async Task GlobalCleanupRetainsRunCancellationAfterLocalCancellation()
    {
        var runCancellation = new TestRunCancellationToken();
        IPlatformServiceProvider services = PlatformServiceProvider.Instance;
        TestRunCancellationToken? previousRunCancellation = services.TestRunCancellationToken;
        using var context = new TestContextImplementation(null, typeof(DummyTestClass).FullName, new Dictionary<string, object?>(), null, runCancellation);
        _testMethodInfo.TestContext = context;
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);
        CancellationToken globalToken = default;
        DummyTestClass.TestCleanupMethodBody = _ =>
        {
            context.CancellationTokenSource.Cancel();
            context.CancellationToken.ThrowIfCancellationRequested();
        };
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = globalContext =>
        {
            globalToken = globalContext.CancellationToken;
            runCancellation.Cancel();
            return Task.CompletedTask;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        services.TestRunCancellationToken = runCancellation;
        try
        {
            TestResult result = await _testMethodInfo.InvokeAsync(null);

            globalToken.CanBeCanceled.Should().BeTrue();
            globalToken.IsCancellationRequested.Should().BeTrue();
            result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        }
        finally
        {
            services.TestRunCancellationToken = previousRunCancellation;
        }
    }

    public Task TestCleanupAfterLocalCancellationObservesRunCancellationThroughTheRenewedSource()
        => VerifyTestCleanupObservesRunCancellationAsync(contextObservesRunCancellation: true, cancelTestLocally: true);

    public Task TestCleanupAfterLocalCancellationObservesRunCancellationWhenTheContextIsNotWiredToTheRun()
        => VerifyTestCleanupObservesRunCancellationAsync(contextObservesRunCancellation: false, cancelTestLocally: true);

    public Task TestCleanupObservesRunCancellationWhenTheContextIsNotWiredToTheRun()
        => VerifyTestCleanupObservesRunCancellationAsync(contextObservesRunCancellation: false, cancelTestLocally: false);

    public async Task GlobalCleanupAfterLocalCancellationIgnoresPreviouslyRequestedRunCancellation()
    {
        var runCancellation = new TestRunCancellationToken();
        IPlatformServiceProvider services = PlatformServiceProvider.Instance;
        TestRunCancellationToken? previousRunCancellation = services.TestRunCancellationToken;
        using var context = new TestContextImplementation(null, typeof(DummyTestClass).FullName, new Dictionary<string, object?>(), null, runCancellation);
        _testMethodInfo.TestContext = context;
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);
        CancellationTokenSource? globalSource = null;
        DummyTestClass.TestMethodBody = _ =>
        {
            runCancellation.Cancel();
            context.CancellationToken.ThrowIfCancellationRequested();
        };
        DummyTestClass.TestCleanupMethodBody = _ =>
        {
            context.CancellationTokenSource.Cancel();
            context.CancellationToken.ThrowIfCancellationRequested();
        };
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = globalContext =>
        {
            globalSource = globalContext.CancellationTokenSource;
            return Task.CompletedTask;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        services.TestRunCancellationToken = runCancellation;
        try
        {
            TestResult result = await _testMethodInfo.InvokeAsync(null);

            globalSource.Should().NotBeNull();
            globalSource!.IsCancellationRequested.Should().BeFalse();
            result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        }
        finally
        {
            services.TestRunCancellationToken = previousRunCancellation;
        }
    }

    public async Task GlobalCleanupCancellationKeepsMultipleGlobalCleanupFailFast()
    {
        int globalCalls = 0;
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = context =>
        {
            globalCalls++;
            context.CancellationTokenSource.Cancel();
            context.CancellationToken.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        };
        MethodInfo firstCleanup = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((firstCleanup, null));
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummySecondGlobalTestCleanupMethod))!, null));
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        globalCalls.Should().Be(1);
        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        result.ExceptionMessage.Should().Contain(firstCleanup.Name);
    }

    public async Task TestMethodInfoInvokeShouldPreserveTimeoutOutcomeForGlobalTestCleanup()
    {
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = async testContext =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(10), testContext.CancellationTokenSource.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected when the framework signals cancellation/timeout.
            }
        };
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, TimeoutInfo.FromTimeout(1)));

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception!.Outcome.Should().Be(UnitTestOutcome.Timeout);
        exception.Message.Should().Contain("DummyGlobalTestCleanupMethod");
        exception.Message.Should().Contain("timed out after 1ms");
    }

    public async Task TestMethodInfoInvokeShouldAttributeGlobalTestCleanupMethodWhenItThrows()
    {
        DummyTestClass.TestCleanupMethodBody = _ => { };
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ => throw new InvalidOperationException("global cleanup failed");
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, TimeoutInfo: null));

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        var exception = result.TestFailureException as TestFailedException;
        exception.Should().NotBeNull();
        exception!.Message.Should().Contain($"TestCleanup method {typeof(DummyTestClass).FullName}.{nameof(DummyTestClass.DummyGlobalTestCleanupMethod)} threw exception");
    }

    public async Task TestMethodInfoInvokeShouldCallDisposeForDisposableTestClass()
    {
        bool disposeCalled = false;
        DummyTestClassWithDisposable.DisposeMethodBody = () => disposeCalled = true;
        ConstructorInfo ctorInfo = typeof(DummyTestClassWithDisposable).GetConstructor([])!;
        var testClass = new TestClassInfo(typeof(DummyTestClassWithDisposable), ctorInfo, true, _classAttribute, _testAssemblyInfo);
        var method = new TestMethodInfo(typeof(DummyTestClassWithDisposable).GetMethod("DummyTestMethod")!, testClass)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        await method.InvokeAsync(null);

        disposeCalled.Should().BeTrue();
    }

#if NET6_0_OR_GREATER
    public async Task TestMethodInfoInvoke_WhenTestClassIsAsyncDisposable_ShouldDisposeAsync()
    {
        // Arrange
        bool asyncDisposeCalled = false;
        DummyTestClassWithAsyncDisposable.DisposeAsyncMethodBody = () => asyncDisposeCalled = true;
        ConstructorInfo ctorInfo = typeof(DummyTestClassWithAsyncDisposable).GetConstructor([])!;
        var testClass = new TestClassInfo(typeof(DummyTestClassWithAsyncDisposable), ctorInfo, true, _classAttribute, _testAssemblyInfo);
        var method = new TestMethodInfo(typeof(DummyTestClassWithAsyncDisposable).GetMethod("DummyTestMethod")!, testClass)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        // Act
        await method.InvokeAsync(null);

        // Assert
        asyncDisposeCalled.Should().BeTrue();
    }

    public async Task TestMethodInfoInvoke_WhenTestClassIsDisposableAndAsyncDisposable_ShouldCallAsyncDisposeThenDispose()
    {
        // Arrange
        int order = 0;
        int disposeCalledOrder = 0;
        int disposeAsyncCalledOrder = 0;

        DummyTestClassWithAsyncDisposableAndDisposable.DisposeMethodBody = () => disposeCalledOrder = ++order;
        DummyTestClassWithAsyncDisposableAndDisposable.DisposeAsyncMethodBody = () => disposeAsyncCalledOrder = ++order;

        ConstructorInfo ctorInfo = typeof(DummyTestClassWithAsyncDisposableAndDisposable).GetConstructor([])!;
        var testClass = new TestClassInfo(typeof(DummyTestClassWithAsyncDisposableAndDisposable), ctorInfo, true, _classAttribute, _testAssemblyInfo);
        var method = new TestMethodInfo(typeof(DummyTestClassWithAsyncDisposableAndDisposable).GetMethod("DummyTestMethod")!, testClass)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        // Act
        await method.InvokeAsync(null);

        // Assert
        disposeCalledOrder.Should().Be(2);
        disposeAsyncCalledOrder.Should().Be(1);
    }

    public async Task TestMethodInfoInvoke_WhenAsyncDisposeYields_ShouldDisposeOnSynchronizationContext()
    {
        // Arrange: DisposeAsync completes off the test's synchronization context (#12561).
        DummyTestClassWithYieldingAsyncDisposableAndDisposable.DisposeContext = null;
        ConstructorInfo ctorInfo = typeof(DummyTestClassWithYieldingAsyncDisposableAndDisposable).GetConstructor([])!;
        var testClass = new TestClassInfo(typeof(DummyTestClassWithYieldingAsyncDisposableAndDisposable), ctorInfo, true, _classAttribute, _testAssemblyInfo);
        var method = new TestMethodInfo(typeof(DummyTestClassWithYieldingAsyncDisposableAndDisposable).GetMethod(nameof(DummyTestClassWithYieldingAsyncDisposableAndDisposable.DummyTestMethod))!, testClass)
        {
            Executor = _testMethodAttribute,
        };

        // Act
        using var syncContext = new SingleThreadedSynchronizationContextForTesting();
        TestResult result = await RunInvokeAsyncOnContextAsync(method, syncContext);

        // Assert
        result.Outcome.Should().Be(UnitTestOutcome.Passed, "{0}", result.TestFailureException);
        DummyTestClassWithYieldingAsyncDisposableAndDisposable.DisposeContext.Should().BeSameAs(syncContext);
    }
#endif

    public async Task TestMethodInfoInvokeShouldCallDisposeForDisposableTestClassIfTestCleanupThrows()
    {
        bool disposeCalled = false;
        DummyTestClassWithDisposable.DisposeMethodBody = () => disposeCalled = true;
        DummyTestClassWithDisposable.DummyTestCleanupMethodBody = classInstance => throw new NotImplementedException();
        ConstructorInfo ctorInfo = typeof(DummyTestClassWithDisposable).GetConstructor([])!;
        var testClass = new TestClassInfo(typeof(DummyTestClassWithDisposable), ctorInfo, true, _classAttribute, _testAssemblyInfo)
        {
            TestCleanupMethod = typeof(DummyTestClassWithDisposable).GetMethod("DummyTestCleanupMethod")!,
        };
        var method = new TestMethodInfo(typeof(DummyTestClassWithDisposable).GetMethod("DummyTestMethod")!, testClass)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        await method.InvokeAsync(null);

        disposeCalled.Should().BeTrue();
    }

    public async Task TestMethodInfoInvokeShouldCallTestCleanupEvenIfTestMethodThrows()
    {
        bool testCleanupMethodCalled = false;
        DummyTestClass.TestMethodBody = classInstance => throw new NotImplementedException();
        DummyTestClass.TestCleanupMethodBody = classInstance => testCleanupMethodCalled = true;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        testCleanupMethodCalled.Should().BeTrue();
        result.Outcome.Should().Be(UnitTestOutcome.Failed);
    }

    public async Task TestMethodInfoInvokeShouldCallTestCleanupEvenIfTestInitializeMethodThrows()
    {
        bool testCleanupMethodCalled = false;
        DummyTestClass.TestInitializeMethodBody = classInstance => throw new NotImplementedException();
        DummyTestClass.TestCleanupMethodBody = classInstance => testCleanupMethodCalled = true;
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethod")!;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        testCleanupMethodCalled.Should().BeTrue();
        result.Outcome.Should().Be(UnitTestOutcome.Failed);
    }

    public async Task TestMethodInfoInvokeShouldCallTestCleanupIfTestClassInstanceIsNotNull()
    {
        bool testCleanupMethodCalled = false;

        // Throwing in constructor to ensure classInstance is null in TestMethodInfo.Invoke
        DummyTestClass.TestConstructorMethodBody = () => throw new NotImplementedException();
        DummyTestClass.TestCleanupMethodBody = classInstance => testCleanupMethodCalled = true;

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        testCleanupMethodCalled.Should().BeFalse();
        result.Outcome.Should().Be(UnitTestOutcome.Failed);
    }

    public async Task TestMethodInfoInvokeShouldNotCallTestCleanupIfClassSetContextThrows()
    {
        bool testCleanupCalled = false;
        DummyTestClass.TestCleanupMethodBody = classInstance => testCleanupCalled = true;
        DummyTestClass.TestContextSetterBody = o => throw new NotImplementedException();
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        await _testMethodInfo.InvokeAsync(null);

        testCleanupCalled.Should().BeFalse();
    }

    public async Task TestMethodInfoInvokeShouldSetResultAsInconclusiveWhenExceptionIsAssertInconclusiveException()
    {
        DummyTestClass.TestMethodBody = o => throw new AssertInconclusiveException();
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };
        TestResult result = await testMethodInfo.InvokeAsync(null);
        result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
        string message = "Exception of type 'Microsoft.VisualStudio.TestTools.UnitTesting.AssertInconclusiveException' was thrown.";
        result.TestFailureException!.Message.Should().Be(message);
    }

    public async Task TestMethodInfoInvokeShouldSetTestOutcomeBeforeTestCleanup()
    {
        UnitTestOutcome testOutcome = UnitTestOutcome.Unknown;
        DummyTestClass.TestMethodBody = o => throw new AssertInconclusiveException();
        DummyTestClass.TestCleanupMethodBody = c =>
        {
            if (DummyTestClass.GetTestContext() is not null)
            {
                testOutcome = DummyTestClass.GetTestContext().CurrentTestOutcome;
            }
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;
        var testMethodInfo = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        TestResult result = await testMethodInfo.InvokeAsync(null);

        testOutcome.Should().Be(UnitTestOutcome.Inconclusive);
    }

    #endregion

    #region TestMethod invoke setup order

    public async Task RetainedFixtureContextFlowsThroughActivationInvocationAndCleanupWithoutLeakingToCaller()
    {
        Action previousConstructor = DummyTestClass.TestConstructorMethodBody;
        Action<object> previousSetter = DummyTestClass.TestContextSetterBody;
        Action<DummyTestClass> previousInitialize = DummyTestClass.TestInitializeMethodBody;
        Action<DummyTestClass> previousBody = DummyTestClass.TestMethodBody;
        Action<DummyTestClass> previousCleanup = DummyTestClass.TestCleanupMethodBody;
        Func<Task>? previousAsyncBody = DummyTestClass.DummyAsyncTestMethodBody;
        try
        {
            _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestInitializeMethod))!;
            _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
            foreach ((bool asyncMethod, bool failure) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                AsyncLocal<string?> ambient = new() { Value = "fixture" };
                using ExecutionContext captured = ExecutionContext.Capture()!;
                ambient.Value = "caller";
                List<string> transitions = [];
                IOException cause = new("user body failed");
                DummyTestClass.TestConstructorMethodBody = () =>
                {
                    transitions.Add("constructor:" + ambient.Value);
                    ambient.Value = "constructed";
                };
                DummyTestClass.TestContextSetterBody = _ =>
                {
                    transitions.Add("context:" + ambient.Value);
                    ambient.Value = "context-set";
                };
                DummyTestClass.TestInitializeMethodBody = _ =>
                {
                    transitions.Add("initialize:" + ambient.Value);
                    ambient.Value = "initialized";
                };
                DummyTestClass.TestCleanupMethodBody = _ =>
                {
                    transitions.Add("cleanup:" + ambient.Value);
                    ambient.Value = "cleaned";
                };
                DummyTestClass.TestMethodBody = _ =>
                {
                    transitions.Add("sync:" + ambient.Value);
                    ambient.Value = "body";
                    if (failure)
                    {
                        throw cause;
                    }
                };
                DummyTestClass.DummyAsyncTestMethodBody = () =>
                {
                    transitions.Add("async:" + ambient.Value);
                    ambient.Value = "body";
                    return failure ? Task.FromException(cause) : Task.CompletedTask;
                };
                MethodInfo method = asyncMethod
                    ? typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyAsyncTestMethod))!
                    : _methodInfo;
                TestMethodInfo invocation = new(method, _testClassInfo)
                {
                    TimeoutInfo = TimeoutInfo.FromTimeout(0),
                    Executor = _testMethodAttribute,
                    TestContext = _testContextImplementation,
                };
                typeof(TestMethodInfo).GetField("_executionContext", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(invocation, captured);

                TestResult result = await invocation.InvokeAsync(null);

                transitions.Should().Equal(
                    "constructor:fixture", "context:constructed", "initialize:context-set",
                    (asyncMethod ? "async:" : "sync:") + "initialized", "cleanup:body");
                ambient.Value.Should().Be("caller");
                result.Outcome.Should().Be(failure ? UnitTestOutcome.Failed : UnitTestOutcome.Passed);
                if (failure)
                {
                    result.TestFailureException.Should().BeOfType<TestFailedException>().Which.InnerException.Should().BeSameAs(cause);
                }
                else
                {
                    result.TestFailureException.Should().BeNull();
                }
            }
        }
        finally
        {
            DummyTestClass.TestConstructorMethodBody = previousConstructor;
            DummyTestClass.TestContextSetterBody = previousSetter;
            DummyTestClass.TestInitializeMethodBody = previousInitialize;
            DummyTestClass.TestMethodBody = previousBody;
            DummyTestClass.TestCleanupMethodBody = previousCleanup;
            DummyTestClass.DummyAsyncTestMethodBody = previousAsyncBody!;
        }
    }

    public async Task TestMethodInfoInvokeShouldInitializeClassInstanceTestInitializeAndTestCleanupInOrder()
    {
        var callOrder = new List<string>();
        _testClassInfo.TestInitializeMethod = typeof(DummyTestClass).GetMethod("DummyTestInitializeMethod")!;
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod("DummyTestCleanupMethod")!;

        DummyTestClass.TestConstructorMethodBody = () => callOrder.Add("classCtor");
        DummyTestClass.TestContextSetterBody = o => callOrder.Add("testContext");
        DummyTestClass.TestInitializeMethodBody = classInstance => callOrder.Add("testInit");
        DummyTestClass.TestMethodBody = classInstance => callOrder.Add("testMethodInfo");
        DummyTestClass.TestCleanupMethodBody = classInstance => callOrder.Add("testCleanup");

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        var expectedCallOrder = new List<string>
                                    {
                                        "classCtor",
                                        "testContext",
                                        "testInit",
                                        "testMethodInfo",
                                        "testCleanup",
                                    };
        expectedCallOrder.SequenceEqual(callOrder).Should().BeTrue();
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    #endregion

    #region TestMethod timeout scenarios

    public async Task TestMethodInfoInvokeShouldReturnTestFailureOnTimeout()
    {
        var testablePlatformServiceProvider = new TestablePlatformServiceProvider();

        await RunWithTestablePlatformService(testablePlatformServiceProvider, async () =>
        {
            testablePlatformServiceProvider.MockThreadOperations.CallBase = true;

            PlatformServiceProvider.Instance = testablePlatformServiceProvider;

            testablePlatformServiceProvider.MockThreadOperations.Setup(
             to => to.Execute(It.IsAny<Action>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(false);
            var method = new TestMethodInfo(_methodInfo, _testClassInfo)
            {
                TimeoutInfo = TimeoutInfo.FromTimeout(1),
                Executor = _testMethodAttribute,
            };

            TestResult result = await method.InvokeAsync(null);

            result.Outcome.Should().Be(UnitTestOutcome.Timeout);
            result.TestFailureException!.Message.Equals("Test 'DummyTestMethod' timed out after 1ms", StringComparison.Ordinal).Should().BeTrue();
        });
    }

    public async Task TestMethodInfoInvokeShouldReturnTestPassedOnCompletionWithinTimeout()
    {
        DummyTestClass.TestMethodBody = o => { /* do nothing */ };
        var method = new TestMethodInfo(_methodInfo, _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };
        TestResult result = await method.InvokeAsync(null);
        result.Outcome.Should().Be(UnitTestOutcome.Passed);
    }

    public async Task TestMethodInfoInvokeShouldCancelTokenSourceOnTimeout()
    {
        var testablePlatformServiceProvider = new TestablePlatformServiceProvider();
        await RunWithTestablePlatformService(testablePlatformServiceProvider, async () =>
        {
            testablePlatformServiceProvider.MockThreadOperations.CallBase = true;
            PlatformServiceProvider.Instance = testablePlatformServiceProvider;

            testablePlatformServiceProvider.MockThreadOperations.Setup(
             to => to.Execute(It.IsAny<Action>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Returns(false);

            var method = new TestMethodInfo(_methodInfo, _testClassInfo)
            {
                TimeoutInfo = TimeoutInfo.FromTimeout(1),
                Executor = _testMethodAttribute,
            };
            TestResult result = await method.InvokeAsync(null);

            result.Outcome.Should().Be(UnitTestOutcome.Timeout);
            result.TestFailureException!.Message.Equals("Test 'DummyTestMethod' timed out after 1ms", StringComparison.Ordinal).Should().BeTrue();
            _testContextImplementation.CancellationTokenSource.IsCancellationRequested.Should().BeTrue("Not canceled..");
        });
    }

    public async Task TestMethodInfoInvokeShouldFailOnTokenSourceCancellation()
    {
        var testablePlatformServiceProvider = new TestablePlatformServiceProvider();
        await RunWithTestablePlatformService(testablePlatformServiceProvider, async () =>
        {
            testablePlatformServiceProvider.MockThreadOperations.CallBase = true;
            PlatformServiceProvider.Instance = testablePlatformServiceProvider;

            testablePlatformServiceProvider.MockThreadOperations.Setup(
             to => to.Execute(It.IsAny<Action>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).Callback((Action action, int timeout, CancellationToken cancelToken) =>
             {
                 try
                 {
                     Task.WaitAny([Task.Delay(100000, cancelToken)], cancelToken);
                 }
                 catch (OperationCanceledException)
                 {
                 }
             });

            _testContextImplementation.CancellationTokenSource.CancelAfter(100);
            var method = new TestMethodInfo(_methodInfo, _testClassInfo)
            {
                TimeoutInfo = TimeoutInfo.FromTimeout(100000),
                Executor = _testMethodAttribute,
            };
            TestResult result = await method.InvokeAsync(null);

            result.Outcome.Should().Be(UnitTestOutcome.Timeout);
            result.TestFailureException!.Message.Equals("Test 'DummyTestMethod' was canceled", StringComparison.Ordinal).Should().BeTrue();
            _testContextImplementation.CancellationTokenSource.IsCancellationRequested.Should().BeTrue("Not canceled..");
        });
    }

    #endregion

    public void ResolveArgumentsShouldReturnProvidedArgumentsWhenTooFewParameters()
    {
        MethodInfo simpleArgumentsMethod = typeof(DummyTestClass).GetMethod("DummySimpleArgumentsMethod")!;

        var method = new TestMethodInfo(
            simpleArgumentsMethod,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        object[] arguments = ["RequiredStr1"];
        object[] expectedArguments = ["RequiredStr1"];
        object?[] resolvedArguments = method.ResolveArguments(arguments);

        resolvedArguments.Length.Should().Be(1);
        expectedArguments.SequenceEqual(resolvedArguments).Should().BeTrue();
    }

    public void ResolveArgumentsShouldReturnProvidedArgumentsWhenTooManyParameters()
    {
        MethodInfo simpleArgumentsMethod = typeof(DummyTestClass).GetMethod("DummySimpleArgumentsMethod")!;

        var method = new TestMethodInfo(
            simpleArgumentsMethod,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        object?[] arguments = ["RequiredStr1", "RequiredStr2", "ExtraStr3"];
        object?[] expectedArguments = ["RequiredStr1", "RequiredStr2", "ExtraStr3"];
        object?[] resolvedArguments = method.ResolveArguments(arguments);

        resolvedArguments.Length.Should().Be(3);
        expectedArguments.SequenceEqual(resolvedArguments).Should().BeTrue();
    }

    public void ResolveArgumentsShouldReturnAdditionalOptionalParametersWithNoneProvided()
    {
        MethodInfo optionalArgumentsMethod = typeof(DummyTestClass).GetMethod("DummyOptionalArgumentsMethod")!;

        var method = new TestMethodInfo(
            optionalArgumentsMethod,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        object?[] arguments = ["RequiredStr1"];
        object?[] expectedArguments = ["RequiredStr1", null, null];
        object?[] resolvedArguments = method.ResolveArguments(arguments);

        resolvedArguments.Length.Should().Be(3);
        expectedArguments.SequenceEqual(resolvedArguments).Should().BeTrue();
    }

    public void ResolveArgumentsShouldReturnAdditionalOptionalParametersWithSomeProvided()
    {
        MethodInfo optionalArgumentsMethod = typeof(DummyTestClass).GetMethod("DummyOptionalArgumentsMethod")!;

        var method = new TestMethodInfo(
            optionalArgumentsMethod,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        object?[] arguments = ["RequiredStr1", "OptionalStr1"];
        object?[] expectedArguments = ["RequiredStr1", "OptionalStr1", null];
        object?[] resolvedArguments = method.ResolveArguments(arguments);

        resolvedArguments.Length.Should().Be(3);
        expectedArguments.SequenceEqual(resolvedArguments).Should().BeTrue();
    }

    public void ResolveArgumentsShouldReturnEmptyParamsWithNoneProvided()
    {
        MethodInfo paramsArgumentMethod = typeof(DummyTestClass).GetMethod("DummyParamsArgumentMethod")!;

        var method = new TestMethodInfo(
            paramsArgumentMethod,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        object[] arguments = [1];
        object[] expectedArguments = [1, Array.Empty<string>()];
        object?[] resolvedArguments = method.ResolveArguments(arguments);

        resolvedArguments.Length.Should().Be(2);
        expectedArguments[0].Equals(resolvedArguments[0]).Should().BeTrue();
        resolvedArguments[1].Should().BeOfType<string[]>();
        ((string[])expectedArguments[1]).SequenceEqual((string[])resolvedArguments[1]!).Should().BeTrue();
    }

    public void ResolveArgumentsShouldReturnPopulatedParamsWithAllProvided()
    {
        MethodInfo paramsArgumentMethod = typeof(DummyTestClass).GetMethod("DummyParamsArgumentMethod")!;

        var method = new TestMethodInfo(
            paramsArgumentMethod,
            _testClassInfo)
        {
            TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
            Executor = _testMethodAttribute,
        };

        object[] arguments = [1, "str1", "str2", "str3"];
        object[] expectedArguments = [1, new string[] { "str1", "str2", "str3" }];
        object?[] resolvedArguments = method.ResolveArguments(arguments);

        resolvedArguments.Length.Should().Be(2);
        expectedArguments[0].Equals(resolvedArguments[0]).Should().BeTrue();
        resolvedArguments[1].Should().BeOfType<string[]>();
        ((string[])expectedArguments[1]).SequenceEqual((string[])resolvedArguments[1]!).Should().BeTrue();
    }

    // Regression test for https://github.com/microsoft/testfx/issues/9949
    // The params/required parameter metadata is a pure function of the MethodInfo and is cached at process
    // scope keyed by MethodInfo. Discovery unfolds data sources by default, so each row constructs a fresh
    // TestMethodInfo for the same MethodInfo; the reflective scan must still run only once across them.
    public void ResolveArguments_ComputesParameterMetadataOncePerMethodAcrossInstances()
    {
        TestMethodInfo.ResetParameterMetadataCacheForTesting();
        MethodInfo paramsArgumentMethod = typeof(DummyTestClass).GetMethod("DummyParamsArgumentMethod")!;

        for (int i = 0; i < 5; i++)
        {
            var method = new TestMethodInfo(paramsArgumentMethod, _testClassInfo)
            {
                TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
                Executor = _testMethodAttribute,
            };

            object?[] resolvedArguments = method.ResolveArguments([i, "str1", "str2"]);
            resolvedArguments.Length.Should().Be(2);
            resolvedArguments[1].Should().BeOfType<string[]>();
        }

        TestMethodInfo.ParameterMetadataScanCount.Should().Be(1);
    }

    // Regression test for https://github.com/microsoft/testfx/issues/9949
    // Under method-level parallelization several rows for the same MethodInfo can reach the cache-miss path
    // concurrently. The Lazy execution-and-publication cache must still collapse them to a single scan.
    // The test is made deterministic by (1) confirming every worker is parked before releasing them together
    // and (2) holding the first scan open (via a callback) so competing workers provably reach the still-empty
    // cache while it runs — a direct compute-then-store cache would record more than one scan here.
    public async Task ResolveArguments_ComputesParameterMetadataOnceUnderConcurrentFirstAccess()
    {
        TestMethodInfo.ResetParameterMetadataCacheForTesting();
        MethodInfo paramsArgumentMethod = typeof(DummyTestClass).GetMethod("DummyParamsArgumentMethod")!;

        const int concurrency = 8;
        using var startGate = new ManualResetEventSlim(false);
        using var scanStarted = new ManualResetEventSlim(false);
        using var releaseScan = new ManualResetEventSlim(false);
        int parkedWorkers = 0;

        // Hold the first scan open until the test releases it, so any competing misses accumulate meanwhile.
        TestMethodInfo.SetParameterMetadataScanCallbackForTesting(() =>
        {
            scanStarted.Set();
            releaseScan.Wait();
        });

        try
        {
            var tasks = new Task<object?[]>[concurrency];
            for (int i = 0; i < concurrency; i++)
            {
                tasks[i] = Task.Run(() =>
                {
                    var method = new TestMethodInfo(paramsArgumentMethod, _testClassInfo)
                    {
                        TimeoutInfo = TimeoutInfo.FromTimeout(3600 * 1000),
                        Executor = _testMethodAttribute,
                    };

                    Interlocked.Increment(ref parkedWorkers);
                    startGate.Wait();
                    return method.ResolveArguments([1, "str1", "str2"]);
                });
            }

            // Release the workers only once all of them are provably waiting at the gate.
            SpinWait.SpinUntil(() => Volatile.Read(ref parkedWorkers) == concurrency);
            startGate.Set();

            // Wait until one scan is in progress, then give the other workers time to hit the cache-miss
            // path before letting the scan finish and publish its result.
            scanStarted.Wait();
            Thread.Sleep(100);
            releaseScan.Set();

            object?[][] results = await Task.WhenAll(tasks);

            TestMethodInfo.ParameterMetadataScanCount.Should().Be(1);
            foreach (object?[] resolvedArguments in results)
            {
                resolvedArguments.Length.Should().Be(2);
                resolvedArguments[1].Should().BeOfType<string[]>();
            }
        }
        finally
        {
            releaseScan.Set();
            TestMethodInfo.SetParameterMetadataScanCallbackForTesting(null);
        }
    }

    // Verify that log output buffers are cleared between invocations to prevent
    // exponential memory growth with DynamicData tests.
    // NOTE: The TestClassInfo (class init/cleanup) and UnitTestRunner (assembly init/cleanup)
    // call sites use the same GetAndClear* methods tested in isolation in
    // TestContextImplementationTests.GetAndClear{Output,Error,Trace}_ShouldReturnContentThenClearBuffer.
    public async Task InvokeAsync_ShouldNotAccumulateLogOutputAcrossMultipleInvocations()
    {
        DummyTestClass.TestMethodBody = _ => _testContextImplementation.StandardOutputBuilder.Append("invocation_output");

        TestResult result1 = await _testMethodInfo.InvokeAsync(null);
        TestResult result2 = await _testMethodInfo.InvokeAsync(null);

        result1.LogOutput.Should().Be("invocation_output");
        result2.LogOutput.Should().Be("invocation_output");
    }

    public async Task InvokeAsync_ShouldNotAccumulateLogErrorAcrossMultipleInvocations()
    {
        DummyTestClass.TestMethodBody = _ => _testContextImplementation.StandardErrorBuilder.Append("error_output");

        TestResult result1 = await _testMethodInfo.InvokeAsync(null);
        TestResult result2 = await _testMethodInfo.InvokeAsync(null);

        result1.LogError.Should().Be("error_output");
        result2.LogError.Should().Be("error_output");
    }

    public async Task InvokeAsync_ShouldNotAccumulateDebugTraceAcrossMultipleInvocations()
    {
        DummyTestClass.TestMethodBody = _ => _testContextImplementation.TraceBuilder.Append("trace_output");

        TestResult result1 = await _testMethodInfo.InvokeAsync(null);
        TestResult result2 = await _testMethodInfo.InvokeAsync(null);

        result1.DebugTrace.Should().Be("trace_output");
        result2.DebugTrace.Should().Be("trace_output");
        result1.LogError.Should().BeNull();
        result2.LogError.Should().BeNull();
    }

    public void Ctor_WhenMethodHasMultipleRetryBaseAttributes_ThrowsTypeInspectionException()
    {
        MethodInfo methodInfo = typeof(DummyTestClassWithMultipleRetryAttributes).GetMethod(nameof(DummyTestClassWithMultipleRetryAttributes.TestMethodWithMultipleRetryAttributes))!;
        ConstructorInfo constructorInfo = typeof(DummyTestClassWithMultipleRetryAttributes).GetConstructor([])!;
        var testClassInfo = new TestClassInfo(typeof(DummyTestClassWithMultipleRetryAttributes), constructorInfo, isParameterlessConstructor: true, new TestClassAttribute(), _testAssemblyInfo);

        Action action = () => _ = new TestMethodInfo(methodInfo, testClassInfo);
        string expectedMessage = string.Format(
            CultureInfo.CurrentCulture,
            Resource.UTA_MultipleAttributesOnTestMethod,
            typeof(DummyTestClassWithMultipleRetryAttributes).FullName,
            methodInfo.Name,
            nameof(RetryBaseAttribute));
        action.Should().Throw<TypeInspectionException>().WithMessage(expectedMessage);
    }

    #region helper methods

    private async Task VerifyGlobalCleanupAfterLocalCancellationAsync(
        bool throwCancellation,
        bool throwUnrelatedFailure = false,
        bool throwGlobalFailure = false,
        bool hasBaseCleanup = false,
        bool cancelLocal = true)
    {
        List<string> events = [];
        CancellationTokenSource originalSource = _testContextImplementation.CancellationTokenSource;
        CancellationTokenSource? globalSource = null;
        var localFailure = new InvalidOperationException("local cleanup failed after cancellation");
        var globalFailure = new InvalidOperationException("global cleanup also failed");
        DummyTestClass.TestCleanupMethodBody = _ =>
        {
            events.Add("local");
            if (cancelLocal)
            {
                originalSource.Cancel();
            }

            if (throwUnrelatedFailure)
            {
                throw localFailure;
            }

            if (throwCancellation)
            {
                originalSource.Token.ThrowIfCancellationRequested();
            }
        };
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = context =>
        {
            events.Add("global");
            globalSource = context.CancellationTokenSource;
            return throwGlobalFailure
                ? throw globalFailure
                : Task.CompletedTask;
        };
        MethodInfo localCleanup = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        _testClassInfo.TestCleanupMethod = localCleanup;
        if (hasBaseCleanup)
        {
            _testClassInfo.BaseTestCleanupMethodsQueue.Add(typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummySecondTestCleanupMethod))!);
        }

        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        events.Should().Equal("local", "global");
        originalSource.IsCancellationRequested.Should().Be(cancelLocal);
        globalSource.Should().NotBeNull();
        if (cancelLocal)
        {
            globalSource.Should().NotBeSameAs(originalSource);
        }
        else
        {
            globalSource.Should().BeSameAs(originalSource);
        }

        globalSource!.IsCancellationRequested.Should().BeFalse();
        result.Outcome.Should().Be(throwUnrelatedFailure ? UnitTestOutcome.Failed : UnitTestOutcome.Timeout);
        TestFailedException failure;
        if (throwGlobalFailure)
        {
            AggregateException failures = result.TestFailureException.Should().BeOfType<AggregateException>().Subject;
            failures.InnerExceptions.Should().HaveCount(2);
            failure = failures.InnerExceptions[0].Should().BeOfType<TestFailedException>().Subject;
            TestFailedException globalCleanupFailure = failures.InnerExceptions[1].Should().BeOfType<TestFailedException>().Subject;
            globalCleanupFailure.InnerException.Should().BeSameAs(globalFailure);
            globalCleanupFailure.Message.Should().Contain(nameof(DummyTestClass.DummyGlobalTestCleanupMethod));
        }
        else
        {
            failure = result.TestFailureException.Should().BeOfType<TestFailedException>().Subject;
        }

        failure.Message.Should().Contain(localCleanup.Name);
        failure.Outcome.Should().Be(throwUnrelatedFailure ? UnitTestOutcome.Failed : UnitTestOutcome.Timeout);
        if (throwUnrelatedFailure)
        {
            failure.InnerException.Should().BeSameAs(localFailure);
        }
    }

    private Task<TestResult> InvokeWithTestDeadlineAsync()
    {
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeoutAttribute(new TimeoutAttribute(1_000) { CooperativeCancellation = true });

        return _testMethodInfo.InvokeAsync(null);
    }

    private async Task VerifyNonCooperativeTerminalCleanupCancellationAsync(bool globalCleanup, bool useSynchronizationContext)
    {
        var cleanupEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCleanup = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workerCompleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool cleanupCompleted = false;
        IPlatformServiceProvider previousServices = PlatformServiceProvider.Instance;
        var services = new TestablePlatformServiceProvider();
        services.MockThreadOperations
            .Setup(operations => operations.Execute(It.IsAny<Action>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns((Action action, int timeout, CancellationToken token) => new ThreadOperations().Execute(
                () =>
                {
                    try
                    {
                        action();
                    }
                    finally
                    {
                        workerCompleted.TrySetResult(true);
                    }
                },
                timeout,
                token));

        async Task CancelDuringCleanupAsync()
        {
            _testContextImplementation.CancellationTokenSource.Cancel();
            cleanupEntered.TrySetResult(true);
            await releaseCleanup.Task;
            cleanupCompleted = true;
        }

        if (globalCleanup)
        {
            DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ => CancelDuringCleanupAsync();
            _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        }
        else
        {
            DummyTestClass.TestCleanupMethodBodyAsync = _ => CancelDuringCleanupAsync();
            _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethodAsync))!;
        }

        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(30_000);
        using SingleThreadedSynchronizationContextForTesting? synchronizationContext = useSynchronizationContext ? new SingleThreadedSynchronizationContextForTesting() : null;
        PlatformServiceProvider.Instance = services;
        Task<TestResult> invocation = useSynchronizationContext
            ? RunInvokeAsyncOnContextAsync(_testMethodInfo, synchronizationContext!)
            : Task.Run(() => _testMethodInfo.InvokeAsync(null));
        TestResult result;
        try
        {
            await WaitForCompletionAsync(cleanupEntered.Task);
            invocation.IsCompleted.Should().BeFalse("cancellation must not end the wait for an already-running cleanup");
            releaseCleanup.TrySetResult(true);
            await WaitForCompletionAsync(invocation);
            result = await invocation;
        }
        finally
        {
            releaseCleanup.TrySetResult(true);
            try
            {
                await WaitForCompletionAsync(Task.WhenAll(
                    invocation,
                    useSynchronizationContext ? Task.WhenAll(synchronizationContext!.DispatchedTasks) : workerCompleted.Task));
            }
            finally
            {
                PlatformServiceProvider.Instance = previousServices;
            }
        }

        cleanupCompleted.Should().BeTrue();
        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        result.TestFailureException.Should().BeOfType<TestFailedException>().Which.Message.Should().Be(string.Format(
            CultureInfo.CurrentCulture,
            Resource.Execution_Test_Cancelled,
            _testMethodInfo.TestMethodName));
    }

    private async Task VerifyTestCleanupObservesRunCancellationAsync(bool contextObservesRunCancellation, bool cancelTestLocally)
    {
        var runCancellation = new TestRunCancellationToken();
        IPlatformServiceProvider services = PlatformServiceProvider.Instance;
        TestRunCancellationToken? previousRunCancellation = services.TestRunCancellationToken;
        using var context = new TestContextImplementation(
            null,
            typeof(DummyTestClass).FullName,
            new Dictionary<string, object?>(),
            null,
            contextObservesRunCancellation ? runCancellation : null);
        _testMethodInfo.TestContext = context;
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);
        CancellationTokenSource? testSource = null;
        CancellationTokenSource? cleanupSource = null;
        bool? cancelledBeforeRunCancellation = null;
        bool? cancelledByRunCancellation = null;
        DummyTestClass.TestMethodBody = _ =>
        {
            testSource = context.CancellationTokenSource;
            if (cancelTestLocally)
            {
                testSource.Cancel();
            }
        };
        DummyTestClass.TestCleanupMethodBody = _ =>
        {
            cleanupSource = context.CancellationTokenSource;
            cancelledBeforeRunCancellation = cleanupSource.IsCancellationRequested;

            // Cancellation callbacks run synchronously, so the cleanup source must already be cancelled here.
            runCancellation.Cancel();
            cancelledByRunCancellation = cleanupSource.IsCancellationRequested;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethod))!;
        services.TestRunCancellationToken = runCancellation;
        try
        {
            await _testMethodInfo.InvokeAsync(null);

            testSource.Should().NotBeNull();
            if (cancelTestLocally)
            {
                cleanupSource.Should().NotBeSameAs(testSource, "a locally cancelled source is renewed before cleanup");
            }
            else
            {
                cleanupSource.Should().BeSameAs(testSource, "a healthy source is kept for cleanup");
            }

            cancelledBeforeRunCancellation.Should().BeFalse();
            cancelledByRunCancellation.Should().BeTrue();
        }
        finally
        {
            services.TestRunCancellationToken = previousRunCancellation;
        }
    }

    private async Task VerifyNonCooperativeBodyCancellationAsync(
        bool cancelRunDuringCleanup,
        bool expireDeadline,
        bool expireBeforeMonitorReturns = false)
    {
        const int CleanupDeadlineMilliseconds = 5_000;
        const int DeadlineExpiryMarginMilliseconds = 100;
        using ManualResetEventSlim cleanupEntered = new();
        var releaseCleanup = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupCanceled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var runCancellation = new TestRunCancellationToken();
        CancellationTokenSource? cleanupSource = null;
        Task? worker = null;
        Task<TestResult>? invocation = null;
        int globalCalls = 0;
        IPlatformServiceProvider previousServices = PlatformServiceProvider.Instance;
        var services = new TestablePlatformServiceProvider { TestRunCancellationToken = runCancellation };
        services.MockThreadOperations
            .Setup(operations => operations.Execute(It.IsAny<Action>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns((Action action, int timeout, CancellationToken token) =>
            {
                worker = Task.Run(action, CancellationToken.None);
                cleanupEntered.Wait(TimeSpan.FromSeconds(30), CancellationToken.None).Should().BeTrue();
                token.IsCancellationRequested.Should().BeTrue();
                if (expireBeforeMonitorReturns)
                {
                    // The margin avoids timer-tick rounding when proving that the original budget is exhausted.
                    using var deadline = new CancellationTokenSource(timeout + DeadlineExpiryMarginMilliseconds);
                    deadline.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30)).Should().BeTrue();
                }

                return false;
            });
        DummyTestClass.TestMethodBody = _ =>
        {
            _testContextImplementation.CancellationTokenSource.Cancel();
            throw new InvalidOperationException("test body failed after cancellation");
        };
        DummyTestClass.TestCleanupMethodBodyAsync = async _ =>
        {
            cleanupSource = _testContextImplementation.CancellationTokenSource;
            using CancellationTokenRegistration registration = cleanupSource.Token.Register(() => cleanupCanceled.TrySetResult(true));
            cleanupEntered.Set();
            await releaseCleanup.Task;
        };
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = _ =>
        {
            globalCalls++;
            return Task.CompletedTask;
        };
        _testClassInfo.TestCleanupMethod = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethodAsync))!;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(expireDeadline ? CleanupDeadlineMilliseconds : 30_000);
        PlatformServiceProvider.Instance = services;
        TestResult result;
        try
        {
            // Execute returns only after the worker renewed its cleanup source, fixing the monitor/worker interleaving.
            invocation = _testMethodInfo.InvokeAsync(null);
            cleanupSource.Should().NotBeNull();
            cleanupSource!.IsCancellationRequested.Should().Be(
                expireBeforeMonitorReturns,
                "only an elapsed whole-test deadline may cancel the renewed source at this point");
            if (!expireBeforeMonitorReturns)
            {
                invocation.IsCompleted.Should().BeFalse("the original test budget still permits cleanup to finish");
            }

            if (cancelRunDuringCleanup)
            {
                runCancellation.Cancel();
            }

            if (cancelRunDuringCleanup || expireDeadline)
            {
                await WaitForCompletionAsync(cleanupCanceled.Task);
            }

            releaseCleanup.TrySetResult(true);
            await WaitForCompletionAsync(invocation);
            result = await invocation;
        }
        finally
        {
            releaseCleanup.TrySetResult(true);
            try
            {
                try
                {
                    if (invocation is not null)
                    {
                        await WaitForCompletionAsync(invocation);
                    }
                }
                finally
                {
                    if (worker is not null)
                    {
                        await WaitForCompletionAsync(worker);
                    }
                }
            }
            finally
            {
                PlatformServiceProvider.Instance = previousServices;
            }
        }

        globalCalls.Should().Be(cancelRunDuringCleanup || expireDeadline ? 0 : 1);
        cleanupSource!.IsCancellationRequested.Should().Be(cancelRunDuringCleanup || expireDeadline);
        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        result.ExceptionMessage.Should().Be(expireBeforeMonitorReturns
            ? string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Timeout, _testMethodInfo.TestMethodName, CleanupDeadlineMilliseconds)
            : string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Cancelled, _testMethodInfo.TestMethodName));
    }

    private async Task VerifyNonCooperativeGlobalCleanupAsync(bool useSynchronizationContext, bool expireDeadline)
    {
        const int TestDeadlineMilliseconds = 5_000;
        var localEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var globalEntered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseGlobal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var workerCompleted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenSource? localSource = null;
        bool globalCompleted = false;
        bool globalCancellationRequested = false;
        bool monitorCanceledByLocalCleanup = false;
        CancellationToken monitorToken = default;
        IPlatformServiceProvider previousServices = PlatformServiceProvider.Instance;
        var services = new TestablePlatformServiceProvider();
        services.MockThreadOperations
            .Setup(operations => operations.Execute(It.IsAny<Action>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Returns((Action action, int timeout, CancellationToken token) =>
            {
                monitorToken = token;
                return new ThreadOperations().Execute(
                    () =>
                    {
                        try
                        {
                            action();
                        }
                        finally
                        {
                            workerCompleted.TrySetResult(true);
                        }
                    },
                    timeout,
                    token);
            });
        MethodInfo localCleanup = typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyTestCleanupMethodAsync))!;
        _testClassInfo.TestCleanupMethod = localCleanup;
        _testAssemblyInfo.GlobalTestCleanups.Add((typeof(DummyTestClass).GetMethod(nameof(DummyTestClass.DummyGlobalTestCleanupMethod))!, null));
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(TestDeadlineMilliseconds);
        DummyTestClass.TestCleanupMethodBodyAsync = _ =>
        {
            localSource = _testContextImplementation.CancellationTokenSource;
            var canceled = Task.Delay(Timeout.Infinite, localSource.Token);
            localEntered.TrySetResult(true);
            return canceled;
        };
        DummyTestClass.GlobalTestCleanupMethodBodyAsync = async context =>
        {
            monitorCanceledByLocalCleanup = monitorToken.IsCancellationRequested;
            globalEntered.TrySetResult(true);
            if (expireDeadline)
            {
                await Task.WhenAny(releaseGlobal.Task, Task.Delay(Timeout.Infinite, context.CancellationToken));
                globalCancellationRequested = context.CancellationToken.IsCancellationRequested;
            }
            else
            {
                await releaseGlobal.Task;
            }

            globalCompleted = true;
        };

        using SingleThreadedSynchronizationContextForTesting? synchronizationContext = useSynchronizationContext ? new SingleThreadedSynchronizationContextForTesting() : null;
        PlatformServiceProvider.Instance = services;
        Task<TestResult> invocation = useSynchronizationContext
            ? RunInvokeAsyncOnContextAsync(_testMethodInfo, synchronizationContext!)
            // The real monitor blocks; leave thread-pool workers available for cleanup continuations.
            : Task.Factory.StartNew(
                () => _testMethodInfo.InvokeAsync(null),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default).Unwrap();
        TestResult result;
        try
        {
            await WaitForCompletionAsync(Task.WhenAny(localEntered.Task, invocation));
            localEntered.Task.IsCompleted.Should().BeTrue("the local cleanup must start before its cancellation is requested");
            // Exercise local cancellation after startup, rather than racing a short fixture timer against dispatch.
            localSource!.Cancel();
            await WaitForCompletionAsync(Task.WhenAny(globalEntered.Task, invocation));
            globalEntered.Task.IsCompleted.Should().BeTrue("local cleanup cancellation must not bypass global cleanup");
            invocation.IsCompleted.Should().BeFalse("the original invocation must still wait for the blocked global cleanup");
            if (!expireDeadline)
            {
                releaseGlobal.TrySetResult(true);
            }

            await WaitForCompletionAsync(invocation);
            result = await invocation;
        }
        finally
        {
            localSource?.Cancel();
            releaseGlobal.TrySetResult(true);
            var operations = Task.WhenAll(
                invocation,
                useSynchronizationContext
                    ? Task.WhenAll(synchronizationContext!.DispatchedTasks)
                    : workerCompleted.Task);
            try
            {
                await WaitForCompletionAsync(operations);
            }
            finally
            {
                if (operations.IsCompleted)
                {
                    PlatformServiceProvider.Instance = previousServices;
                }
            }
        }

        globalCompleted.Should().BeTrue();
        monitorCanceledByLocalCleanup.Should().BeFalse();
        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        if (expireDeadline)
        {
            globalCancellationRequested.Should().BeTrue();
            result.ExceptionMessage.Should().Be(string.Format(
                CultureInfo.CurrentCulture,
                Resource.Execution_Test_Timeout,
                _testMethodInfo.TestMethodName,
                TestDeadlineMilliseconds));
        }
        else
        {
            result.ExceptionMessage.Should().Contain(localCleanup.Name);
        }
    }

    private TestMethodInfo CreateCancellationTokenTestMethod(string methodName)
    {
        Type type = typeof(CancellationTokenInvocationFixture);
        TestClassInfo parent = new(type, type.GetConstructor([])!, true, _classAttribute, _testAssemblyInfo);
        return new TestMethodInfo(type.GetMethod(methodName)!, parent)
        {
            TestContext = _testContextImplementation,
            TimeoutInfo = TimeoutInfo.FromTimeout(0),
            Executor = _testMethodAttribute,
        };
    }

    private static IDisposable UseCancellationTokenInstances(params CancellationTokenInvocationFixture[] instances)
        => TestClassInstanceFactoryProvider.Push(new QueueTestClassInstanceFactory(
            [.. instances.Select(instance => new CountingTestClassInstanceLease(instance))]));

    private static async Task RunWithTestablePlatformService(TestablePlatformServiceProvider testablePlatformServiceProvider, Func<Task> action)
    {
        try
        {
            testablePlatformServiceProvider.MockThreadOperations.
                Setup(tho => tho.Execute(It.IsAny<Action>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).
                Returns(true).
                Callback((Action a, int timeout, CancellationToken token) => a.Invoke());

            await action();
        }
        finally
        {
            PlatformServiceProvider.Instance = null;
        }
    }

    private TestMethodInfo CreateTestMethodInfoForRetryAttributeTests(string methodName)
        => CreateTestMethodInfoForRetryAttributeTests<DummyTestClassWithRetryAttributeMethods>(methodName);

    private TestMethodInfo CreateTestMethodInfoForRetryAttributeTests<TClass>(string methodName)
    {
        Type classType = typeof(TClass);
        MethodInfo methodInfo = classType.GetMethod(methodName)!;
        ConstructorInfo constructorInfo = classType.GetConstructor([])!;
        var testClassInfo = new TestClassInfo(classType, constructorInfo, isParameterlessConstructor: true, _classAttribute, _testAssemblyInfo);

        return new TestMethodInfo(methodInfo, testClassInfo);
    }

    private static Task YieldFixtureAsync()
        => YieldFixtureAsync((SingleThreadedSynchronizationContextForTesting)SynchronizationContext.Current!);

    private static Task YieldFixtureAsync(SingleThreadedSynchronizationContextForTesting pump)
    {
        // The pump cannot run this callback until the invocation yields. Completing on the thread pool
        // then makes a missing context capture observable without depending on a timer.
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        pump.Post(_ => ThreadPool.QueueUserWorkItem(_ => completion.SetResult(true)), null);
        return completion.Task;
    }

    private static async Task<TestResult> RunInvokeAsyncOnContextAsync(
        TestMethodInfo info,
        SingleThreadedSynchronizationContextForTesting ctx)
    {
        var tcs = new TaskCompletionSource<TestResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ctx.Post(
            _ => _ = info.InvokeAsync(null).ContinueWith(
                t =>
                {
                    if (t.IsFaulted)
                    {
                        tcs.SetException(t.Exception!);
                    }
                    else if (t.IsCanceled)
                    {
                        tcs.SetCanceled();
                    }
                    else
                    {
                        tcs.SetResult(t.Result);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default),
            null);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task completed = await Task.WhenAny(tcs.Task, Task.Delay(Timeout.Infinite, cts.Token));
        completed.Should().BeSameAs(tcs.Task, "Timed out waiting for InvokeAsync to complete.");

        return await tcs.Task;
    }

    private static async Task WaitForCompletionAsync(Task task)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        Task completed = await Task.WhenAny(task, Task.Delay(Timeout.Infinite, cts.Token));
        completed.Should().BeSameAs(task, "Timed out waiting for background invocation cleanup.");
        await task;
    }

    #endregion

    #region Test data

    public sealed class CancellationTokenInvocationFixture
    {
        public TestContext TestContext { get; set; } = null!;

        public Action<CancellationToken> Body { get; set; } = _ => { };

        public Action InitializeBody { get; set; } = () => { };

        public object?[]? ReceivedData { get; private set; }

        public Type? GenericType { get; private set; }

        public void Initialize() => InitializeBody();

        [TestMethod]
        public void TokenOnly(CancellationToken token) => Body(token);

        [TestMethod]
        public async Task TaskTokenOnly(CancellationToken token)
        {
            await Task.CompletedTask.ConfigureAwait(false);
            Body(token);
        }

        [TestMethod]
        public ValueTask ValueTaskTokenOnly(CancellationToken token)
        {
            Body(token);
            return default;
        }

        [TestMethod]
        public void DataAndToken(int value, CancellationToken token)
        {
            ReceivedData = [value];
            Body(token);
        }

        [TestMethod]
        public void OptionalDataAndToken(int value = 7, string label = "fallback", CancellationToken token = default)
        {
            ReceivedData = [value, label];
            Body(token);
        }

        [TestMethod]
        public void SingleArrayAndToken(object?[] data, CancellationToken token)
        {
            ReceivedData = data;
            Body(token);
        }

        [TestMethod]
        public void OptionalSingleArrayAndToken(object?[] data, CancellationToken token = default)
        {
            ReceivedData = data;
            Body(token);
        }

        [TestMethod]
        public void GenericDataAndToken<T>(T value, CancellationToken token)
        {
            ReceivedData = [value];
            GenericType = typeof(T);
            Body(token);
        }

        [TestMethod]
        public void ParamsTokens(params CancellationToken[] tokens)
        {
            ReceivedData = [tokens];
            Body(CancellationToken.None);
        }

        [TestMethod]
        public void NullableToken(CancellationToken? token) => Body(token ?? default);

        [TestMethod]
        public void TokenSource(CancellationTokenSource source) => Body(source.Token);

        [TestMethod]
        public void ByRefToken(ref CancellationToken token) => Body(token);

        [TestMethod]
        public void NonTrailingToken(CancellationToken token, int value) => Body(token);

        [TestMethod]
        public void TwoDataAndToken(int first, int second, CancellationToken token) => Body(token);
    }

    private sealed class CallbackTestClassInstanceFactory(Func<ITestClassInstanceLease> createInstance) : ITestClassInstanceFactory
    {
        public ITestClassInstanceLease CreateInstance(Type testClassType, TestContext testContext)
        {
            _ = testClassType;
            _ = testContext;
            return createInstance();
        }
    }

    private sealed class SequencedTestClassInstanceFactory(
        ITestClassInstanceLease firstLease,
        Exception secondException) : ITestClassInstanceFactory
    {
        private int _activationCount;

        public ITestClassInstanceLease CreateInstance(Type testClassType, TestContext testContext)
        {
            _ = testClassType;
            _ = testContext;
            return Interlocked.Increment(ref _activationCount) == 1
                ? firstLease
                : throw secondException;
        }
    }

    private sealed class QueueTestClassInstanceFactory(params ITestClassInstanceLease[] leases) : ITestClassInstanceFactory
    {
        private readonly ConcurrentQueue<ITestClassInstanceLease> _leases = new(leases);

        public ITestClassInstanceLease CreateInstance(Type testClassType, TestContext testContext)
        {
            _ = testClassType;
            _ = testContext;
            return _leases.TryDequeue(out ITestClassInstanceLease? lease)
                ? lease
                : throw new InvalidOperationException("No activation lease is available.");
        }
    }

    private sealed class CountingTestClassInstanceLease(object instance, Exception? disposeException = null) : ITestClassInstanceLease
    {
        private readonly TaskCompletionSource<object?> _disposalCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public object Instance { get; } = instance;

        public bool RequiresCleanup => true;

        public int DisposeCount { get; private set; }

        public SynchronizationContext? DisposalContext { get; private set; }

        public Task DisposalCompleted => _disposalCompleted.Task;

        public Task DisposeAsync()
        {
            DisposalContext = SynchronizationContext.Current;
            DisposeCount++;
            _disposalCompleted.TrySetResult(null);
            return disposeException is null
                ? Task.CompletedTask
                : Task.FromException(disposeException);
        }
    }

    private sealed class YieldingTestClassInstanceLease(object instance) : ITestClassInstanceLease
    {
        public object Instance { get; } = instance;

        public bool RequiresCleanup => true;

        public Task DisposeAsync() => YieldFixtureAsync();
    }

    private sealed class SingleThreadedSynchronizationContextForTesting : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
        private readonly ConcurrentQueue<Task> _dispatchedTasks = new();
        private readonly Thread _thread;

        public Task[] DispatchedTasks => _dispatchedTasks.ToArray();

        public SingleThreadedSynchronizationContextForTesting()
        {
            _thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(this);
                foreach ((SendOrPostCallback callback, object? state) in _queue.GetConsumingEnumerable())
                {
                    callback(state);
                }
            })
            {
                IsBackground = true,
            };
            _thread.Start();
        }

        public override void Post(SendOrPostCallback d, object? state)
        {
            if (state is Task<Task> task)
            {
                _dispatchedTasks.Enqueue(task.Unwrap());
            }

            try
            {
                _queue.TryAdd((d, state));
            }
            catch (InvalidOperationException)
            {
                // Collection completed (after Dispose called CompleteAdding) or disposed
            }
        }

        public void Dispose()
        {
            _queue.CompleteAdding();
            if (!_thread.Join(TimeSpan.FromSeconds(5)))
            {
                // Thread is background, so it will be killed on process exit.
                // Avoid hanging the test run indefinitely.
            }

            _queue.Dispose();
        }
    }

    private sealed class NonPumpingSynchronizationContextForTesting : SynchronizationContext
    {
        private int _postCount;

        public int PostCount => Volatile.Read(ref _postCount);

        // Drops the callback, like a context whose thread never pumps its queue.
        public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref _postCount);

        public override SynchronizationContext CreateCopy() => this;
    }

    public class DummyTestClassBase
    {
        public static Action<DummyTestClassBase> BaseTestClassMethodBody { get; set; } = null!;

        public void DummyBaseTestClassMethod() => BaseTestClassMethodBody(this);
    }

    public class DummyTestClass : DummyTestClassBase
    {
        private static TestContext s_tc = null!;

        public DummyTestClass() => TestConstructorMethodBody();

        public DummyTestClass(TestContext tc) => (tc is not null).Should().BeTrue();

        public static Action TestConstructorMethodBody { get; set; } = null!;

        public static Action<object> TestContextSetterBody { get; set; } = null!;

        public static Func<DummyTestClass, Task> TestInitializeMethodBodyAsync { get; set; } = null!;

        public static Action<DummyTestClass> TestInitializeMethodBody { get; set; } = null!;

        public static Action<DummyTestClass> TestMethodBody { get; set; } = null!;

        public static Action<DummyTestClass> TestCleanupMethodBody { get; set; } = null!;

        public static Func<DummyTestClass, Task> TestCleanupMethodBodyAsync { get; set; } = null!;

        public static Func<Task> DummyAsyncTestMethodBody { get; set; } = null!;

        public static Func<TestContext, Task> GlobalTestInitializeMethodBodyAsync { get; set; } = null!;

        public static Func<TestContext, Task> GlobalTestCleanupMethodBodyAsync { get; set; } = null!;

        public static TestContext GetTestContext() => s_tc;

        public TestContext TestContext
        {
            get => throw new NotImplementedException();

            set
            {
                TestContextSetterBody(value);
                s_tc = value;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public void DummyTestInitializeMethod() => TestInitializeMethodBody(this);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public async Task DummyTestInitializeMethodAsync() => await TestInitializeMethodBodyAsync(this);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public void DummyTestCleanupMethod() => TestCleanupMethodBody(this);

        public void DummySecondTestCleanupMethod() => TestCleanupMethodBody(this);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public async Task DummyTestCleanupMethodAsync() => await TestCleanupMethodBodyAsync(this);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public void DummyTestMethod() => TestMethodBody(this);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public Task DummyAsyncTestMethod() =>
            // We use this method to validate async TestInitialize, TestCleanup, TestMethod
            DummyAsyncTestMethodBody();

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public void DummySimpleArgumentsMethod(string str1, string str2) => TestMethodBody(this);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public void DummyOptionalArgumentsMethod(string str1, string? str2 = null, string? str3 = null) => TestMethodBody(this);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public void DummyParamsArgumentMethod(int i, params string[] args) => TestMethodBody(this);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public static async Task DummyGlobalTestInitializeMethod(TestContext testContext) => await GlobalTestInitializeMethodBodyAsync(testContext);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public static async Task DummyGlobalTestCleanupMethod(TestContext testContext) => await GlobalTestCleanupMethodBodyAsync(testContext);

        public static async Task DummySecondGlobalTestCleanupMethod(TestContext testContext) => await GlobalTestCleanupMethodBodyAsync(testContext);

        // The non-async global fixtures return the body's task directly so it can complete off the caller's synchronization context.
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public static Task DummyNonAsyncGlobalTestInitializeMethod(TestContext testContext) => GlobalTestInitializeMethodBodyAsync(testContext);

        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
        public static Task DummyNonAsyncGlobalTestCleanupMethod(TestContext testContext) => GlobalTestCleanupMethodBodyAsync(testContext);
    }

    public class DummyTestClassWithRetryAttributeMethods
    {
        [TestMethod]
        public void MethodWithoutRetryAttribute()
        {
        }

        [Retry(3)]
        [TestMethod]
        public void MethodWithRetryAttribute()
        {
        }

        [Retry(2)]
        [DerivedRetry]
        [TestMethod]
        public void MethodWithMultipleRetryAttributes()
        {
        }
    }

    [AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
    public sealed class DerivedRetryAttribute : RetryBaseAttribute
    {
        protected internal override Task<RetryResult> ExecuteAsync(RetryContext retryContext)
            => throw new NotSupportedException();
    }

    [Retry(4)]
    public class DummyTestClassWithClassLevelRetry
    {
        [TestMethod]
        public void MethodWithoutRetryAttribute()
        {
        }

        [TestMethod]
        [Retry(7)]
        public void MethodWithRetryAttribute()
        {
        }

        [TestMethod]
        [Retry(1)]
        public void MethodWithSmallerRetryAttribute()
        {
        }
    }

    public class DerivedFromClassWithClassLevelRetry : DummyTestClassWithClassLevelRetry
    {
        [TestMethod]
        public void MethodInDerivedClass()
        {
        }
    }

    [DummyClassLevelRetry1]
    [DummyClassLevelRetry2]
    public class DummyTestClassWithMultipleClassLevelRetryAttributes
    {
        [TestMethod]
        public void TestMethod()
        {
        }

        [TestMethod]
        [Retry(2)]
        public void TestMethodWithOwnRetry()
        {
        }
    }

    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    private sealed class DummyClassLevelRetry1Attribute : RetryBaseAttribute
    {
        protected internal override Task<RetryResult> ExecuteAsync(RetryContext retryContext) => throw new NotSupportedException();
    }

    [AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
    private sealed class DummyClassLevelRetry2Attribute : RetryBaseAttribute
    {
        protected internal override Task<RetryResult> ExecuteAsync(RetryContext retryContext) => throw new NotSupportedException();
    }

    public class DummyTestClassWithParameterizedCtor
    {
        public DummyTestClassWithParameterizedCtor(int x)
        {
        }
    }

    public class DummyTestClassWithMultipleRetryAttributes
    {
        [TestMethod]
        [DummyRetryAttribute1]
        [DummyRetryAttribute2]
        public void TestMethodWithMultipleRetryAttributes()
        {
        }
    }

    private sealed class DummyRetryAttribute1 : RetryBaseAttribute
    {
        protected internal override Task<RetryResult> ExecuteAsync(RetryContext retryContext) => throw new NotSupportedException();
    }

    private sealed class DummyRetryAttribute2 : RetryBaseAttribute
    {
        protected internal override Task<RetryResult> ExecuteAsync(RetryContext retryContext) => throw new NotSupportedException();
    }

    public class DummyTestClassWithTestContextWithoutSetter
    {
        public TestContext TestContext => null!;
    }

    public class DummyTestClassWithDisposable : IDisposable
    {
        public static Action? DisposeMethodBody { get; set; }

        public static Action<DummyTestClassWithDisposable>? DummyTestCleanupMethodBody { get; set; }

        public void Dispose() => DisposeMethodBody!();

        public void DummyTestMethod()
        {
        }

        public void DummyTestCleanupMethod() => DummyTestCleanupMethodBody!(this);
    }

#if NET6_0_OR_GREATER
    public class DummyTestClassWithAsyncDisposable : IAsyncDisposable
    {
        public static Action? DisposeAsyncMethodBody { get; set; }

        public static Action<DummyTestClassWithDisposable>? DummyTestCleanupMethodBody { get; set; }

        public void DummyTestMethod()
        {
        }

        public ValueTask DisposeAsync()
        {
            DisposeAsyncMethodBody!();
            return ValueTask.CompletedTask;
        }
    }

    public class DummyTestClassWithAsyncDisposableAndDisposable : IAsyncDisposable, IDisposable
    {
        public static Action? DisposeMethodBody { get; set; }

        public static Action? DisposeAsyncMethodBody { get; set; }

        public static Action<DummyTestClassWithDisposable>? DummyTestCleanupMethodBody { get; set; }

        public void DummyTestMethod()
        {
        }

        public ValueTask DisposeAsync()
        {
            DisposeAsyncMethodBody!();
            return ValueTask.CompletedTask;
        }

        public void Dispose() => DisposeMethodBody!();
    }

    public class DummyTestClassWithYieldingAsyncDisposableAndDisposable : IAsyncDisposable, IDisposable
    {
        public static SynchronizationContext? DisposeContext { get; set; }

        public void DummyTestMethod()
        {
        }

        public ValueTask DisposeAsync() => new(YieldFixtureAsync());

        public void Dispose() => DisposeContext = SynchronizationContext.Current;
    }
#endif

    public async Task DirectInvokerPreservesFrameworkFailuresAndReportsMalformedReflectionFailures()
    {
        var original = new TestFailedException(UnitTestOutcome.Inconclusive, "registered invoker failure");
        using (var provider = new DirectInvokerProvider(_methodInfo, (_, _) => throw original))
        {
            _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);
            TestResult result = await _testMethodInfo.InvokeAsync(null);
            result.Outcome.Should().Be(UnitTestOutcome.Inconclusive);
            result.TestFailureException.Should().BeSameAs(original);
        }

#if DEBUG
        await DebugAssertionChildProbe.VerifyAsync(
            DebugAssertionChildProbe.MalformedReflectionMode,
            "Inner exception of TargetInvocationException is null.");
#else
        await VerifyMalformedReflectionResultAsync(reportReady: false);
#endif
    }

    private async Task VerifyMalformedReflectionResultAsync(bool reportReady)
    {
        using var provider = new DirectInvokerProvider(_methodInfo, (_, _) => throw new TargetInvocationException(null));
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);
        if (reportReady)
        {
            Console.WriteLine(DebugAssertionChildProbe.ReadyMarker);
        }

        TestResult result = await _testMethodInfo.InvokeAsync(null);
        result.Outcome.Should().Be(UnitTestOutcome.Error);
        result.ExceptionMessage.Should().Be(string.Format(
            CultureInfo.CurrentCulture, Resource.UTA_FailedToGetTestMethodException, typeof(DummyTestClass).FullName, nameof(DummyTestClass.DummyTestMethod)));
    }

    internal static async Task RunMalformedReflectionProbeAsync()
    {
        using var fixture = new TestMethodInfoTests();
        await fixture.VerifyMalformedReflectionResultAsync(reportReady: true);
    }

    public async Task WrongThreadFailureAddsTheActionableUiDiagnostic()
    {
        var original = new System.Runtime.InteropServices.COMException("wrong apartment", -2147417842);
        using var provider = new DirectInvokerProvider(_methodInfo, (_, _) => throw original);
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(0);

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Failed);
        result.TestFailureException.Should().BeOfType<TestFailedException>().Which.InnerException.Should().BeSameAs(original);
        result.ExceptionMessage.Should().Contain("wrong apartment")
            .And.EndWith(string.Format(CultureInfo.CurrentCulture, Resource.UTA_WrongThread, string.Empty));
    }

    public async Task CooperativeTimeoutPreservesSuccessAndCancellationWithoutElapsedTime()
    {
        int calls = 0;
        using var provider = new DirectInvokerProvider(_methodInfo, (_, _) =>
        {
            _testContextImplementation.CancellationToken.ThrowIfCancellationRequested();
            calls++;
            return Task.CompletedTask;
        });
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeoutAttribute(new TimeoutAttribute(int.MaxValue) { CooperativeCancellation = true });
        TestResult passed = await _testMethodInfo.InvokeAsync(null);
        _testContextImplementation.CancellationTokenSource.Cancel();

        TestResult canceled = await _testMethodInfo.InvokeAsync(null);

        passed.Outcome.Should().Be(UnitTestOutcome.Passed);
        canceled.Outcome.Should().Be(UnitTestOutcome.Timeout);
        canceled.ExceptionMessage.Should().Be(string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Cancelled, nameof(DummyTestClass.DummyTestMethod)));
        calls.Should().Be(1);
    }

    public async Task CompletedThreadOperationPreservesTheOriginalInfrastructureFailure()
    {
        using var provider = new DirectInvokerProvider(_methodInfo, (_, _) => Task.CompletedTask);
        var original = new InvalidOperationException("outcome observer failed");
        var context = new Mock<ITestContext>();
        context.SetupGet(value => value.Context).Returns(_testContextImplementation);
        context.Setup(value => value.SetOutcome(It.IsAny<UnitTestOutcome>())).Throws(original);
        _testMethodInfo.TestContext = context.Object;
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeout(17);
        provider.Services.MockThreadOperations
            .Setup(value => value.Execute(It.IsAny<Action>(), 17, It.IsAny<CancellationToken>()))
            .Returns<Action, int, CancellationToken>((action, _, _) =>
            {
                action();
                return true;
            });
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            Func<Task> invoke = () => _testMethodInfo.InvokeAsync(null);

            (await invoke.Should().ThrowExactlyAsync<InvalidOperationException>()).Which.Should().BeSameAs(original);
            provider.Services.MockThreadOperations.Verify(value => value.Execute(It.IsAny<Action>(), 17, It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private sealed class DirectInvokerProvider : IDisposable
    {
        private readonly IPlatformServiceProvider _previous;

        internal DirectInvokerProvider(MethodInfo method, Func<object?, object?[]?, object?> invoke)
        {
            _previous = PlatformServiceProvider.Instance;
            Services = new TestablePlatformServiceProvider();
            Services.SetReflectionOperations(new Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration.SourceGeneratedReflectionOperations(
                new Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.SourceGeneration.SourceGeneratedReflectionDataProvider
                {
                    TypeMethodInvokers = new Dictionary<MethodInfo, Func<object?, object?[]?, object?>> { [method] = invoke },
                }));
            PlatformServiceProvider.Instance = Services;
        }

        internal TestablePlatformServiceProvider Services { get; }

        public void Dispose() => PlatformServiceProvider.Instance = _previous;
    }

    public async Task CooperativeInfrastructureCancellationUsesTheFailureFactory()
    {
        using var provider = new DirectInvokerProvider(_methodInfo, (_, _) => Task.CompletedTask);
        var context = new Mock<ITestContext>();
        context.SetupGet(value => value.Context).Returns(_testContextImplementation);
        context.Setup(value => value.SetOutcome(It.IsAny<UnitTestOutcome>())).Callback(() =>
        {
            _testContextImplementation.CancellationTokenSource.Cancel();
            throw new OperationCanceledException(_testContextImplementation.CancellationToken);
        });
        _testMethodInfo.TestContext = context.Object;
        _testMethodInfo.TimeoutInfo = TimeoutInfo.FromTimeoutAttribute(new TimeoutAttribute(int.MaxValue) { CooperativeCancellation = true });

        TestResult result = await _testMethodInfo.InvokeAsync(null);

        result.Outcome.Should().Be(UnitTestOutcome.Timeout);
        result.ExceptionMessage.Should().Be(string.Format(CultureInfo.CurrentCulture, Resource.Execution_Test_Cancelled, nameof(DummyTestClass.DummyTestMethod)));
        context.Verify(value => value.SetOutcome(It.IsAny<UnitTestOutcome>()), Times.Once);
    }
}
#endregion
