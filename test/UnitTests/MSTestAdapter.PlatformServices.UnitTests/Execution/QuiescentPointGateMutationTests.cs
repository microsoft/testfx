// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.Runtime.ExceptionServices;

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using MSTestAdapter.PlatformServices.UnitTests.Helpers;

using TestFramework.ForTestingMSTest;

using static Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution.QuiescentPointGateTests;

namespace Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.Execution;

public sealed class QuiescentPointGateMutationTests : TestContainer
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    private readonly Mock<IAdapterMessageLogger> _logger = new();

    public void CreateReturnsNoGateWhenTheAssemblyDeclaresNoQuiescentPoints()
    {
        var assemblyInfo = new TestAssemblyInfo(typeof(QuiescentPointGateMutationTests).Assembly);

        var gate = QuiescentPointGate.Create(assemblyInfo, new Dictionary<string, object?>(), _logger.Object);

        gate.Should().BeNull();
    }

    public void CreateReturnsAGateWhenTheAssemblyDeclaresQuiescentPoints()
    {
        var assemblyInfo = new TestAssemblyInfo(typeof(QuiescentPointGateMutationTests).Assembly);
        assemblyInfo.QuiescentPoints.Add((typeof(CallbackRecorder).GetMethod(nameof(CallbackRecorder.Callback))!, 1));

        var gate = QuiescentPointGate.Create(assemblyInfo, new Dictionary<string, object?>(), _logger.Object);

        gate.Should().NotBeNull();
    }

    public async Task TryEnterTestWaitsForTheRunningCallbackWithoutCapturingTheCallingContext()
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CallbackRecorder? previousRecorder = CallbackRecorder.Current.Value;
        var recorder = new CallbackRecorder { CallbackCompletion = completion.Task };
        var gate = new QuiescentPointGate(
            [(typeof(CallbackRecorder).GetMethod(nameof(CallbackRecorder.PendingCallback))!, 1)],
            () => new Mock<TestContext>().Object);
        var probe = new ContinuationProbe();
        Task? exit = null;
        Task<string?>? admission = null;
        string? admissionResult = null;
        bool waitedForCallback = false;
        ExceptionDispatchInfo? failure = null;

        try
        {
            CallbackRecorder.Current.Value = recorder;
            await gate.EnterAsync();
            exit = gate.ExitAsync(_logger.Object);
            admission = probe.Run(gate.TryEnterTestAsync);
            waitedForCallback = !admission.IsCompleted;
        }
        catch (Exception ex)
        {
            failure = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            completion.TrySetResult(true);
        }

        if (exit is not null)
        {
            try
            {
                await WaitAsync(exit);
            }
            catch (Exception ex)
            {
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        if (admission is not null)
        {
            try
            {
                admissionResult = await WaitAsync(admission);
            }
            catch (Exception ex)
            {
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        if (admission?.Status == TaskStatus.RanToCompletion && admissionResult is null)
        {
            try
            {
                await WaitAsync(gate.ExitAsync(_logger.Object));
            }
            catch (Exception ex)
            {
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        CallbackRecorder.Current.Value = previousRecorder;
        failure?.Throw();

        waitedForCallback.Should().BeTrue();
        admissionResult.Should().BeNull();
        probe.PostCount.Should().Be(0);
        gate.CompletedTests.Should().Be(2);
    }

    public async Task EnterWaitsForTheRunningCallbackWithoutCapturingTheCallingContext()
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CallbackRecorder? previousRecorder = CallbackRecorder.Current.Value;
        var recorder = new CallbackRecorder { CallbackCompletion = completion.Task };
        var gate = new QuiescentPointGate(
            [(typeof(CallbackRecorder).GetMethod(nameof(CallbackRecorder.PendingCallback))!, 1)],
            () => new Mock<TestContext>().Object);
        var probe = new ContinuationProbe();
        Task? exit = null;
        Task? admission = null;
        bool waitedForCallback = false;
        ExceptionDispatchInfo? failure = null;

        try
        {
            CallbackRecorder.Current.Value = recorder;
            await gate.EnterAsync();
            exit = gate.ExitAsync(_logger.Object);
            admission = probe.Run(gate.EnterAsync);
            waitedForCallback = !admission.IsCompleted;
        }
        catch (Exception ex)
        {
            failure = ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            completion.TrySetResult(true);
        }

        if (exit is not null)
        {
            try
            {
                await WaitAsync(exit);
            }
            catch (Exception ex)
            {
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        if (admission is not null)
        {
            try
            {
                await WaitAsync(admission);
            }
            catch (Exception ex)
            {
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        if (admission?.Status == TaskStatus.RanToCompletion)
        {
            try
            {
                await WaitAsync(gate.ExitAsync(_logger.Object));
            }
            catch (Exception ex)
            {
                failure ??= ExceptionDispatchInfo.Capture(ex);
            }
        }

        CallbackRecorder.Current.Value = previousRecorder;
        failure?.Throw();

        waitedForCallback.Should().BeTrue();
        probe.PostCount.Should().Be(0);
        gate.CompletedTests.Should().Be(2);
    }

    public async Task FailingCallbackWarningNamesTheCallbackDeclaringType()
    {
        CallbackRecorder? previousRecorder = CallbackRecorder.Current.Value;
        CallbackRecorder.Current.Value = new CallbackRecorder { Exception = new InvalidOperationException("boom") };
        try
        {
            var gate = new QuiescentPointGate(
                [(typeof(CallbackRecorder).GetMethod(nameof(CallbackRecorder.Callback))!, 1)],
                () => new Mock<TestContext>().Object);
            var messages = new List<string>();
            _logger.Setup(l => l.SendMessage(MessageLevel.Warning, It.IsAny<string>())).Callback<MessageLevel, string>((_, m) => messages.Add(m));

            await gate.EnterAsync();
            await gate.ExitAsync(_logger.Object);

            // The nested type's full name uses '+', which never appears in the exception's stack trace.
            messages.Should().ContainSingle().Which.Should().Contain($"{typeof(CallbackRecorder).FullName}.{nameof(CallbackRecorder.Callback)}");
        }
        finally
        {
            CallbackRecorder.Current.Value = previousRecorder;
        }
    }

    private static async Task WaitAsync(Task task)
    {
        Task completed = await Task.WhenAny(task, Task.Delay(WaitTimeout));
        completed.Should().BeSameAs(task, "the awaited operation timed out");
        await task;
    }

    private static async Task<T> WaitAsync<T>(Task<T> task)
    {
        await WaitAsync((Task)task);
        return await task;
    }
}
