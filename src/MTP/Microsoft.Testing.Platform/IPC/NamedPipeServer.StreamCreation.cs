// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.IO.Pipes;

namespace Microsoft.Testing.Platform.IPC;

internal sealed partial class NamedPipeServer
{
    [SupportedOSPlatformGuard("windows")]
    private static bool RequiresExplicitSecurity(IReadOnlyList<string>? authorizedSecurityIdentities)
        // Stryker disable once Equality: This predicate only selects Windows ACL setup, unavailable on the scheduled Linux run.
        => authorizedSecurityIdentities is { Count: > 0 } && NamedPipeServerSecurity.IsSupported;

    /// <summary>
    /// Creates a server stream, using explicit Windows security for sandboxed identities or when the runtime
    /// cannot enforce current-user access itself.
    /// </summary>
    private static NamedPipeServerStream CreateServerStream(string name, int maxNumberOfServerInstances, IReadOnlyList<string>? authorizedSecurityIdentities)
    {
        if (RequiresExplicitSecurity(authorizedSecurityIdentities))
        // Stryker disable once Block: This explicit ACL branch requires Windows and is unreachable on the scheduled Linux run.
        {
            // Snapshot before validating. The sequence comes from an extension, so re-enumerating it is not
            // guaranteed to yield the same values; validating one enumeration and composing the descriptor
            // from another would let a value that was never checked reach the SDDL. Everything downstream
            // works off this copy, and NamedPipeServerSecurity.BuildSecurityDescriptor re-validates at the
            // point of concatenation as well.
            string[] securityIdentities = [.. authorizedSecurityIdentities!];

            // Stryker disable once all: Explicit ACL setup is called only on Windows; portable SID validation is tested separately.
            foreach (string securityIdentity in securityIdentities)
            {
                if (!NamedPipeServerSecurity.IsAuthorizableSandboxedApplicationIdentity(securityIdentity))
                {
                    throw new ArgumentException(
                        $"'{securityIdentity ?? "<null>"}' does not identify a single sandboxed application and cannot be authorized on the test host controller pipe.",
                        nameof(authorizedSecurityIdentities));
                }
            }

            return NamedPipeServerSecurity.CreateServerStream(name, maxNumberOfServerInstances, securityIdentities);
        }

#if !NET
        // PipeOptions.CurrentUserOnly is not part of netstandard2.0. On .NET Framework the default pipe DACL
        // would let other identities on the machine connect, so apply the same owner-only descriptor manually.
        if (NamedPipeServerSecurity.RequiresManualCurrentUserOnlyEnforcement)
        {
            return NamedPipeServerSecurity.CreateCurrentUserOnlyServerStream(name, maxNumberOfServerInstances);
        }
#endif

        return new NamedPipeServerStream(name, PipeDirection.InOut, maxNumberOfServerInstances, PipeTransmissionMode.Byte, AsyncCurrentUserPipeOptions);
    }
}
