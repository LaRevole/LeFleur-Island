using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace DynamicIsland.Services;

/// <summary>
/// Lightweight built-in Windows memory cleanup service supporting 6 safe memory areas:
/// Working set, System file cache, Standby list (without priority), Modified file cache,
/// Registry cache (Win8.1+), and Combine memory lists (Win10+).
/// Regular priority Standby list purge is intentionally NOT performed.
/// </summary>
public static class MemoryCleanerService
{
    public const int SystemFileCacheInformation = 21;
    public const int SystemMemoryListInformation = 80;
    public const int SystemCombinePhysicalMemoryInformation = 130;
    public const int SystemRegistryReconciliationInformation = 155;

    public const int MemoryEmptyWorkingSets = 2;
    public const int MemoryFlushModifiedList = 3;
    public const int MemoryPurgeLowPriorityStandbyList = 5;

    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x00000002;
    private const string SeProfileSingleProcessPrivilege = "SeProfileSingleProcessPrivilege";
    private const string SeIncreaseQuotaPrivilege = "SeIncreaseQuotaPrivilege";

    public static readonly TimeSpan AutoCleanCooldown = TimeSpan.FromMinutes(5);

    public sealed record Options(
        bool WorkingSet = true,
        bool SystemFileCache = true,
        bool LowPriorityStandby = true,
        bool ModifiedFileCache = true,
        bool RegistryCache = true,
        bool CombineMemoryLists = true)
    {
        public bool AnySelected =>
            WorkingSet || SystemFileCache || LowPriorityStandby ||
            ModifiedFileCache || RegistryCache || CombineMemoryLists;
    }

    public readonly record struct MemorySnapshot(
        ulong TotalBytes,
        ulong AvailableBytes,
        ulong UsedBytes,
        int Percent)
    {
        public double UsedGb => UsedBytes / (1024.0 * 1024.0 * 1024.0);
        public double TotalGb => TotalBytes / (1024.0 * 1024.0 * 1024.0);
    }

    public sealed record CleanResult(
        MemorySnapshot Before,
        MemorySnapshot After,
        bool Elevated,
        IReadOnlyList<string> AreasApplied,
        IReadOnlyList<string> AreasFailed)
    {
        public long FreedBytes => (long)Before.UsedBytes - (long)After.UsedBytes;
        public double FreedMb => Math.Max(0, FreedBytes) / (1024.0 * 1024.0);
        public double FreedGb => FreedMb / 1024.0;
    }

