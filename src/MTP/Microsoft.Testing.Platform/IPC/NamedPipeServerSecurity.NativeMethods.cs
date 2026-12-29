// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#pragma warning disable SA1121 // Keep IntPtr for older target frameworks sharing this file.

using Microsoft.Win32.SafeHandles;

namespace Microsoft.Testing.Platform.IPC;

internal static partial class NamedPipeServerSecurity
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr SecurityDescriptor;
        public int InheritHandle;
    }

    private sealed class SafeLocalAllocHandle : CriticalHandleZeroOrMinusOneIsInvalid
    {
        private SafeLocalAllocHandle()
        {
        }

        public IntPtr Value => handle;

        // Stryker disable once Block: This handle only owns Windows security descriptors and is unreachable on the scheduled Linux run.
        protected override bool ReleaseHandle()
            => LocalFree(handle).Equals(IntPtr.Zero);
    }

    private sealed class SafeTokenHandle : CriticalHandleZeroOrMinusOneIsInvalid
    {
        private SafeTokenHandle()
        {
        }

        public IntPtr Value => handle;

        // Stryker disable once Block: This handle only owns Windows process tokens and is unreachable on the scheduled Linux run.
        protected override bool ReleaseHandle()
            => CloseHandle(handle);
    }

    private sealed class SafeHGlobalHandle : CriticalHandleZeroOrMinusOneIsInvalid
    {
        // Only the Windows process-token query allocates this buffer; the scheduled run is Linux-only.
        private SafeHGlobalHandle(int byteCount)
        // Stryker disable once Block: Only the Windows process-token query allocates this buffer; the scheduled run is Linux-only.
        {
            // Stryker disable once Statement: Only the Windows process-token query allocates this buffer; the scheduled run is Linux-only.
            SetHandle(Marshal.AllocHGlobal(byteCount));
        }

        public IntPtr Value => handle;

        public static SafeHGlobalHandle Allocate(int byteCount)
            => new(byteCount);

        // Only the Windows process-token query owns this buffer; the scheduled run is Linux-only.
        protected override bool ReleaseHandle()
        // Stryker disable once Block: Only the Windows process-token query owns this buffer; the scheduled run is Linux-only.
        {
            // Stryker disable once Statement: Only the Windows process-token query owns this buffer; the scheduled run is Linux-only.
            Marshal.FreeHGlobal(handle);
            // Stryker disable once Boolean: Only the Windows process-token query owns this buffer; the scheduled run is Linux-only.
            return true;
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(
        string stringSecurityDescriptor,
        uint stringSecurityDescriptorRevision,
        out SafeLocalAllocHandle securityDescriptor,
        IntPtr securityDescriptorSize);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", EntryPoint = "ConvertSidToStringSidW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertSidToStringSid(IntPtr sid, out SafeLocalAllocHandle stringSid);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", EntryPoint = "ConvertStringSidToSidW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSidToSid(string stringSid, out SafeLocalAllocHandle sid);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetAppContainerNamedObjectPath(
        IntPtr token,
        IntPtr appContainerSid,
        uint objectPathLength,
        StringBuilder? objectPath,
        out uint returnLength);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out SafeTokenHandle tokenHandle);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        IntPtr tokenInformation,
        int tokenInformationLength,
        out int returnLength);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipe(
        string name,
        uint openMode,
        uint pipeMode,
        uint maxInstances,
        uint nOutBufferSize,
        uint nInBufferSize,
        uint nDefaultTimeOut,
        ref SecurityAttributes securityAttributes);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

#if !NETCOREAPP
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", EntryPoint = "GetCurrentProcessId")]
    private static extern uint GetCurrentProcessIdNative();
#endif

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr memory);
}
