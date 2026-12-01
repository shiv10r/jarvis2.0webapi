using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Jarvis.AgentLoop.Tools;

/// <summary>
/// Windows Job Object that kills every process in it when it is disposed. A test run is put in one, so children and grandchildren
/// (servers, watchers, anything detached) die with the run on every path: success, timeout or stop. Elsewhere this is a no-op and the
/// caller falls back to killing the process tree (a detached grandchild can survive there; one more reason the tool is off by default).
/// </summary>
internal sealed class KillOnCloseJob : IDisposable
{
    private nint handle;
    private KillOnCloseJob(nint h) => handle = h;

    public static KillOnCloseJob? TryCreate()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var h = CreateJobObject(0, null);
            if (h == 0) return null;
            var info = new ExtendedLimits();
            info.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            var size = Marshal.SizeOf<ExtendedLimits>();
            var ptr = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(info, ptr, false);
                if (!SetInformationJobObject(h, 9, ptr, (uint)size)) { CloseHandle(h); return null; } // 9 = ExtendedLimitInformation
            }
            finally { Marshal.FreeHGlobal(ptr); }
            return new KillOnCloseJob(h);
        }
        catch { return null; }
    }

    public bool Add(Process p)
    {
        try { return handle != 0 && AssignProcessToJobObject(handle, p.Handle); } catch { return false; }
    }

    public void Dispose()
    {
        var h = Interlocked.Exchange(ref handle, 0);
        if (h != 0) CloseHandle(h); // closing the last handle kills everything inside
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters { public ulong A, B, C, D, E, F; }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        public BasicLimits Basic;
        public IoCounters Io;
        public nuint ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateJobObject(nint attrs, string? name);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetInformationJobObject(nint job, int kind, nint info, uint size);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AssignProcessToJobObject(nint job, nint process);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(nint h);
}
