// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.VisualStudio.TestPlatform.MSTestAdapter.PlatformServices;

namespace Microsoft.VisualStudio.TestPlatform.MSTest.TestAdapter.Execution;

internal sealed class ConsoleOutRouter : ConsoleRouter
{
    public ConsoleOutRouter(TextWriter originalConsoleOut, Func<TestOutputCaptureMode> modeProvider)
        : base(originalConsoleOut, modeProvider)
    {
    }

    internal ConsoleOutRouter(TextWriter originalConsoleOut, Func<TestOutputCaptureMode> modeProvider, bool deferWritesWhenOriginalConsoleIsBusy, int maxPendingWriteLength)
        : base(originalConsoleOut, modeProvider, deferWritesWhenOriginalConsoleIsBusy, maxPendingWriteLength)
    {
    }

    internal ConsoleOutRouter(TextWriter originalConsoleOut, Func<TestOutputCaptureMode> modeProvider, bool deferWritesWhenOriginalConsoleIsBusy, int maxPendingWriteLength, Action<ThreadStart> startForwarder)
        : base(originalConsoleOut, modeProvider, deferWritesWhenOriginalConsoleIsBusy, maxPendingWriteLength, startForwarder)
    {
    }

    protected override TestContextImplementation.SynchronizedStringBuilder GetTargetBuilder(TestContextImplementation testContext)
        => testContext.StandardOutputBuilder;
}
