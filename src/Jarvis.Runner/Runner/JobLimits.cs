using Jarvis.Runner.Sandbox;

namespace Jarvis.Runner.Runner;

/// <summary>Resource caps applied to Windows job objects and checked while a job runs.</summary>
public sealed record JobLimits(long MaxWorkingSetBytes, int CpuRatePercent, int MaxProcesses)
{
    public const string CheckName = "jobLimits";
    public const uint LimitWorkingSet = 0x1;
    public const uint LimitActiveProcess = 0x8;
    public const uint LimitProcessMemory = 0x100;
    public const uint LimitKillOnClose = 0x2000;
    public const uint CpuRateEnable = 0x1;
    public const uint CpuRateHardCap = 0x4;
    public const int ExtendedLimitClass = 9;
    public const int CpuRateClass = 15;
    public const int AccountingClass = 3;

    public static JobLimits Default => new(512L * 1024 * 1024, 50, 8);

    public long MinWorkingSetBytes => 32L * 1024 * 1024;
    public uint LimitFlags => LimitWorkingSet | LimitProcessMemory | LimitActiveProcess | LimitKillOnClose;
    public uint FallbackLimitFlags => LimitProcessMemory | LimitActiveProcess | LimitKillOnClose;
    public uint CpuRate => (uint)(CpuRatePercent * 100);
    public uint ActiveLimit => (uint)MaxProcesses;

    public JobLimitDecision Check(JobUsage usage)
    {
        if (usage.MaxWorkingSetBytes > MaxWorkingSetBytes)
            return Deny($"working set {usage.MaxWorkingSetBytes} exceeds {MaxWorkingSetBytes} bytes");
        if (usage.CpuRatePercent > CpuRatePercent)
            return Deny($"CPU rate {usage.CpuRatePercent}% exceeds {CpuRatePercent}%");
        if (usage.ActiveProcesses > MaxProcesses)
            return Deny($"{usage.ActiveProcesses} active processes exceeds {MaxProcesses}");
        return JobLimitDecision.Allow();
    }

    public JobLimitDecision CheckApplied(uint limitFlags, uint cpuFlags, uint cpuRate, nuint workingSetCap, nuint processMemoryCap)
    {
        const uint core = LimitActiveProcess | LimitKillOnClose;
        if ((limitFlags & core) != core) return Deny("the process or kill-on-close cap was not applied");
        var memory = ((limitFlags & LimitWorkingSet) != 0 && workingSetCap == (nuint)MaxWorkingSetBytes)
            || ((limitFlags & LimitProcessMemory) != 0 && processMemoryCap == (nuint)MaxWorkingSetBytes);
        if (!memory) return Deny("no per-process memory cap was applied");
        if ((cpuFlags & (CpuRateEnable | CpuRateHardCap)) != (CpuRateEnable | CpuRateHardCap) || cpuRate != CpuRate)
            return Deny("the CPU rate cap was not applied");
        return JobLimitDecision.Allow();
    }

    private static JobLimitDecision Deny(string reason) => new("deny", "resource.limit", reason);
}

/// <summary>One runtime sample of the resources used by a job tree.</summary>
public sealed record JobUsage(long MaxWorkingSetBytes, int CpuRatePercent, int ActiveProcesses);

/// <summary>Policy-shaped result: deny always carries the stable rule resource.limit.</summary>
public sealed record JobLimitDecision(string Outcome, string Rule, string Reason)
{
    public static JobLimitDecision Allow() => new("allow", "", "Within job limits.");
    public bool Ok => Outcome == "allow";
    public bool IsDeny => Outcome == "deny";
    public string Code => Rule;
    public string Message => Reason;
}
