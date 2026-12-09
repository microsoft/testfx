// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Platform.OutputDevice.Terminal;

internal sealed partial class TerminalTestReporter
{
    internal void WriteProgramStatusSequence(string sequence)
        => _terminalWithProgress.WriteProgramStatusSequence(sequence);
}

internal sealed partial class TestProgressStateAwareTerminal
{
    internal void WriteProgramStatusSequence(string sequence)
    {
        lock (_lock)
        {
            _terminal.Append(sequence);
        }
    }
}
