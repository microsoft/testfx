// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if WINDOWS_UWP

namespace Microsoft.VisualStudio.TestTools.UnitTesting.AppContainer;

/// <summary>
/// Execute test code in UI thread for Windows store apps.
/// </summary>
public sealed class UITestMethodAttribute : TestMethodAttribute
{
    private readonly Func<Func<Task>, Task> _runOnUiThread;

    /// <summary>
    /// Initializes a new instance of the <see cref="UITestMethodAttribute"/> class.
    /// </summary>
    public UITestMethodAttribute([CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
        : base(callerFilePath, callerLineNumber)
    {
        _runOnUiThread = DispatchOnUiThreadAsync;
    }

    internal UITestMethodAttribute(Func<Func<Task>, Task> runOnUiThread)
        : base(string.Empty, -1)
    {
        _runOnUiThread = runOnUiThread;
    }

    /// <summary>
    /// Executes the test method on the UI Thread.
    /// </summary>
    /// <param name="testMethod">
    /// The test method.
    /// </param>
    /// <returns>
    /// An array of <see cref="TestResult"/> instances.
    /// </returns>
    public override async Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
    {
        var tcs = new TaskCompletionSource<TestResult>();
#pragma warning disable VSTHRD101 // Avoid unsupported async delegates
        await _runOnUiThread(
            async () =>
            {
                try
                {
                    tcs.SetResult(await testMethod.InvokeAsync(null).ConfigureAwait(false));
                }
                catch (Exception ex)
                {
                    tcs.SetException(ex);
                }
            }).ConfigureAwait(true);
#pragma warning restore VSTHRD101 // Avoid unsupported async delegates

        return [await tcs.Task.ConfigureAwait(false)];
    }

#pragma warning disable VSTHRD101 // Avoid unsupported async delegates
#pragma warning disable CA2007 // IAsyncAction does not expose ConfigureAwait.
    // Stryker disable all : CoreApplication.MainView only exists inside a UWP app container; the packaged acceptance test exercises this adapter.
    private static async Task DispatchOnUiThreadAsync(Func<Task> callback) =>
        await Windows.ApplicationModel.Core.CoreApplication.MainView.CoreWindow.Dispatcher.RunAsync(
            Windows.UI.Core.CoreDispatcherPriority.Normal,
            async () => await callback().ConfigureAwait(true));
#pragma warning restore CA2007
#pragma warning restore VSTHRD101 // Avoid unsupported async delegates
    // Stryker restore all
}
#endif
