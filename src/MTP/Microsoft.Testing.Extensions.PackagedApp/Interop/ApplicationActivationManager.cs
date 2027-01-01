// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#if PACKAGEDAPP_WINRT

namespace Microsoft.Testing.Extensions.PackagedApp.Interop;

/// <summary>
/// Minimal, redistributable COM interop for the public
/// <c>IApplicationActivationManager::ActivateApplication</c> API (declared in <c>shobjidl_core.h</c>,
/// available since Windows 8). It activates a packaged app by Application User Model ID (AUMID) and
/// returns the created process id, which is exactly the primitive VSTest gets from a
/// Visual-Studio-internal deployment component — here obtained through a public OS API instead.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class ApplicationActivationManager
{
    private const uint ClsctxServer = 0x15; // CLSCTX_INPROC_SERVER | CLSCTX_LOCAL_SERVER | CLSCTX_REMOTE_SERVER
    private const uint CoinitMultithreaded = 0;
    private const int RpcEChangedMode = unchecked((int)0x80010106);

    /// <summary>
    /// Activates the packaged app identified by <paramref name="appUserModelId"/> for the generic
    /// launch contract, delivering <paramref name="arguments"/> to it as command-line arguments (a
    /// packaged full-trust desktop app receives the activation arguments as <c>argv</c>).
    /// </summary>
    /// <param name="appUserModelId">The AUMID (<c>{PackageFamilyName}!{ApplicationId}</c>).</param>
    /// <param name="arguments">The command line to deliver to the activated app, or <see langword="null"/>.</param>
    /// <returns>The process id of the activated app instance.</returns>
    public static unsafe uint ActivateApplication(string appUserModelId, string? arguments)
    {
        // Activation can run on a thread pool thread. Keep an existing STA, but balance each
        // successful CoInitializeEx call (including S_FALSE) on the calling thread.
        int initializationResult = CoInitializeEx(0, CoinitMultithreaded);
        if (initializationResult != RpcEChangedMode)
        {
            Marshal.ThrowExceptionForHR(initializationResult);
        }

        try
        {
            Guid classId = new("45BA127D-10A8-46EA-8AB7-56EA9078943C");
            Guid interfaceId = new("2E941141-7F97-4756-BA1D-9DECDE894A3D");
            // Match CoreCLR's COM activation context. Forcing the out-of-process surrogate
            // changes the launch working directory, breaking relative response files.
            Marshal.ThrowExceptionForHR(CoCreateInstance(in classId, 0, ClsctxServer, in interfaceId, out nint manager));

            // ActivateApplication is the first slot after IUnknown. Calling it directly avoids
            // built-in COM interop, which NativeAOT does not support.
            nint* vtable = *(nint**)manager;
            try
            {
                var activate = (delegate* unmanaged[Stdcall]<nint, char*, char*, uint, uint*, int>)vtable[3];
                uint processId;
                fixed (char* appUserModelIdPointer = appUserModelId, argumentsPointer = arguments)
                {
                    const uint ActivateOptionsNone = 0;
                    Marshal.ThrowExceptionForHR(activate(manager, appUserModelIdPointer, argumentsPointer, ActivateOptionsNone, &processId));
                }

                return processId;
            }
            finally
            {
                var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtable[2];
                _ = release(manager);
            }
        }
        finally
        {
            if (initializationResult >= 0)
            {
                CoUninitialize();
            }
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint coInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint instance);
}

#endif
