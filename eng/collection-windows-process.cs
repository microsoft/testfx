// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#nullable enable

global using System.Text;

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

using Microsoft.Testing.Platform.Helpers;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace TestFx.Collection;

public sealed partial class WindowsCollectionProcess : IDisposable
{
    private const uint JobObjectLimitKillOnJobClose = 0x2000;
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint ProcThreadAttributeHandleList = 0x20002;
    private const uint ProcThreadAttributeJobList = 0x2000D;
    private const uint StartfUseStdHandles = 0x100;
    private const uint ExtendedStartupInfoPresent = 0x00080000;
    private const uint CreateUnicodeEnvironment = 0x00000400;
    private const uint CreateNoWindow = 0x08000000;

    private readonly SafeFileHandle _process;
    private readonly SafeFileHandle _job;

    private WindowsCollectionProcess(int id, SafeFileHandle process, SafeFileHandle job, StreamReader output, StreamReader error)
    {
        Id = id;
        _process = process;
        _job = job;
        StandardOutput = output;
        StandardError = error;
    }

    public int Id { get; }

    public StreamReader StandardOutput { get; }

    public StreamReader StandardError { get; }

    public bool HasExited => WaitForExit(0);

    public int ExitCode
    {
        get
        {
            if (!HasExited)
            {
                throw new InvalidOperationException("The collection process has not exited.");
            }

            Check(GetExitCodeProcess(_process, out uint code), nameof(GetExitCodeProcess));

            return unchecked((int)code);
        }
    }

    public static WindowsCollectionProcess Start(ProcessStartInfo startInfo)
    {
        if (startInfo.UseShellExecute || !startInfo.RedirectStandardOutput || !startInfo.RedirectStandardError)
        {
            throw new ArgumentException("Collection requires direct process creation with redirected output.", nameof(startInfo));
        }

        bool x64 = IntPtr.Size == 8;
        if (Marshal.SizeOf<StartupInfoEx>() != (x64 ? 112 : 72) ||
            Marshal.SizeOf<JobLimits>() != (x64 ? 144 : 112) ||
            Marshal.SizeOf<JobAccounting>() != 48)
        {
            throw new InvalidOperationException("The Windows collection interop layout is unsupported.");
        }

        SafeFileHandle job = CreateJobObjectW(IntPtr.Zero, null);
        if (job.IsInvalid)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateJobObjectW failed.");
        }

        SafeFileHandle? outputRead = null;
        SafeFileHandle? outputWrite = null;
        SafeFileHandle? errorRead = null;
        SafeFileHandle? errorWrite = null;
        SafeFileHandle? process = null;
        StreamReader? output = null;
        StreamReader? error = null;
        IntPtr attributes = IntPtr.Zero;
        IntPtr handles = IntPtr.Zero;
        IntPtr jobValue = IntPtr.Zero;
        IntPtr environment = IntPtr.Zero;
        bool attributesInitialized = false;
        bool transferred = false;
        try
        {
            JobLimits limits = new() { Basic = new() { LimitFlags = JobObjectLimitKillOnJobClose } };
            Check(SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits, (uint)Marshal.SizeOf<JobLimits>()), nameof(SetInformationJobObject));

            SecurityAttributes security = new() { Length = Marshal.SizeOf<SecurityAttributes>(), InheritHandle = 1 };
            using SafeFileHandle input = CreateFileW("NUL", 0x80000000, 3, ref security, 3, 0x80, IntPtr.Zero);
            if (input.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Opening collection input failed.");
            }

            Check(CreatePipe(out outputRead, out outputWrite, ref security, 0), nameof(CreatePipe));
            Check(CreatePipe(out errorRead, out errorWrite, ref security, 0), nameof(CreatePipe));
            Check(SetHandleInformation(outputRead, 1, 0), nameof(SetHandleInformation));
            Check(SetHandleInformation(errorRead, 1, 0), nameof(SetHandleInformation));

