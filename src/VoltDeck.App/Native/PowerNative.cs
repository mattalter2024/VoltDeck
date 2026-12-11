using System.Runtime.InteropServices;

namespace VoltDeck.App.Native;

/// <summary>
/// Win32 Kernel32 and PowrProf P/Invoke declarations for reading AC/battery power state,
/// changing Windows power plans, and configuring display sleep timeouts.
/// </summary>
internal static class PowerNative
{
    public static readonly Guid GuidPowerSaver = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid GuidBalanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid GuidHighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");

    public static readonly Guid GuidVideoSubgroup = new("7516b95f-f776-4464-8c53-06167f40cc99");
    public static readonly Guid GuidVideoPowerdownTimeout = new("3c0bc021-c8a8-4e07-a973-6b14cbcb2b7e");

    public static readonly Guid GuidProcessorSubgroup = new("54533251-82be-4824-96c1-47b60b740d00");
    public static readonly Guid GuidProcessorPerfBoostMode = new("be337238-0d82-4146-a960-4f3749d470c7");

    [StructLayout(LayoutKind.Sequential)]
    public struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;        // 0 = Offline (Battery), 1 = Online (AC), 255 = Unknown
        public byte BatteryFlag;         // 8 = Charging, 128 = No system battery
        public byte BatteryLifePercent;  // 0-100, 255 = Unknown
        public byte SystemStatusFlag;    // 1 = Battery Saver On
        public int BatteryLifeTime;      // Seconds remaining, -1 = Unknown
        public int BatteryFullLifeTime;  // Seconds full, -1 = Unknown
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("powrprof.dll", SetLastError = true)]
    public static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    public static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [DllImport("powrprof.dll", SetLastError = true)]
    public static extern uint PowerReadACValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        out uint acValueIndex);

    [DllImport("powrprof.dll", SetLastError = true)]
    public static extern uint PowerReadDCValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        out uint dcValueIndex);

    [DllImport("powrprof.dll", SetLastError = true)]
    public static extern uint PowerWriteACValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        uint acValueIndex);

    [DllImport("powrprof.dll", SetLastError = true)]
    public static extern uint PowerWriteDCValueIndex(
        IntPtr rootPowerKey,
        ref Guid schemeGuid,
        ref Guid subGroupOfPowerSettingsGuid,
        ref Guid powerSettingGuid,
        uint dcValueIndex);
}
