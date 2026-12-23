// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#pragma warning disable SA1121 // Keep IntPtr for older target frameworks sharing this file.

using System.ComponentModel;
using System.IO.Pipes;

using Microsoft.Win32.SafeHandles;

namespace Microsoft.Testing.Platform.IPC;

/// <summary>
/// Current-user-only protection for runtimes where <c>PipeOptions.CurrentUserOnly</c> is not available.
/// </summary>
/// <remarks>
/// The <c>netstandard2.0</c> build cannot reference <c>PipeOptions.CurrentUserOnly</c>. That build is loaded by
/// .NET Framework processes (for example the test host, or the MSBuild task inside <c>MSBuild.exe</c>), and by
/// .NET runtimes older than the ones this assembly targets directly. Without the option, a .NET Framework pipe
/// server gets the default named-pipe DACL, which grants read access to <c>Everyone</c> and
/// <c>ANONYMOUS LOGON</c> and full control to <c>BUILTIN\Administrators</c> and <c>SYSTEM</c>, and the client
/// connects to whoever created the pipe. The helpers here restore the same guarantees:
/// <list type="bullet">
///   <item>
///     On .NET (Core) runtimes the option value is passed as-is: the runtime understands it even though the
///     <c>netstandard2.0</c> reference assembly does not declare it.
///   </item>
///   <item>
///     On .NET Framework on Windows, the server is created with the same owner-only descriptor that
///     <c>PipeOptions.CurrentUserOnly</c> produces, and the client verifies that the pipe it connected to is
///     owned by its own token owner, exactly like the .NET client-side validation.
///   </item>
/// </list>
/// </remarks>
internal static partial class NamedPipeServerSecurity
{
    private const int SeKernelObject = 6;
    private const uint OwnerSecurityInformation = 0x00000001;

    /// <summary>
    /// The value of <c>PipeOptions.CurrentUserOnly</c>, which is not declared in the <c>netstandard2.0</c>
    /// reference assembly.
    /// </summary>
    internal const PipeOptions CurrentUserOnlyPipeOption = (PipeOptions)0x20000000;

    /// <summary>
    /// Gets a value indicating whether the running <c>System.IO.Pipes</c> implementation honors
    /// <see cref="CurrentUserOnlyPipeOption"/>. .NET Framework rejects unknown <see cref="PipeOptions"/> values,
    /// so the option must only be passed when the runtime declares it.
    /// </summary>
    internal static bool RuntimeSupportsCurrentUserOnly { get; } =
#if NET
        // Stryker disable once Boolean: On net10/Linux this only feeds RequiresManualCurrentUserOnlyEnforcement, which is false because IsSupported is Windows-only.
        true;
#else
        Enum.IsDefined(typeof(PipeOptions), CurrentUserOnlyPipeOption);
#endif

    /// <summary>
    /// Gets a value indicating whether MTP itself must enforce current-user-only access, because the runtime
    /// cannot. This is the case for .NET Framework on Windows.
    /// </summary>
    [SupportedOSPlatformGuard("windows")]
    internal static bool RequiresManualCurrentUserOnlyEnforcement
        =>
            // Stryker disable once all: On net10/Linux, the runtime supports CurrentUserOnly while this Windows-only predicate is false.
            !RuntimeSupportsCurrentUserOnly && IsSupported;

#if !NET
    /// <summary>
    /// Gets the <see cref="PipeOptions"/> bits that request current-user-only access from the runtime, or
    /// <see cref="PipeOptions.None"/> when the runtime does not support them.
    /// </summary>
    internal static PipeOptions CurrentUserOnlyPipeOptionIfSupported
        => RuntimeSupportsCurrentUserOnly ? CurrentUserOnlyPipeOption : PipeOptions.None;
#endif

    /// <summary>
    /// Creates a named pipe server stream whose security descriptor matches what <c>PipeOptions.CurrentUserOnly</c>
    /// produces on .NET: the current token owner is the owner and the only identity granted access.
    /// </summary>
    /// <param name="pipeName">The pipe name, without the <c>\\.\pipe\</c> prefix.</param>
    /// <param name="maxNumberOfServerInstances">The maximum number of concurrent server instances.</param>
    /// <returns>An asynchronous, not-yet-connected server stream.</returns>
    /// <exception cref="IOException">The pipe could not be created, for example because all instances are busy.</exception>
    // Stryker disable once all: Owner-only pipe creation calls native Windows APIs; the scheduled run is Linux-only.
    [SupportedOSPlatform("windows")]
    internal static NamedPipeServerStream CreateCurrentUserOnlyServerStream(string pipeName, int maxNumberOfServerInstances)
    {
        string securityDescriptor = BuildSecurityDescriptor(GetCurrentProcessOwnerSid(), []);
        try
        {
            return CreateServerStreamCore($@"\\.\pipe\{pipeName}", maxNumberOfServerInstances, securityDescriptor);
        }
        catch (Win32Exception ex)
        {
            // Keep the contract of the NamedPipeServerStream constructor this replaces, which reports
            // creation failures (such as a pipe that is already in use) as IOException with the system message.
            string message = new Win32Exception(ex.NativeErrorCode).Message;
            throw new IOException(message.EndsWith(".", StringComparison.Ordinal) ? message : message + ".", ex);
        }
    }

    /// <summary>
    /// Throws <see cref="UnauthorizedAccessException"/> when the connected pipe was not created by the current
    /// token owner. This mirrors the client-side validation .NET performs for <c>PipeOptions.CurrentUserOnly</c>.
    /// </summary>
    /// <param name="pipeHandle">The handle of the connected client pipe.</param>
    /// <param name="pipeName">The pipe name, used in the error message.</param>
    [SupportedOSPlatform("windows")]
    internal static void EnsurePipeIsOwnedByCurrentUser(SafePipeHandle pipeHandle, string pipeName)
        => EnsurePipeIsOwnedBy(pipeHandle, pipeName, GetCurrentProcessOwnerSid());

    // Stryker disable once all: Owner verification reads a native Windows pipe handle; the scheduled run is Linux-only.
    [SupportedOSPlatform("windows")]
    internal static void EnsurePipeIsOwnedBy(SafeHandle pipeHandle, string pipeName, string expectedOwnerSid)
    {
        string pipeOwnerSid = GetPipeOwnerSid(pipeHandle);
        if (!string.Equals(pipeOwnerSid, expectedOwnerSid, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException(
                $"Could not connect to the pipe '{pipeName}' because it was not created by the current user.");
        }
    }

    // Stryker disable once all: Reading a pipe security descriptor requires Windows GetSecurityInfo; the scheduled run is Linux-only.
    [SupportedOSPlatform("windows")]
    internal static string GetPipeOwnerSid(SafeHandle pipeHandle)
    {
        uint error = GetSecurityInfo(
            pipeHandle,
            SeKernelObject,
            OwnerSecurityInformation,
            out IntPtr ownerSid,
            out _,
            out _,
            out _,
            out SafeLocalAllocHandle securityDescriptor);

        if (error != 0)
        {
            throw new Win32Exception((int)error, "Failed to read the owner of the named pipe.");
        }

        using (securityDescriptor)
        {
            // The owner SID points into the security descriptor, so convert it before the descriptor is freed.
            return ConvertSidToString(ownerSid);
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll")]
    private static extern uint GetSecurityInfo(
        SafeHandle handle,
        int objectType,
        uint securityInfo,
        out IntPtr owner,
        out IntPtr group,
        out IntPtr dacl,
        out IntPtr sacl,
        out SafeLocalAllocHandle securityDescriptor);
}
