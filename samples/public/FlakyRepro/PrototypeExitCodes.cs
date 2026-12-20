// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace FlakyRepro;

internal static class PrototypeExitCodes
{
    // Distinct from Microsoft.Testing.Platform exit codes (0-15).
    internal const int Inconclusive = 40;
    internal const int Invalid = 41;
    internal const int Budget = 42;
    internal const int Infrastructure = 43;
}

internal sealed class BudgetExhaustedException(string message) : Exception(message);

// An order- or state-dependent divergence observed in a probe: evidence is inconclusive, not broken.
internal sealed class InconclusiveException(string message) : Exception(message);