            UIntPtr size = UIntPtr.Zero;
            _ = InitializeProcThreadAttributeList(IntPtr.Zero, 2, 0, ref size);
            if (Marshal.GetLastWin32Error() != 122)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Sizing collection process attributes failed.");
            }

            attributes = Marshal.AllocHGlobal(checked((int)size.ToUInt64()));
            Check(InitializeProcThreadAttributeList(attributes, 2, 0, ref size), nameof(InitializeProcThreadAttributeList));
            attributesInitialized = true;
            handles = Marshal.AllocHGlobal(3 * IntPtr.Size);
            Marshal.WriteIntPtr(handles, 0, input.DangerousGetHandle());
            Marshal.WriteIntPtr(handles, IntPtr.Size, outputWrite.DangerousGetHandle());
            Marshal.WriteIntPtr(handles, 2 * IntPtr.Size, errorWrite.DangerousGetHandle());
            Check(UpdateProcThreadAttribute(attributes, 0, new UIntPtr(ProcThreadAttributeHandleList), handles, new UIntPtr((uint)(3 * IntPtr.Size)), IntPtr.Zero, IntPtr.Zero), nameof(UpdateProcThreadAttribute));
            jobValue = Marshal.AllocHGlobal(IntPtr.Size);
            Marshal.WriteIntPtr(jobValue, job.DangerousGetHandle());
            // Job membership is established by CreateProcess, before any child can be spawned.
            Check(UpdateProcThreadAttribute(attributes, 0, new UIntPtr(ProcThreadAttributeJobList), jobValue, new UIntPtr((uint)IntPtr.Size), IntPtr.Zero, IntPtr.Zero), nameof(UpdateProcThreadAttribute));

            StringBuilder command = new();
            command.Append('"').Append(startInfo.FileName).Append('"');
            foreach (string argument in startInfo.ArgumentList)
            {
                PasteArguments.AppendArgument(command, argument);
            }

            environment = Marshal.StringToHGlobalUni(string.Join("\0", startInfo.Environment
                .Where(entry => entry.Value is not null)
                .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                .Select(entry => entry.Key + "=" + entry.Value)) + "\0\0");
            StartupInfoEx startup = new()
            {
                Info = new()
                {
                    Size = Marshal.SizeOf<StartupInfoEx>(),
                    Flags = StartfUseStdHandles,
                    Input = input.DangerousGetHandle(),
                    Output = outputWrite.DangerousGetHandle(),
                    Error = errorWrite.DangerousGetHandle(),
                },
                Attributes = attributes,
            };
            Check(CreateProcessW(startInfo.FileName, (command.ToString() + "\0").ToCharArray(),
                IntPtr.Zero, IntPtr.Zero, 1, ExtendedStartupInfoPresent | CreateUnicodeEnvironment | CreateNoWindow, environment, startInfo.WorkingDirectory,
                ref startup, out ProcessInformation info), nameof(CreateProcessW));
            process = new SafeFileHandle(info.Process, true);
            using SafeFileHandle thread = new(info.Thread, true);
            output = new(new FileStream(outputRead, FileAccess.Read), startInfo.StandardOutputEncoding ?? Console.OutputEncoding);
            error = new(new FileStream(errorRead, FileAccess.Read), startInfo.StandardErrorEncoding ?? Console.OutputEncoding);
            WindowsCollectionProcess result = new(checked((int)info.Id), process, job, output, error);
            transferred = true;

            return result;
        }
        finally
        {
            if (attributesInitialized)
            {
                DeleteProcThreadAttributeList(attributes);
            }
            Marshal.FreeHGlobal(attributes);
            Marshal.FreeHGlobal(handles);
            Marshal.FreeHGlobal(jobValue);
            Marshal.FreeHGlobal(environment);
            outputWrite?.Dispose();
            errorWrite?.Dispose();
            if (!transferred)
            {
                job.Dispose();
                output?.Dispose();
                error?.Dispose();
                outputRead?.Dispose();
                errorRead?.Dispose();
                process?.Dispose();
            }
        }
    }

    public bool WaitForExit(int milliseconds)
    {
        if (milliseconds < -1)
        {
            throw new ArgumentOutOfRangeException(nameof(milliseconds));
        }

        uint result = WaitForSingleObject(_process, unchecked((uint)milliseconds));
        if (result != 0 && result != 258)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Waiting for the collection process failed.");
        }

        return result == 0;
    }

    public void WaitForExit() => WaitForExit(-1);

    public void Dispose()
    {
        _job.Dispose();
        try
        {
            StandardOutput.Dispose();
        }
        finally
        {
            try
            {
                StandardError.Dispose();
            }
            finally
            {
                _process.Dispose();
            }
        }
    }

    private static void Check(int result, string operation)
    {
        if (result == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), operation + " failed.");
        }
    }

}
