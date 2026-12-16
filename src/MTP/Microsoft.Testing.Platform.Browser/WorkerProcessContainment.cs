// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System.ComponentModel;

using Microsoft.Testing.Platform.Browser.Resources;
using Microsoft.Win32.SafeHandles;

#if NET9_0_OR_GREATER
using TerminationLock = System.Threading.Lock;
#else
using TerminationLock = object;
#endif

namespace Microsoft.Testing.Platform.Browser;

internal abstract partial class WorkerProcessContainment : IDisposable
{
    private static readonly TimeSpan ProcessStopTimeout = TimeSpan.FromSeconds(5);

    public static WorkerProcessContainment Create()
        => OperatingSystem.IsWindows()
            ? new WindowsJobProcessContainment()
            : new UnixProcessGroupContainment();

    public static WorkerProcessContainment CreateForDisposableSupervisor()
    {
        InitializeLinuxChildSubreaper();
        return OperatingSystem.IsWindows()
            ? new WindowsJobProcessContainment()
            : new UnixProcessGroupContainment(ownsCurrentDescendants: true);
    }

    public static void InitializeWorkerProcessGroup()
    {
        InitializeLinuxChildSubreaper();
        if (!OperatingSystem.IsWindows()
            && Interop.SetProcessGroup(processId: 0, processGroupId: 0) != 0)
        {
            throw new BrowserLauncherException(
                string.Format(
                    CultureInfo.CurrentCulture,
                    ExtensionResources.WorkerProcessGroupCreationFailed,
                    Marshal.GetLastWin32Error()));
        }
    }

    private static void InitializeLinuxChildSubreaper()
    {
        if (OperatingSystem.IsLinux())
        {
            if (RuntimeInformation.ProcessArchitecture is not (Architecture.X64 or Architecture.Arm64))
            {
                throw new PlatformNotSupportedException();
            }

            using SafeFileHandle process = OpenLinuxProcess(Environment.ProcessId);
            SignalLinuxProcess(process, signal: 0);
            if (Interop.SetChildSubreaper(Interop.SetChildSubreaperOption, 1, 0, 0, 0) != 0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }
        }
    }

