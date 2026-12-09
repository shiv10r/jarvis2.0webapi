using System.Diagnostics;
using System.Runtime.InteropServices;
using Jarvis.Runner.Runner;
using Microsoft.Win32.SafeHandles;

namespace Jarvis.Runner.Sandbox;

public sealed class ProcessTree : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimit
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct CpuRateControl { public uint ControlFlags, CpuRate; }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccountingInfo
    {
        public long TotalUserTime, TotalKernelTime, ThisPeriodUserTime, ThisPeriodKernelTime;
        public uint TotalPageFaultCount, TotalProcesses, ActiveProcesses, TotalTerminatedProcesses;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size, Usage, ProcessId;
        public IntPtr HeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int Priority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(IntPtr attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, ref ExtendedLimit info, uint size);

    [DllImport("kernel32.dll", EntryPoint = "SetInformationJobObject", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetJobCpuRate(SafeFileHandle job, int infoClass, ref CpuRateControl info, uint size);

    [DllImport("kernel32.dll", EntryPoint = "QueryInformationJobObject", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryJobLimits(SafeFileHandle job, int infoClass, ref ExtendedLimit info, uint size, out uint needed);

    [DllImport("kernel32.dll", EntryPoint = "QueryInformationJobObject", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryJobCpuRate(SafeFileHandle job, int infoClass, ref CpuRateControl info, uint size, out uint needed);

    [DllImport("kernel32.dll", EntryPoint = "QueryInformationJobObject", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryJobAccounting(SafeFileHandle job, int infoClass, ref AccountingInfo info, uint size, out uint needed);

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
    private readonly JobLimits _limits;
    private readonly object _gate = new();
    private readonly HashSet<int> _seen = new();
    private readonly CancellationTokenSource _watch = new();
    private readonly Task? _watcher;
    private long _cpuTicks;
    private DateTimeOffset _sampleAt;
    private JobLimitDecision _lastDecision = JobLimitDecision.Allow();

    private ProcessTree(SafeFileHandle? job, Process process, JobLimits limits)
    {
        _job = job;
        _process = process;
        _pid = process.Id;
        _limits = limits;
        _sampleAt = DateTimeOffset.UtcNow;
        _watcher = OperatingSystem.IsWindows() ? Task.Run(Watch) : null;
    }

    public static ProcessTree Create(Process process) => Create(process, JobLimits.Default);

    public static ProcessTree Create(Process process, JobLimits limits)
    {
        if (!OperatingSystem.IsWindows()) return new(null, process, limits);
        var job = CreateJobObjectW(IntPtr.Zero, null);
        if (!job.IsInvalid)
        {
            var size = (uint)Marshal.SizeOf<ExtendedLimit>();
            bool Apply(uint flags, nuint min, nuint max)
            {
                var info = new ExtendedLimit
                {
                    Basic = new BasicLimit
                    {
                        LimitFlags = flags,
                        MinimumWorkingSetSize = min,
                        MaximumWorkingSetSize = max,
                        ActiveProcessLimit = limits.ActiveLimit,
                    },
                    ProcessMemoryLimit = (nuint)limits.MaxWorkingSetBytes,
                };
                return SetInformationJobObject(job, JobLimits.ExtendedLimitClass, ref info, size);
            }
            var applied = Apply(limits.LimitFlags, (nuint)limits.MinWorkingSetBytes, (nuint)limits.MaxWorkingSetBytes)
                || Apply(limits.FallbackLimitFlags, 0, 0);
            var cpu = new CpuRateControl
            {
                ControlFlags = JobLimits.CpuRateEnable | JobLimits.CpuRateHardCap,
                CpuRate = limits.CpuRate,
            };
            if (applied
                && SetJobCpuRate(job, JobLimits.CpuRateClass, ref cpu, (uint)Marshal.SizeOf<CpuRateControl>())
                && AssignProcessToJobObject(job, process.SafeHandle.DangerousGetHandle()))
                return new(job, process, limits);
        }
        job.Dispose();
        return new(null, process, limits);
    }

    public bool UsesJob => _job is not null;
    public JobLimits Limits => _limits;

    public JobLimitDecision LastLimitDecision { get { lock (_gate) return _lastDecision; } }

    /// <summary>Confirms the OS job actually has every cap the runtime expects.</summary>
    public JobLimitDecision VerifyLimits()
    {
        if (_job is null || _job.IsInvalid) return Deny("no Windows job object holds resource caps");
        var info = new ExtendedLimit();
        var cpu = new CpuRateControl();
        if (!QueryJobLimits(_job, JobLimits.ExtendedLimitClass, ref info, (uint)Marshal.SizeOf<ExtendedLimit>(), out _)
            || !QueryJobCpuRate(_job, JobLimits.CpuRateClass, ref cpu, (uint)Marshal.SizeOf<CpuRateControl>(), out _))
            return Deny("could not read the Windows job limits");
        return _limits.CheckApplied(info.Basic.LimitFlags, cpu.ControlFlags, cpu.CpuRate,
            info.Basic.MaximumWorkingSetSize, info.ProcessMemoryLimit);
    }

    /// <summary>Runtime jobLimits check: deny with resource.limit when any cap is exceeded.</summary>
    public JobLimitDecision CheckLimits()
    {
        var decision = VerifyLimits();
        if (decision.Ok) decision = _limits.Check(Usage());
        lock (_gate) _lastDecision = decision;
        return decision;
    }

    /// <summary>Samples the largest live working set, CPU rate and active process count.</summary>
    public JobUsage Usage()
    {
        var descendants = CollectDescendants(_pid);
        var accounting = new AccountingInfo();
        var active = descendants.Count + 1;
        if (_job is not null && !_job.IsInvalid
            && QueryJobAccounting(_job, JobLimits.AccountingClass, ref accounting, (uint)Marshal.SizeOf<AccountingInfo>(), out _))
            active = (int)accounting.ActiveProcesses;

        long maxWorkingSet = 0;
        foreach (var pid in descendants.Append(_pid))
        {
            try { using var p = Process.GetProcessById(pid); maxWorkingSet = Math.Max(maxWorkingSet, p.WorkingSet64); }
            catch (Exception) { /* process exited during the sample */ }
        }
        var cpuTicks = accounting.TotalUserTime + accounting.TotalKernelTime;
        return new JobUsage(maxWorkingSet, CpuPercent(cpuTicks), active);
    }

    private int CpuPercent(long cpuTicks)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            var elapsed = (now - _sampleAt).TotalSeconds;
            var previous = _cpuTicks;
            _cpuTicks = cpuTicks;
            _sampleAt = now;
            if (elapsed < 0.9 || cpuTicks < previous) return 0;
            var percent = (cpuTicks - previous) / 10_000_000.0 / elapsed * 100.0;
            return (int)Math.Min(int.MaxValue, Math.Round(percent));
        }
    }

    private static JobLimitDecision Deny(string reason) => new("deny", "resource.limit", reason);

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
        var enforceAt = DateTimeOffset.UtcNow.AddSeconds(1);
        while (!_watch.IsCancellationRequested)
        {
            if (_job is null || _job.IsInvalid)
            {
                lock (_gate) foreach (var pid in CollectDescendants(_pid)) _seen.Add(pid);
            }
            else if (DateTimeOffset.UtcNow >= enforceAt && !CheckLimits().Ok)
            {
                TerminateJobObject(_job, 1);
                break;
            }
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
