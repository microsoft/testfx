// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using TestFramework.ForTestingMSTest;

namespace Microsoft.VisualStudio.TestPlatform.TestFramework.UnitTests;

public partial class AssertTests : TestContainer
{
    public void IsNull_PassNull_ShouldPass()
        => Assert.IsNull(null);

    public void IsNull_PassNonNull_ShouldFail()
    {
        Action action = () => Assert.IsNull(new object());
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected value to be null.

                actual: System.Object

                Assert.IsNull(new object())
                """);
    }

    public void IsNull_StringMessage_PassNull_ShouldPass()
        => Assert.IsNull(null, "User-provided message");

    public void IsNull_StringMessage_PassNonNull_ShouldFail()
    {
        Action action = () => Assert.IsNull(new object(), "User-provided message");
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected value to be null.
                User-provided message

                actual: System.Object

                Assert.IsNull(new object())
                """);
    }

    public void IsNull_InterpolatedString_PassNull_ShouldPass()
    {
        DummyClassTrackingToStringCalls o = new();
        Assert.IsNull(null, $"User-provided message {o}");
        o.WasToStringCalled.Should().BeFalse();
    }

    public async Task IsNull_InterpolatedString_PassNonNull_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.IsNull(new object(), $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .WithMessage(
                $"""
                Assertion failed. Expected value to be null.
                User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}

                actual: System.Object

                Assert.IsNull(new object())
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void IsNotNull_WhenNonNullNullableValue_DoesNotThrowAndLearnNotNull()
    {
        object? obj = GetObj();
        Assert.IsNotNull(obj);
        _ = obj.ToString(); // No potential NRE warning
    }

    public void IsNotNull_WhenNonNullNullableValueAndMessage_DoesNotThrowAndLearnNotNull()
    {
        object? obj = GetObj();
        Assert.IsNotNull(obj, "my message");
        _ = obj.ToString(); // No potential NRE warning
    }

    public void IsNotNull_WhenNonNullNullableValueAndInterpolatedStringMessage_DoesNotThrowAndLearnNotNull()
    {
        object? obj = GetObj();
        DummyClassTrackingToStringCalls o = new();
        Assert.IsNotNull(obj, $"my message {o}");
        o.WasToStringCalled.Should().BeFalse();
        _ = obj.ToString(); // No potential NRE warning
    }

    // Keep these statement calls in async methods: returning the checked Task would introduce CS4014.
    public async Task IsNotNull_WhenPendingTasks_DoesNotAwaitAndLearnsNotNull()
    {
        TaskCompletionSource<int> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? task = GetTask();
        Task<int>? resultTask = GetResultTask();

        Assert.IsNotNull(task);
        Assert.IsNotNull(resultTask);
        task.IsCompleted.Should().BeFalse();
        resultTask.IsCompleted.Should().BeFalse();

        completion.SetResult(42);
        await task;
        (await resultTask).Should().Be(42);

        Task? GetTask() => completion.Task;

        Task<int>? GetResultTask() => completion.Task;
    }

    public async Task IsNotNull_WhenPendingTasksAndMessage_DoesNotAwaitAndLearnsNotNull()
    {
        TaskCompletionSource<int> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? task = GetTask();
        Task<int>? resultTask = GetResultTask();

        Assert.IsNotNull(task, "pending task");
        Assert.IsNotNull(resultTask, "pending task");
        task.IsCompleted.Should().BeFalse();
        resultTask.IsCompleted.Should().BeFalse();

        completion.SetResult(42);
        await task;
        (await resultTask).Should().Be(42);

        Task? GetTask() => completion.Task;

        Task<int>? GetResultTask() => completion.Task;
    }

    public async Task IsNotNull_WhenPendingTasksAndInterpolatedStringMessage_DoesNotAwaitAndLearnsNotNull()
    {
        TaskCompletionSource<int> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? task = GetTask();
        Task<int>? resultTask = GetResultTask();
        DummyClassTrackingToStringCalls message = new();

        Assert.IsNotNull(task, $"pending task {message}");
        Assert.IsNotNull(resultTask, $"pending task {message}");
        task.IsCompleted.Should().BeFalse();
        resultTask.IsCompleted.Should().BeFalse();
        message.WasToStringCalled.Should().BeFalse();

        completion.SetResult(42);
        await task;
        (await resultTask).Should().Be(42);

        Task? GetTask() => completion.Task;

        Task<int>? GetResultTask() => completion.Task;
    }

    public void IsNotNull_PassNull_ShouldFail()
    {
        Action action = () => Assert.IsNotNull(null);
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected value to not be null.

                actual: null

                Assert.IsNotNull(null)
                """);
    }

    public void IsNotNull_StringMessage_PassNonNull_ShouldFail()
    {
        Action action = () => Assert.IsNotNull(null, "User-provided message");
        action.Should().Throw<Exception>()
            .WithMessage(
                """
                Assertion failed. Expected value to not be null.
                User-provided message

                actual: null

                Assert.IsNotNull(null)
                """);
    }

    public async Task IsNotNull_InterpolatedString_PassNonNull_ShouldFail()
    {
        DummyClassTrackingToStringCalls o = new();
        DateTime dateTime = DateTime.Now;
        Func<Task> action = async () => Assert.IsNotNull(null, $"User-provided message. {o}, {o,35}, {await GetHelloStringAsync()}, {new DummyIFormattable()}, {dateTime:tt}, {dateTime,5:tt}");
        (await action.Should().ThrowAsync<Exception>())
            .WithMessage(
                $"""
                Assertion failed. Expected value to not be null.
                User-provided message. DummyClassTrackingToStringCalls,     DummyClassTrackingToStringCalls, Hello, DummyIFormattable.ToString(), {string.Format(null, "{0:tt}", dateTime)}, {string.Format(null, "{0,5:tt}", dateTime)}

                actual: null

                Assert.IsNotNull(null)
                """);
        o.WasToStringCalled.Should().BeTrue();
    }

    public void IsNull_HoleOnlyInterpolatedString_ReportsExpectedAndActualText()
    {
        string note = "note";
        Action action = () => Assert.IsNull(new object(), $"{note}");

        AssertFailedException ex = action.Should().ThrowExactly<AssertFailedException>().Which;
        ex.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected value to be null.
            note

            actual: System.Object

            Assert.IsNull(new object())
            """.Replace("\r\n", "\n"));
        ex.ExpectedText.Should().Be("null");
        ex.ActualText.Should().Be("System.Object");
    }

    public void IsNotNull_HoleOnlyInterpolatedString_ReportsExpectedAndActualText()
    {
        string note = "note";
        Action action = () => Assert.IsNotNull(null, $"{note}");

        AssertFailedException ex = action.Should().ThrowExactly<AssertFailedException>().Which;
        ex.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected value to not be null.
            note

            actual: null

            Assert.IsNotNull(null)
            """.Replace("\r\n", "\n"));
        ex.ExpectedText.Should().Be("not null");
        ex.ActualText.Should().Be("null");
    }

    public void IsNotNull_InterpolatedString_WithMultilineExpression_UsesValuePlaceholder()
    {
        string note = "note";
        Action action = () => Assert.IsNotNull(null, $"{note}", "a\nb");

        action.Should().ThrowExactly<AssertFailedException>().Which.Message.Replace("\r\n", "\n").Should().Be(
            """
            Assertion failed. Expected value to not be null.
            note

            actual: null

            Assert.IsNotNull(<value>)
            """.Replace("\r\n", "\n"));
    }
}