    public static bool IsElevated()
    {
        try
        {
            using var id = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    public static MemorySnapshot ReadMemory()
    {
        var st = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(ref st) || st.TotalPhys == 0)
            return default;
        ulong used = st.TotalPhys >= st.AvailPhys ? st.TotalPhys - st.AvailPhys : 0;
        int pct = (int)Math.Clamp(st.MemoryLoad, 0, 100);
        return new MemorySnapshot(st.TotalPhys, st.AvailPhys, used, pct);
    }

    /// <summary>Pure decision helper for threshold-based automatic cleanup with cooldown.</summary>
    public static bool ShouldAutoClean(
        bool enabled,
        int ramPercent,
        int thresholdPercent,
        DateTime utcNow,
        DateTime? lastAutoCleanUtc,
        TimeSpan? cooldown = null)
    {
        if (!enabled) return false;
        int clampedThreshold = Math.Clamp(thresholdPercent, 70, 98);
        if (ramPercent < clampedThreshold) return false;
        var gap = cooldown ?? AutoCleanCooldown;
        return lastAutoCleanUtc == null || utcNow - lastAutoCleanUtc.Value >= gap;
    }

    public static string FormatFreedAmount(long freedBytes)
    {
        if (freedBytes <= 0) return "0 МБ";
        double mb = freedBytes / (1024.0 * 1024.0);
        return mb >= 1024 ? $"{mb / 1024.0:0.0} ГБ" : $"{mb:0} МБ";
    }

    public static CleanResult Clean(Options options)
    {
        var before = ReadMemory();
        var applied = new List<string>();
        var failed = new List<string>();
        bool elevated = IsElevated();

        if (elevated)
        {
            EnablePrivilege(SeProfileSingleProcessPrivilege);
            EnablePrivilege(SeIncreaseQuotaPrivilege);
        }

        if (options.WorkingSet)
        {
            bool ok = false;
            if (elevated)
                ok = TryMemoryListCommand(MemoryEmptyWorkingSets);
            if (!ok)
                ok = TrimUserProcessWorkingSets() > 0;
            Native.TrimWorkingSet(collectGc: true);
            if (ok) applied.Add("Working set"); else failed.Add("Working set");
        }

        if (options.SystemFileCache)
        {
            if (elevated && TryFlushSystemFileCache()) applied.Add("System file cache");
            else failed.Add("System file cache");
        }

        if (options.ModifiedFileCache)
        {
            if (elevated && TryMemoryListCommand(MemoryFlushModifiedList)) applied.Add("Modified file cache");
            else failed.Add("Modified file cache");
        }

        if (options.LowPriorityStandby)
        {
            // Intentionally uses MemoryPurgeLowPriorityStandbyList (5) — never regular Standby list purge (4).
            if (elevated && TryMemoryListCommand(MemoryPurgeLowPriorityStandbyList))
                applied.Add("Standby list (without priority)");
            else
                failed.Add("Standby list (without priority)");
        }

        if (options.RegistryCache && OperatingSystem.IsWindowsVersionAtLeast(6, 3))
        {
            if (elevated && NtSetSystemInformation(SystemRegistryReconciliationInformation, IntPtr.Zero, 0) == 0)
                applied.Add("Registry cache");
            else
                failed.Add("Registry cache");
        }

        if (options.CombineMemoryLists && OperatingSystem.IsWindowsVersionAtLeast(10, 0))
        {
            if (elevated && TryCombineMemoryLists()) applied.Add("Combine memory lists");
            else failed.Add("Combine memory lists");
        }

        var after = ReadMemory();
        return new CleanResult(before, after, elevated, applied, failed);
    }

    private static bool TryMemoryListCommand(int command)
    {
        try
        {
            int cmd = command;
            return NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int)) == 0;
        }
        catch { return false; }
    }

    private static bool TryFlushSystemFileCache()
    {
        try
        {
            return SetSystemFileCacheSize((nint)(-1), (nint)(-1), 0);
        }
        catch { return false; }
    }

    private static bool TryCombineMemoryLists()
    {
        try
        {
            var info = new MemoryCombineInformationEx();
            int size = Marshal.SizeOf<MemoryCombineInformationEx>();
            int status = NtSetSystemInformation(SystemCombinePhysicalMemoryInformation, ref info, size);
            return status == 0;
        }
        catch { return false; }
    }

    private static int TrimUserProcessWorkingSets()
    {
        int trimmed = 0;
        int selfPid = Environment.ProcessId;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id is 0 or 4 || p.Id == selfPid) continue;
                    var h = p.Handle;
                    if (h != IntPtr.Zero && EmptyWorkingSet(h)) trimmed++;
                }
                catch { /* access denied or exited */ }
            }
        }
        return trimmed;
    }

    private static bool EnablePrivilege(string privilegeName)
    {
        try
        {
            if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token))
                return false;
            try
            {
                if (!LookupPrivilegeValue(null, privilegeName, out var luid))
                    return false;
                var tp = new TokenPrivileges
                {
                    PrivilegeCount = 1,
                    Luid = luid,
                    Attributes = SePrivilegeEnabled,
                };
                if (!AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero))
                    return false;
                return Marshal.GetLastWin32Error() == 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        catch { return false; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public Luid Luid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryCombineInformationEx
    {
        public IntPtr Handle;
        public UIntPtr PagesCombined;
        public ulong Flags;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSystemFileCacheSize(nint minFileCacheSize, nint maxFileCacheSize, uint flags);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int systemInformationClass, ref int systemInformation, int systemInformationLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int systemInformationClass, IntPtr systemInformation, int systemInformationLength);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int systemInformationClass, ref MemoryCombineInformationEx systemInformation, int systemInformationLength);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LookupPrivilegeValue(string? lpSystemName, string lpName, out Luid lpLuid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AdjustTokenPrivileges(
        IntPtr tokenHandle,
        [MarshalAs(UnmanagedType.Bool)] bool disableAllPrivileges,
        ref TokenPrivileges newState,
        uint bufferLength,
        IntPtr previousState,
        IntPtr returnLength);
}
