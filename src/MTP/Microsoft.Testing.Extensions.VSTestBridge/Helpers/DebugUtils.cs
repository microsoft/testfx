// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

namespace Microsoft.Testing.Extensions.VSTestBridge.Helpers;

internal static class DebugUtils
{
    private const string VSTestBridgeAttachDebuggerEnvVar = "TESTINGPLATFORM_VSTESTBRIDGE_ATTACH_DEBUGGER";

    // Stryker disable once Block: The method's only effect is launching the opt-in debugger.
    public static void LaunchAttachDebugger()
    {
        // Stryker disable once Equality,String,Block: These mutations only affect launching the opt-in debugger.
        if (Environment.GetEnvironmentVariable(VSTestBridgeAttachDebuggerEnvVar) == "1")
        {
            // Stryker disable once Statement: Automated tests cannot safely launch an interactive debugger.
            Debugger.Launch();
        }
    }
}
