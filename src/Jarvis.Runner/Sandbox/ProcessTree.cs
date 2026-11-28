using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Jarvis.Runner.Sandbox;

public sealed class ProcessTree : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimit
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
    private struct IoCounters
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimit
    {
        public BasicLimit Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr HeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref ExtendedLimit info, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32FirstW(SafeFileHandle snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32NextW(SafeFileHandle snapshot, ref ProcessEntry32 entry);

    private readonly SafeFileHandle? _job;
    private readonly Process _process;
    private readonly int _pid;
    private readonly object _gate = new();
    private readonly HashSet<int> _seen = new();
    private readonly CancellationTokenSource _watch = new();
    private readonly Task? _watcher;

    private ProcessTree(SafeFileHandle? job, Process process)
    {
        _job = job;
        _process = process;
        _pid = process.Id;
        _watcher = job is null && OperatingSystem.IsWindows() ? Task.Run(Watch) : null;
    }

    public static ProcessTree Create(Process process)
    {
        if (!OperatingSystem.IsWindows()) return new(null, process);
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (!job.IsInvalid)
        {
            var info = new ExtendedLimit { Basic = new BasicLimit { LimitFlags = 0x8 } };
            if (SetInformationJobObject(job, 9, ref info, (uint)Marshal.SizeOf<ExtendedLimit>())
                && AssignProcessToJobObject(job, process.SafeHandle.DangerousGetHandle()))
                return new(job, process);
        }
        job.Dispose();
        return new(null, process);
    }

    public bool UsesJob => _job is not null;

    public void Kill()
    {
        _watch.Cancel();
        try { _watcher?.Wait(TimeSpan.FromMilliseconds(300)); }
        catch (Exception) { }
        if (_job is not null && !_job.IsInvalid) TerminateJobObject(_job, 1);
        else
        {
            var found = CollectDescendants(_pid);
            lock (_gate) foreach (var pid in _seen) if (!found.Contains(pid)) found.Add(pid);
            for (var i = found.Count - 1; i >= 0; i--)
            {
                try { Process.GetProcessById(found[i]).Kill(entireProcessTree: false); }
                catch (Exception) { }
            }
            ProcessRunner.Kill(_process);
        }
    }

    private async Task Watch()
    {
        while (!_watch.IsCancellationRequested)
        {
            lock (_gate) foreach (var pid in CollectDescendants(_pid)) _seen.Add(pid);
            try { await Task.Delay(100, _watch.Token); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static List<int> CollectDescendants(int root)
    {
        var children = new Dictionary<int, List<int>>();
        using var snapshot = CreateToolhelp32Snapshot(2, 0);
        if (snapshot.IsInvalid) return new List<int>();
        var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
        if (!Process32FirstW(snapshot, ref entry)) return new List<int>();
        do
        {
            if (!children.TryGetValue((int)entry.ParentProcessId, out var list))
                children[(int)entry.ParentProcessId] = list = new List<int>();
            list.Add((int)entry.ProcessId);
            entry = new ProcessEntry32 { Size = entry.Size };
        } while (Process32NextW(snapshot, ref entry));

        var found = new List<int>();
        var queue = new Queue<int>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var parent = queue.Dequeue();
            if (!children.TryGetValue(parent, out var kids)) continue;
            foreach (var kid in kids) { found.Add(kid); queue.Enqueue(kid); }
        }
        return found;
    }

    public void Dispose()
    {
        _watch.Cancel();
        _job?.Dispose();
        _watch.Dispose();
    }
}
