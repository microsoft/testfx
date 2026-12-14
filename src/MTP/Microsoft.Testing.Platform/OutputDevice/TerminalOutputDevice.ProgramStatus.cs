// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using Microsoft.Testing.Platform.Extensions.Messages;

using Microsoft.Testing.Platform.OutputDevice.Terminal;

namespace Microsoft.Testing.Platform.OutputDevice;

#pragma warning disable TPEXP // The terminal consumes the experimental test progress message internally.
internal sealed partial class TerminalOutputDevice
{
    internal bool CanReportProgramStatus { get; private set; }

    internal bool OwnsProgramStatus { get; set; }

    internal bool CanRelayProgramStatusProgress => CanReportProgramStatus && OwnsProgramStatus;

    internal Action<TestProgressMessage>? ProgramStatusProgressReporter { get; set; }

    internal Func<TestProgressMessage, CancellationToken, Task>? TestHostControllerProgressReporter { get; set; }

    internal void ReportProgramProgress(TestProgressMessage progressMessage)
        => ProgramStatusProgressReporter?.Invoke(progressMessage);

    internal Action<string>? HotReloadProgramStatusReporter { get; set; }

    private void ConfigureProgramStatus(AnsiMode ansiMode, bool noProgress)
    {
        CanReportProgramStatus = false;
        if (noProgress || _isServerMode || _isListTestsJson)
        {
            return;
        }

        if (ansiMode == AnsiMode.ForceAnsi)
        {
            CanReportProgramStatus = true;
        }
        else if (ansiMode == AnsiMode.AnsiIfPossible && !_console.IsOutputRedirected)
        {
            (bool acceptsAnsi, _, uint? originalConsoleMode) = NativeMethods.QueryIsScreenAndTryEnableAnsiColorCodes();
            NativeMethods.RestoreConsoleMode(originalConsoleMode);
            CanReportProgramStatus = acceptsAnsi;
        }
    }
#pragma warning restore TPEXP

    internal void WriteProgramStatus(string state)
    {
        if (!OwnsProgramStatus || !CanReportProgramStatus)
        {
            return;
        }

        uint? originalConsoleMode = null;
        if (!_console.IsOutputRedirected)
        {
            (_, _, originalConsoleMode) = NativeMethods.QueryIsScreenAndTryEnableAnsiColorCodes();
        }

        try
        {
            _terminalTestReporter!.WriteProgramStatusSequence($"\u001b]7501;state={state}:app=mtp\u001b\\");
        }
        finally
        {
            NativeMethods.RestoreConsoleMode(originalConsoleMode);
        }
    }

    private void WriteHotReloadProgramStatus(string state)
    {
        if (HotReloadProgramStatusReporter is Action<string> reportStatus)
        {
            reportStatus(state);
        }
        else
        {
            WriteProgramStatus(state);
        }
    }
}