    public static void KillCurrentProcessGroup()
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                TerminateCurrentDescendants();
            }
            finally
            {
                _ = Interop.Kill(-Environment.ProcessId, Interop.SigKill);
            }
        }
    }

    internal static void TerminateCurrentDescendants()
    {
        if (OperatingSystem.IsLinux())
        {
            using SafeFileHandle process = OpenLinuxProcess(Environment.ProcessId);
            TerminateLinuxDescendants(process, Environment.ProcessId);
        }
    }

    private static SafeFileHandle OpenLinuxProcess(int processId)
    {
        int descriptor = Interop.OpenProcessDirectory(
            $"/proc/{processId}",
            (RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                ? Interop.OpenDirectoryArm64
                : Interop.OpenDirectoryX64)
                | Interop.OpenCloseOnExec);
        return descriptor >= 0
            ? new SafeFileHandle(descriptor, ownsHandle: true)
            : throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static void SignalLinuxProcess(SafeFileHandle process, int signal)
    {
        // /proc PID directory descriptors also identify a process for pidfd_send_signal.
        // Signals remain bound to that process even after its numeric PID is recycled.
        if (Interop.SignalProcessDescriptor(
            Interop.SignalProcessDescriptorSystemCall,
            process,
            signal,
            nint.Zero,
            0) != 0
            && Marshal.GetLastWin32Error() != Interop.NoSuchProcess)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    private static string ProcessDirectory(SafeFileHandle process)
        => $"/proc/self/fd/{process.DangerousGetHandle()}";

    private static string[]? ReadLinuxProcessStat(SafeFileHandle process)
    {
        try
        {
            string stat = File.ReadAllText(Path.Combine(ProcessDirectory(process), "stat"));
            return stat[(stat.LastIndexOf(')') + 2)..].Split(' ');
        }
        catch (IOException ex) when (IsProcessGone(ex))
        {
            return null;
        }
    }

    private static void WaitForLinuxProcessStop(SafeFileHandle process, Stopwatch elapsed)
    {
        while (ReadLinuxProcessStat(process) is { } stat
            && stat[0] is not ("Z" or "X"))
        {
            if (stat[0] is "T" or "t")
            {
                // The group leader can stop before its other threads, which can still fork.
                bool stopped = true;
                try
                {
                    foreach (string task in Directory.GetDirectories(Path.Combine(ProcessDirectory(process), "task")))
                    {
                        try
                        {
                            string threadStat = File.ReadAllText(Path.Combine(task, "stat"));
                            stopped &= threadStat[threadStat.LastIndexOf(')') + 2] is 'T' or 't' or 'Z' or 'X';
                        }
                        catch (IOException ex) when (IsProcessGone(ex) && !Directory.Exists(task))
                        {
                        }
                    }
                }
                catch (IOException ex) when (IsProcessGone(ex))
                {
                    stopped = ReadLinuxProcessStat(process) is null;
                }

                if (stopped)
                {
                    return;
                }
            }

            if (elapsed.Elapsed > ProcessStopTimeout)
            {
                throw new TimeoutException();
            }

            Thread.Sleep(1);
        }
    }

    private static void TerminateLinuxDescendants(SafeFileHandle worker, int workerId)
    {
        var descendants = new List<(int Id, SafeFileHandle Process)>();
        var seen = new HashSet<int> { workerId };
        var elapsed = Stopwatch.StartNew();
        Exception? failure = null;
        try
        {
            int previousCount;
            do
            {
                previousCount = descendants.Count;
                var pending = new Queue<(int Id, SafeFileHandle Process)>();
                pending.Enqueue((workerId, worker));
                while (pending.TryDequeue(out (int Id, SafeFileHandle Process) parent))
                {
                    if (elapsed.Elapsed > ProcessStopTimeout)
                    {
                        throw new TimeoutException();
                    }

                    string[] tasks;
                    try
                    {
                        tasks = Directory.GetDirectories(Path.Combine(ProcessDirectory(parent.Process), "task"));
                    }
                    catch (IOException ex) when (IsProcessGone(ex) && ReadLinuxProcessStat(parent.Process) is null)
                    {
                        continue;
                    }

                    foreach (string task in tasks)
                    {
                        string children;
                        try
                        {
                            children = File.ReadAllText(Path.Combine(task, "children"));
                        }
                        catch (IOException ex) when (IsProcessGone(ex) && !Directory.Exists(task))
                        {
                            continue;
                        }

                        foreach (string child in children.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        {
                            int childId = int.Parse(child, CultureInfo.InvariantCulture);
                            if (seen.Contains(childId))
                            {
                                continue;
                            }

                            SafeFileHandle process;
                            try
                            {
                                process = OpenLinuxProcess(childId);
                            }
                            catch (Win32Exception ex) when (ex.NativeErrorCode is Interop.NoSuchProcess or Interop.NoSuchFile)
                            {
                                continue;
                            }

                            string[]? stat = ReadLinuxProcessStat(process);
                            if (stat is null
                                || int.Parse(stat[1], CultureInfo.InvariantCulture) != parent.Id
                                || stat[0] is "Z" or "X")
                            {
                                process.Dispose();
                                continue;
                            }

                            seen.Add(childId);
                            descendants.Add((childId, process));
                            SignalLinuxProcess(process, Interop.SigStop);
                            WaitForLinuxProcessStop(process, elapsed);
                            pending.Enqueue((childId, process));
                        }
                    }
                }
            }
            while (descendants.Count != previousCount);
        }
        catch (Exception ex)
        {
            failure = ex;
        }
        finally
        {
            for (int i = descendants.Count - 1; i >= 0; i--)
            {
                try
                {
                    SignalLinuxProcess(descendants[i].Process, Interop.SigKill);
                }
                catch (Exception ex)
                {
                    failure ??= ex;
                }
                finally
                {
                    descendants[i].Process.Dispose();
                }
            }
        }

        if (failure is not null)
        {
            throw new BrowserLauncherException(
                string.Format(CultureInfo.CurrentCulture, ExtensionResources.BrowserWorkerTerminationFailed, failure.Message),
                failure);
        }
    }

    public abstract void Attach(Process worker);

    public abstract Task TerminateAsync(Process worker, TimeSpan timeout);

    public abstract void Dispose();

    private static bool IsProcessGone(IOException exception)
        => exception is FileNotFoundException or DirectoryNotFoundException
            || (exception.HResult & 0xFFFF) is Interop.NoSuchProcess or Interop.NoSuchFile;

    private sealed class WindowsJobProcessContainment : WorkerProcessContainment
    {
        private readonly SafeJobHandle _job;

        public WindowsJobProcessContainment()
        {
            _job = new SafeJobHandle(Interop.CreateJobObject(nint.Zero, null));
            if (_job.IsInvalid)
            {
                throw new BrowserLauncherException(
                    string.Format(
                        CultureInfo.CurrentCulture,
                        ExtensionResources.WorkerJobCreationFailed,
                        Marshal.GetLastWin32Error()));
            }

            var information = new Interop.JobObjectExtendedLimitInformation
            {
                BasicLimitInformation = new Interop.JobObjectBasicLimitInformation
                {
                    LimitFlags = Interop.JobObjectLimitKillOnJobClose,
                },
            };
            int size = Marshal.SizeOf<Interop.JobObjectExtendedLimitInformation>();
            nint buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(information, buffer, fDeleteOld: false);
                if (!Interop.SetInformationJobObject(
                    _job,
                    Interop.JobObjectExtendedLimitInformationClass,
                    buffer,
                    (uint)size))
                {
                    throw new BrowserLauncherException(
                        string.Format(
                            CultureInfo.CurrentCulture,
                            ExtensionResources.WorkerJobConfigurationFailed,
                            Marshal.GetLastWin32Error()));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        public override void Attach(Process worker)
        {
            if (!Interop.AssignProcessToJobObject(_job, worker.SafeHandle))
            {
                throw new BrowserLauncherException(
                    string.Format(
                        CultureInfo.CurrentCulture,
                        ExtensionResources.WorkerJobAssignmentFailed,
                        Marshal.GetLastWin32Error()));
            }
        }

        public override async Task TerminateAsync(Process worker, TimeSpan timeout)
        {
            if (!Interop.TerminateJobObject(_job, 1))
            {
                throw new BrowserLauncherException(
                    string.Format(
                        CultureInfo.CurrentCulture,
                        ExtensionResources.WorkerJobTerminationFailed,
                        Marshal.GetLastWin32Error()));
            }

            await worker.WaitForExitAsync().WaitAsync(timeout).ConfigureAwait(false);
        }

        public override void Dispose()
            => _job.Dispose();
    }

    private sealed class UnixProcessGroupContainment : WorkerProcessContainment
    {
        private readonly bool _ownsCurrentDescendants;
        private readonly TerminationLock _terminationLock = new();
        private int _processGroupId;
        private SafeFileHandle? _worker;

        public UnixProcessGroupContainment(bool ownsCurrentDescendants = false)
            => _ownsCurrentDescendants = ownsCurrentDescendants;

        public override void Attach(Process worker)
        {
            int processGroupId = Interop.GetProcessGroup(worker.Id);
            if (processGroupId != worker.Id)
            {
                throw new BrowserLauncherException(
                    string.Format(
                        CultureInfo.CurrentCulture,
                        ExtensionResources.WorkerProcessGroupMismatch,
                        worker.Id,
                        processGroupId,
                        Marshal.GetLastWin32Error()));
            }

            _processGroupId = processGroupId;
            if (OperatingSystem.IsLinux())
            {
                SafeFileHandle process = OpenLinuxProcess(worker.Id);
                try
                {
                    string[]? stat = ReadLinuxProcessStat(process);
                    if (stat is null
                        || int.Parse(stat[1], CultureInfo.InvariantCulture) != Environment.ProcessId
                        || int.Parse(stat[2], CultureInfo.InvariantCulture) != worker.Id)
                    {
                        throw new Win32Exception(Interop.NoSuchProcess);
                    }

                    _worker = process;
                }
                catch
                {
                    process.Dispose();
                    throw;
                }
            }
        }

        public override async Task TerminateAsync(Process worker, TimeSpan timeout)
        {
            if (OperatingSystem.IsLinux())
            {
                TerminateLinuxWorker();
                await worker.WaitForExitAsync().WaitAsync(timeout).ConfigureAwait(false);
                return;
            }

            Signal(Interop.SigTerm);
            try
            {
                await worker.WaitForExitAsync().WaitAsync(timeout).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                Signal(Interop.SigKill);
                await worker.WaitForExitAsync().WaitAsync(timeout).ConfigureAwait(false);
            }
        }

        public override void Dispose()
        {
            lock (_terminationLock)
            {
                try
                {
                    if (OperatingSystem.IsLinux())
                    {
                        TerminateLinuxWorker();
                    }
                    else
                    {
                        Signal(Interop.SigKill);
                    }
                }
                catch (BrowserLauncherException ex) when (!OperatingSystem.IsLinux())
                {
                    Debug.Fail($"Unable to terminate the browser worker process group during disposal: {ex}");
                }
                finally
                {
                    _worker?.Dispose();
                    _worker = null;
                }
            }
        }

        private void TerminateLinuxWorker()
        {
            lock (_terminationLock)
            {
                if (_ownsCurrentDescendants)
                {
                    // Only the disposable launcher adopts worker orphans. Shared callers of
                    // Create neither become subreapers nor own unrelated current children.
                    TerminateCurrentDescendants();
                    return;
                }

                if (_worker is null || ReadLinuxProcessStat(_worker) is null)
                {
                    return;
                }

                try
                {
                    SignalLinuxProcess(_worker, Interop.SigStop);
                    WaitForLinuxProcessStop(_worker, Stopwatch.StartNew());
                    TerminateLinuxDescendants(_worker, _processGroupId);
                }
                finally
                {
                    SignalLinuxProcess(_worker, Interop.SigKill);
                }
            }
        }

        private void Signal(int signal)
        {
            if (_processGroupId != 0
                && Interop.Kill(-_processGroupId, signal) != 0
                && Marshal.GetLastWin32Error() != Interop.NoSuchProcess)
            {
                throw new BrowserLauncherException(
                    string.Format(
                        CultureInfo.CurrentCulture,
                        ExtensionResources.WorkerProcessGroupSignalFailed,
                        _processGroupId,
                        signal,
                        Marshal.GetLastWin32Error()));
            }
        }
    }

    private static partial class Interop
    {
        public const uint JobObjectLimitKillOnJobClose = 0x00002000;
        public const int JobObjectExtendedLimitInformationClass = 9;
        public const int SigTerm = 15;
        public const int SigKill = 9;
        public const int SigStop = 19;
        public const int NoSuchProcess = 3;
        public const int NoSuchFile = 2;
        public const int SetChildSubreaperOption = 36;
        public const int OpenDirectoryArm64 = 0x4000;
        public const int OpenDirectoryX64 = 0x10000;
        public const int OpenCloseOnExec = 0x80000;
        // Linux x64 and arm64 use the same syscall number.
        public const long SignalProcessDescriptorSystemCall = 424;

        [LibraryImport("libc", EntryPoint = "prctl", SetLastError = true)]
        public static partial int SetChildSubreaper(int option, nuint value, nuint unused3, nuint unused4, nuint unused5);

        [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
        public static partial int OpenProcessDirectory(string path, int flags);

        [LibraryImport("libc", EntryPoint = "syscall", SetLastError = true)]
        public static partial long SignalProcessDescriptor(
            long number, SafeFileHandle process, int signal, IntPtr information, uint flags);

        [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        public static partial IntPtr CreateJobObject(IntPtr jobAttributes, string? name);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool SetInformationJobObject(
            SafeJobHandle job,
            int informationClass,
            IntPtr information,
            uint informationLength);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool AssignProcessToJobObject(
            SafeJobHandle job,
            SafeProcessHandle process);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static partial bool TerminateJobObject(SafeJobHandle job, uint exitCode);

        [LibraryImport("libc", EntryPoint = "setpgid", SetLastError = true)]
        public static partial int SetProcessGroup(int processId, int processGroupId);

        [LibraryImport("libc", EntryPoint = "getpgid", SetLastError = true)]
        public static partial int GetProcessGroup(int processId);

        [LibraryImport("libc", EntryPoint = "kill", SetLastError = true)]
        public static partial int Kill(int processId, int signal);

        [StructLayout(LayoutKind.Sequential)]
        public struct JobObjectBasicLimitInformation
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public nuint MinimumWorkingSetSize;
            public nuint MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public nuint Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct IoCounters
        {
            public ulong ReadOperationCount;
            public ulong WriteOperationCount;
            public ulong OtherOperationCount;
            public ulong ReadTransferCount;
            public ulong WriteTransferCount;
            public ulong OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct JobObjectExtendedLimitInformation
        {
            public JobObjectBasicLimitInformation BasicLimitInformation;
            public IoCounters IoInfo;
            public nuint ProcessMemoryLimit;
            public nuint JobMemoryLimit;
            public nuint PeakProcessMemoryUsed;
            public nuint PeakJobMemoryUsed;
        }
    }

    private sealed partial class SafeJobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public SafeJobHandle(nint handle)
            : base(ownsHandle: true)
        {
            SetHandle(handle);
        }

        protected override bool ReleaseHandle()
            => CloseHandle(handle);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CloseHandle(nint handle);
    }
}
