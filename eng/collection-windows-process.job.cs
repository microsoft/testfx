// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

#nullable enable

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

using Microsoft.Win32.SafeHandles;

namespace TestFx.Collection;

public sealed partial class WindowsCollectionProcess
{
    public void StopTree(int milliseconds)
    {
        Stopwatch timer = Stopwatch.StartNew();
        Check(QueryInformationJobObject(_job, 1, out JobAccounting accounting, (uint)Marshal.SizeOf<JobAccounting>(), IntPtr.Zero), nameof(QueryInformationJobObject));
        uint observedProcesses = accounting.Processes;
        using SafeFileHandleCollection members = new();
        CaptureMembers(accounting.ActiveProcesses, members);
        Check(TerminateJobObject(_job, uint.MaxValue), nameof(TerminateJobObject));
        foreach (SafeFileHandle member in members)
        {
            uint remaining = (uint)Math.Max(0, milliseconds - timer.ElapsedMilliseconds);
            // Wait on the verified job member's handle rather than reopening it by PID.
            bool addedRef = false;
            try
            {
                member.DangerousAddRef(ref addedRef);
                using EventWaitHandle processWaitHandle = new(false, EventResetMode.AutoReset);
                // Replacing SafeWaitHandle does not close the event's original handle.
                processWaitHandle.SafeWaitHandle.Dispose();
                processWaitHandle.SafeWaitHandle = new SafeWaitHandle(member.DangerousGetHandle(), ownsHandle: false);
                if (!processWaitHandle.WaitOne(TimeSpan.FromMilliseconds(remaining)))
                {
                    throw new TimeoutException("An owned collection process did not finish terminating.");
                }
            }
            catch (ObjectDisposedException)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Waiting for an owned collection process failed.");
            }
            finally
            {
                if (addedRef)
                {
                    member.DangerousRelease();
                }
            }
        }

        Check(QueryInformationJobObject(_job, 1, out accounting, (uint)Marshal.SizeOf<JobAccounting>(), IntPtr.Zero), nameof(QueryInformationJobObject));
        if (accounting.Processes != observedProcesses || accounting.ActiveProcesses != 0 ||
            !WaitForExit((int)Math.Max(0, milliseconds - timer.ElapsedMilliseconds)))
        {
            throw new InvalidOperationException("Collection job termination could not confirm every owned process.");
        }
    }

    private void CaptureMembers(uint activeProcesses, SafeFileHandleCollection members)
    {
        int length = checked(8 + IntPtr.Size * (int)Math.Max(activeProcesses, 1));
        IntPtr buffer = IntPtr.Zero;
        try
        {
            while (true)
            {
                buffer = Marshal.AllocHGlobal(length);
                if (QueryJobProcessIds(_job, 3, buffer, (uint)length, IntPtr.Zero) != 0)
                {
                    break;
                }
                int error = Marshal.GetLastWin32Error();
                Marshal.FreeHGlobal(buffer);
                buffer = IntPtr.Zero;
                if (error != 234)
                {
                    throw new Win32Exception(error, "Reading collection job members failed.");
                }
                length = checked(length * 2);
            }

            int count = Marshal.ReadInt32(buffer, 4);
            for (int index = 0; index < count; index++)
            {
                uint id = checked((uint)Marshal.ReadIntPtr(buffer, 8 + index * IntPtr.Size).ToInt64());
                if (id == Id)
                {
                    continue;
                }
                SafeFileHandle? member = OpenProcess(0x00101000, 0, id);
                if (member.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    member.Dispose();
                    if (error == 87)
                    {
                        continue;
                    }
                    throw new Win32Exception(error, "Opening an owned collection process failed.");
                }
                try
                {
                    Check(IsProcessInJob(member, _job, out int belongs), nameof(IsProcessInJob));
                    if (belongs != 0)
                    {
                        members.Add(member);
                        // StopTree now owns the handle, including if a later capture fails.
                        member = null;
                    }
                }
                finally
                {
                    member?.Dispose();
                }
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private sealed class SafeFileHandleCollection : List<SafeFileHandle>, IDisposable
    {
        public void Dispose()
        {
            foreach (SafeFileHandle member in this)
            {
                member.Dispose();
            }
        }
    }

}
