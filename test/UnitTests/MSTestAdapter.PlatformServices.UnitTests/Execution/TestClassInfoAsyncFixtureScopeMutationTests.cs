// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using AwesomeAssertions;

using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;
using Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.ObjectModel;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices.Interface;
using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.UnitTests.TestableImplementations;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Moq;

using MSTestAdapter.PlatformServices.UnitTests.Helpers;

using TestFramework.ForTestingMSTest;

namespace MSTestAdapter.PlatformServices.UnitTests.Execution;

public sealed class TestClassInfoAsyncFixtureScopeMutationTests : TestContainer
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public async Task ClassCleanupCompletionHook_DoesNotResumeOnTheCapturedSynchronizationContext()
    {
        using var harness = new CleanupHarness();
        var probe = new ContinuationProbe();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        int hookInvocations = 0;
        Func<Task>? previousHook = CleanupFixture.CompletedHook.Value;
        CleanupFixture.CompletedHook.Value = () =>
        {
            Interlocked.Increment(ref hookInvocations);
            return gate.Task;
        };
        Task<TestFailedException?>? cleanup = null;

        try
        {
            cleanup = probe.Run(() => harness.Class.ExecuteClassCleanupAsync(harness.CreateContext()));
            cleanup.IsCompleted.Should().BeFalse("the completed fixture hook must be pending");
            Volatile.Read(ref hookInvocations).Should().Be(1);

            gate.SetResult(true);
            await WaitFor(cleanup);

            cleanup.Result.Should().BeNull();
            probe.PostCount.Should().Be(0, "class cleanup must not capture the caller's synchronization context while awaiting its completed fixture hook");
        }
        finally
        {
            gate.TrySetResult(true);
            CleanupFixture.CompletedHook.Value = previousHook;
            if (cleanup is not null)
            {
                await WaitFor(cleanup);
            }
        }
    }

    private static MethodInfo Method(string name) => typeof(CleanupFixture).GetMethod(name)!;

    private static async Task WaitFor(Task task)
    {
        Task completed = await Task.WhenAny(task, Task.Delay(Timeout));
        completed.Should().BeSameAs(task, "the asynchronous fixture hook did not complete");
        await task;
    }

    private sealed class CleanupHarness : IDisposable
    {
        private readonly IPlatformServiceProvider _previous;

        internal CleanupHarness()
        {
            _previous = PlatformServiceProvider.Instance;
            var services = new TestablePlatformServiceProvider();
            services.SetReflectionOperations(new ReflectionOperations());
            PlatformServiceProvider.Instance = services;

            var assembly = new TestAssemblyInfo(typeof(CleanupFixture).Assembly);
            assembly.FixtureScopeStartingHooks.Clear();
            assembly.FixtureScopeCompletedHooks.Add(Method(nameof(CleanupFixture.CompletedHookAsync)));
            Class = new TestClassInfo(
                typeof(CleanupFixture),
                typeof(CleanupFixture).GetConstructor(Type.EmptyTypes),
                true,
                new TestClassAttribute(),
                assembly)
            {
                ClassCleanupMethod = Method(nameof(CleanupFixture.ClassCleanup)),
                IsClassInitializeExecuted = true,
            };
        }

        internal TestClassInfo Class { get; }

        internal TestContextImplementation CreateContext()
            => new(null, typeof(CleanupFixture).FullName, new Dictionary<string, object?>(), Mock.Of<IAdapterMessageLogger>(), null);

        public void Dispose()
        {
            MSTestSettings.Reset();
            PlatformServiceProvider.Instance = _previous;
        }
    }

    public sealed class CleanupFixture
    {
        internal static readonly AsyncLocal<Func<Task>?> CompletedHook = new();

        public static void ClassCleanup(TestContext _)
        {
        }

        public static Task CompletedHookAsync(FixtureScopeContext _) => CompletedHook.Value?.Invoke() ?? Task.CompletedTask;
    }
}
