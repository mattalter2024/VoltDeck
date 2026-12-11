using System.Management;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.Services;

/// <summary>
/// Live Windows fan & thermal probe backend supporting:
/// 1. Gigabyte native ACPI-WMI (root\WMI: GB_WMIACPI_Get / GB_WMIACPI_Set) for dual-fan RPM,
///    CPU/GPU/Battery EC temperatures, and safe 0..229 fan duty control without any kernel driver.
/// 2. NVIDIA NVML (nvml.dll) live GPU core temperature, power, and fan % (skipped when dGPU is in Eco mode).
/// 3. Standard Windows ACPI thermal zones (MSAcpi_ThermalZoneTemperature) and NVMe SSD temperature probes.
/// </summary>
internal sealed class WindowsFanAndThermalController : IFanAndThermalController
{
    private readonly IGpuController _gpuController;
    private readonly object _wmiLock = new();

    private ManagementPath? _gbGetPath;
    private ManagementPath? _gbSetPath;
    private readonly Dictionary<string, string> _getMethods = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _setMethods = new(StringComparer.OrdinalIgnoreCase);
    private bool _hasGigabyteGet;
    private bool _hasGigabyteSet;
    private bool _supportsFanControl;
    private string _backendName = "Windows Thermal Sensors";

    // Cache slower storage/ACPI probe refreshes so 2-second polling stays ultra-lightweight
    private DateTimeOffset _lastStoragePoll = DateTimeOffset.MinValue;
    private List<ThermalProbeReading> _cachedStorageProbes = [];

    public WindowsFanAndThermalController(IGpuController gpuController)
    {
        _gpuController = gpuController;
        DiscoverGigabyteWmi();
    }

    public string BackendName => _backendName;
    public bool SupportsFanControl => _supportsFanControl;

    public static bool IsGigabyteWmiFanControlAvailable()
    {
        try
        {
            using var mc = new ManagementClass(@"root\WMI", "GB_WMIACPI_Set", null);
            foreach (MethodData m in mc.Methods)
            {
                if (m.Name.Equals("SetFixedFanSpeed", StringComparison.OrdinalIgnoreCase) ||
                    m.Name.Equals("SetAutoFanStatus", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
            // Non-Gigabyte system or WMI class absent
        }
        return false;
    }

    public ThermalTelemetrySnapshot GetTelemetrySnapshot()
    {
        var fans = new List<FanChannelStatus>();
        var probes = new List<ThermalProbeReading>();

        bool dgpuDisabled = _gpuController.GetCurrentGpuMode() == GpuMode.Eco;

        int? ecCpuTemp = null;
        int? ecGpuTemp = null;
        int? ecBatTemp = null;
        int? cpuRpm = null;
        int? gpuRpm = null;
        int? cpuDutyPct = null;
        int? gpuDutyPct = null;
        string ecModeLabel = "Auto (Firmware EC)";

        if (_hasGigabyteGet)
        {
            lock (_wmiLock)
            {
                if (TryInvokeGigabyteGet("getRpm1", out int rawRpm1))
                    cpuRpm = FanCurvePolicy.DecodeGigabyteRpm(rawRpm1);

                if (TryInvokeGigabyteGet("getRpm2", out int rawRpm2))
                    gpuRpm = FanCurvePolicy.DecodeGigabyteRpm(rawRpm2);

                if (TryInvokeGigabyteGet("GetCPUFanDuty", out int rawCpuDuty) && rawCpuDuty >= 0 && rawCpuDuty <= 255)
                    cpuDutyPct = FanCurvePolicy.GigabyteRawDutyToPercent(rawCpuDuty);

                if (TryInvokeGigabyteGet("GetGPUFanDuty", out int rawGpuDuty) && rawGpuDuty >= 0 && rawGpuDuty <= 255)
                    gpuDutyPct = FanCurvePolicy.GigabyteRawDutyToPercent(rawGpuDuty);

                if (TryInvokeGigabyteGet("getCpuTemp", out int rawCpuTemp) && rawCpuTemp is > 5 and < 130)
                    ecCpuTemp = rawCpuTemp;

                if (TryInvokeGigabyteGet("getGpuTemp1", out int rawGpuTemp) && rawGpuTemp is > 5 and < 130)
                    ecGpuTemp = rawGpuTemp;

                if (TryInvokeGigabyteGet("GetBatteryTemperature", out int rawBatTemp))
                {
                    int batC = rawBatTemp > 200 ? (int)Math.Round((rawBatTemp - 2732) / 10.0) : rawBatTemp;
                    if (batC is > 0 and < 90) ecBatTemp = batC;
                }

                if (TryInvokeGigabyteGet("GetFixedFanStatus", out int fixedStatus) && fixedStatus != 0)
                {
                    ecModeLabel = "Manual / Curve (EC)";
                }
                else if (TryInvokeGigabyteGet("GetAutoFanStatus", out int autoStatus) && autoStatus != 0)
                {
                    ecModeLabel = "Auto (Firmware EC)";
                }
            }
        }

        // NVIDIA NVML GPU temperature / fan (skip when dGPU is disabled in Eco mode so we don't wake it)
        int? nvmlTemp = null;
        double? nvmlPower = null;
        int? nvmlFanPct = null;
        if (!dgpuDisabled)
        {
            NvmlNative.TryReadGpuTelemetry(out nvmlTemp, out nvmlPower, out nvmlFanPct);
        }

        // Build Fan Channels
        if (_hasGigabyteGet && (cpuRpm.HasValue || gpuRpm.HasValue || cpuDutyPct.HasValue))
        {
            fans.Add(new FanChannelStatus(
                "fan-cpu",
                "CPU Fan (FAN1)",
                cpuRpm ?? 0,
                cpuDutyPct,
                _supportsFanControl,
                ecModeLabel));

            fans.Add(new FanChannelStatus(
                "fan-gpu",
                "GPU Fan (FAN2)",
                gpuRpm ?? 0,
                gpuDutyPct ?? nvmlFanPct,
                _supportsFanControl,
                ecModeLabel));
        }
        else
        {
            // Fallback fan channel readout when Gigabyte WMI is not present (e.g. non-Gigabyte Windows PC)
            fans.Add(new FanChannelStatus(
                "fan-sys",
                "System / CPU Fan",
                0,
                null,
                false,
                "BIOS Managed (No Gigabyte WMI)"));

            if (!dgpuDisabled && nvmlFanPct.HasValue)
            {
                fans.Add(new FanChannelStatus(
                    "fan-gpu",
                    "NVIDIA GPU Fan",
                    0,
                    nvmlFanPct,
                    false,
                    "NVIDIA Driver"));
            }
        }

        // Build Temperature Probes
        // 1. ACPI Thermal Zones (also serves as CPU fallback when EC getCpuTemp is absent)
        var acpiZones = ReadAcpiThermalZones();

        double? cpuTemp = ecCpuTemp ?? acpiZones.FirstOrDefault()?.TemperatureC;
        string cpuSource = ecCpuTemp.HasValue
            ? "Gigabyte EC (GB_WMIACPI)"
            : (acpiZones.Count > 0 ? "Windows ACPI ThermalZone" : "Unavailable");

        probes.Add(new ThermalProbeReading(
            "probe-cpu",
            "CPU Package",
            ThermalProbeKind.Cpu,
            cpuTemp,
            cpuSource,
            cpuTemp.HasValue,
            cpuTemp.HasValue ? null : "Sensor not exposed by ACPI/EC"));

        // 2. GPU Probe (NVML preferred when active, fallback to EC getGpuTemp1)
        if (dgpuDisabled)
        {
            probes.Add(new ThermalProbeReading(
                "probe-gpu",
                "Discrete GPU (dGPU)",
                ThermalProbeKind.Gpu,
                null,
                "Eco Mode",
                false,
                "Disabled in Eco mode (~0 W)"));
        }
        else
        {
            double? gpuTemp = nvmlTemp ?? ecGpuTemp;
            string gpuSource = nvmlTemp.HasValue
                ? (nvmlPower.HasValue ? $"NVIDIA NVML ({nvmlPower:0.0} W)" : "NVIDIA NVML")
                : (ecGpuTemp.HasValue ? "Gigabyte EC (GB_WMIACPI)" : "Unavailable");

            probes.Add(new ThermalProbeReading(
                "probe-gpu",
                "Discrete GPU Core",
                ThermalProbeKind.Gpu,
                gpuTemp,
                gpuSource,
                gpuTemp.HasValue,
                gpuTemp.HasValue ? null : "GPU sleeping or no NVIDIA NVML"));
        }

        // 3. Chassis / ACPI Thermal Zones (include up to 3 distinct zones)
        int zoneIdx = 0;
        foreach (var z in acpiZones.Take(3))
        {
            zoneIdx++;
            // Avoid duplicating the exact same zone if it was used as CPU fallback and there is only 1 zone
            if (!ecCpuTemp.HasValue && zoneIdx == 1 && acpiZones.Count == 1)
                continue;

            probes.Add(z);
        }

        // 4. NVMe / Storage Thermal Probes (refreshed every 10 seconds to keep WMI fast)
        if (DateTimeOffset.Now - _lastStoragePoll > TimeSpan.FromSeconds(10))
        {
            _cachedStorageProbes = ReadStorageThermalProbes();
            _lastStoragePoll = DateTimeOffset.Now;
        }
        probes.AddRange(_cachedStorageProbes);

        // 5. Battery Thermal Probe (when exposed by Gigabyte EC)
        if (ecBatTemp.HasValue)
        {
            probes.Add(new ThermalProbeReading(
                "probe-battery",
                "Battery Pack",
                ThermalProbeKind.Battery,
                ecBatTemp.Value,
                "Gigabyte EC (GB_WMIACPI)",
                true));
        }

        return new ThermalTelemetrySnapshot
        {
            Timestamp = DateTimeOffset.Now,
            FanBackendName = _backendName,
            SupportsFanControl = _supportsFanControl,
            Fans = fans,
            Probes = probes
        };
    }

    public OperationResult SetAutoFanControl()
    {
        if (!_supportsFanControl)
            return OperationResult.Fail($"Fan control unavailable ({_backendName}).");

        lock (_wmiLock)
        {
            bool ok = false;
            if (_setMethods.ContainsKey("SetFixedFanStatus"))
                ok |= TryInvokeGigabyteSet("SetFixedFanStatus", 0);
            if (_setMethods.ContainsKey("SetStepFanStatus"))
                ok |= TryInvokeGigabyteSet("SetStepFanStatus", 0);
            if (_setMethods.ContainsKey("SetWhisperMode"))
                TryInvokeGigabyteSet("SetWhisperMode", 0);
            if (_setMethods.ContainsKey("SetAutoFanStatus"))
                ok |= TryInvokeGigabyteSet("SetAutoFanStatus", 1);

            return ok
                ? OperationResult.Ok("Restored Gigabyte BIOS/EC Automatic fan control.")
                : OperationResult.Fail("Gigabyte ACPI-WMI rejected SetAutoFanStatus (run as Administrator).");
        }
    }

    public OperationResult SetWhisperFanMode()
    {
        if (!_supportsFanControl)
            return OperationResult.Fail($"Fan control unavailable ({_backendName}).");

        lock (_wmiLock)
        {
            if (_setMethods.ContainsKey("SetWhisperMode"))
            {
                if (_setMethods.ContainsKey("SetFixedFanStatus"))
                    TryInvokeGigabyteSet("SetFixedFanStatus", 0);
                if (TryInvokeGigabyteSet("SetWhisperMode", 1))
                    return OperationResult.Ok("Enabled Gigabyte Silent / Whisper fan mode via ACPI-WMI.");
            }
        }

        return OperationResult.Fail("Firmware does not expose SetWhisperMode; falling back to quiet curve.");
    }

    public OperationResult SetFixedFanDuty(int cpuPercent, int gpuPercent)
    {
        if (!_supportsFanControl)
            return OperationResult.Fail($"Fan control unavailable ({_backendName}).");

        int clampedCpu = Math.Clamp(cpuPercent, 0, 100);
        int clampedGpu = Math.Clamp(gpuPercent, 0, 100);
        int rawCpu = FanCurvePolicy.PercentToGigabyteRawDuty(clampedCpu);
        int rawGpu = FanCurvePolicy.PercentToGigabyteRawDuty(clampedGpu);

        lock (_wmiLock)
        {
            if (_setMethods.ContainsKey("SetAutoFanStatus"))
                TryInvokeGigabyteSet("SetAutoFanStatus", 0);
            if (_setMethods.ContainsKey("SetStepFanStatus"))
                TryInvokeGigabyteSet("SetStepFanStatus", 0);
            if (_setMethods.ContainsKey("SetWhisperMode"))
                TryInvokeGigabyteSet("SetWhisperMode", 0);
            if (_setMethods.ContainsKey("SetFixedFanStatus"))
                TryInvokeGigabyteSet("SetFixedFanStatus", 1);

            bool cpuOk = TryInvokeGigabyteSet("SetFixedFanSpeed", rawCpu);
            bool gpuOk = _setMethods.ContainsKey("SetGPUFanDuty")
                ? TryInvokeGigabyteSet("SetGPUFanDuty", rawGpu)
                : cpuOk;

            if (!cpuOk && !gpuOk)
            {
                return OperationResult.Fail("Gigabyte ACPI-WMI failed to write fan duty (check Administrator rights).");
            }

            return OperationResult.Ok(
                $"Applied fan duty via Gigabyte WMI: CPU {clampedCpu}% (raw {rawCpu}/229), GPU {clampedGpu}% (raw {rawGpu}/229).");
        }
    }

    private void DiscoverGigabyteWmi()
    {
        lock (_wmiLock)
        {
            try
            {
                using var getClass = new ManagementClass(@"root\WMI", "GB_WMIACPI_Get", null);
                foreach (MethodData m in getClass.Methods)
                {
                    _getMethods[m.Name] = m.Name;
                }

                using var getSearcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM GB_WMIACPI_Get");
                foreach (ManagementObject mo in getSearcher.Get())
                {
                    using (mo)
                    {
                        _gbGetPath = mo.Path;
                        _hasGigabyteGet = _getMethods.Count > 0;
                        break;
                    }
                }
            }
            catch
            {
                _hasGigabyteGet = false;
            }

            try
            {
                using var setClass = new ManagementClass(@"root\WMI", "GB_WMIACPI_Set", null);
                foreach (MethodData m in setClass.Methods)
                {
                    _setMethods[m.Name] = m.Name;
                }

                using var setSearcher = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM GB_WMIACPI_Set");
                foreach (ManagementObject mo in setSearcher.Get())
                {
                    using (mo)
                    {
                        _gbSetPath = mo.Path;
                        _hasGigabyteSet = _setMethods.Count > 0;
                        break;
                    }
                }
            }
            catch
            {
                _hasGigabyteSet = false;
            }

            _supportsFanControl = _hasGigabyteSet &&
                                  (_setMethods.ContainsKey("SetFixedFanSpeed") || _setMethods.ContainsKey("SetAutoFanStatus"));

            _backendName = _supportsFanControl
                ? "Gigabyte ACPI-WMI (GB_WMIACPI)"
                : (_hasGigabyteGet ? "Gigabyte ACPI-WMI (Read-Only)" : "Windows Standard Sensors (Read-Only)");
        }
    }

    private bool TryInvokeGigabyteGet(string methodName, out int value)
    {
        value = 0;
        if (!_hasGigabyteGet || _gbGetPath is null || !_getMethods.TryGetValue(methodName, out var exactName))
            return false;

        try
        {
            using var mo = new ManagementObject(_gbGetPath);
            using var outParams = mo.InvokeMethod(exactName, null, null);
            if (outParams is null) return false;

            if (TryExtractNumericProperty(outParams, "Data", out value))
                return true;

            foreach (PropertyData prop in outParams.Properties)
            {
                if (prop.Value is not null && !prop.Name.StartsWith("__", StringComparison.Ordinal))
                {
                    value = Convert.ToInt32(prop.Value);
                    return true;
                }
            }
        }
        catch
        {
            // Method failed or unavailable on this BIOS revision
        }
        return false;
    }

    private bool TryInvokeGigabyteSet(string methodName, int value)
    {
        if (!_hasGigabyteSet || _gbSetPath is null || !_setMethods.TryGetValue(methodName, out var exactName))
            return false;

        try
        {
            using var mo = new ManagementObject(_gbSetPath);
            using var inParams = mo.GetMethodParameters(exactName);
            if (inParams is not null)
            {
                PropertyData? targetProp = null;
                foreach (PropertyData prop in inParams.Properties)
                {
                    if (prop.Name.Equals("Data", StringComparison.OrdinalIgnoreCase))
                    {
                        targetProp = prop;
                        break;
                    }
                    if (targetProp is null && !prop.Name.StartsWith("__", StringComparison.Ordinal))
                    {
                        targetProp = prop;
                    }
                }

                if (targetProp is not null)
                {
                    inParams[targetProp.Name] = ConvertToCimValue(value, targetProp.Type);
                }
            }

            using var _ = mo.InvokeMethod(exactName, inParams, null);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static object ConvertToCimValue(int value, CimType cimType) => cimType switch
    {
        CimType.UInt8 => (byte)Math.Clamp(value, 0, byte.MaxValue),
        CimType.SInt8 => (sbyte)Math.Clamp(value, sbyte.MinValue, sbyte.MaxValue),
        CimType.UInt16 => (ushort)Math.Clamp(value, 0, ushort.MaxValue),
        CimType.SInt16 => (short)Math.Clamp(value, short.MinValue, short.MaxValue),
        CimType.UInt32 => (uint)Math.Max(0, value),
        CimType.Boolean => value != 0,
        _ => value
    };

    private static bool TryExtractNumericProperty(ManagementBaseObject obj, string propName, out int value)
    {
        value = 0;
        try
        {
            var raw = obj[propName];
            if (raw is not null)
            {
                value = Convert.ToInt32(raw);
                return true;
            }
        }
        catch { }
        return false;
    }

    private static List<ThermalProbeReading> ReadAcpiThermalZones()
    {
        var list = new List<ThermalProbeReading>();
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT InstanceName, CurrentTemperature FROM MSAcpi_ThermalZoneTemperature");
            int idx = 0;
            foreach (ManagementObject mo in searcher.Get())
            {
                using (mo)
                {
                    if (mo["CurrentTemperature"] is null) continue;
                    double rawTenthsK = Convert.ToDouble(mo["CurrentTemperature"]);
                    double tempC = Math.Round((rawTenthsK - 2732.0) / 10.0, 1);
                    if (tempC is < 5 or > 125) continue;

                    idx++;
                    string rawName = mo["InstanceName"]?.ToString() ?? $"Zone {idx}";
                    string friendly = rawName.Contains("TZ0", StringComparison.OrdinalIgnoreCase)
                        ? $"ACPI Thermal Zone {idx}"
                        : $"Chassis Zone {idx}";

                    list.Add(new ThermalProbeReading(
                        $"probe-acpi-{idx}",
                        friendly,
                        ThermalProbeKind.Chassis,
                        tempC,
                        "Windows ACPI",
                        true));
                }
            }
        }
        catch
        {
            // MSAcpi_ThermalZoneTemperature requires admin or may not be exposed on some VMs
        }
        return list;
    }

    private static List<ThermalProbeReading> ReadStorageThermalProbes()
    {
        var list = new List<ThermalProbeReading>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\Microsoft\Windows\Storage",
                "SELECT DeviceId, Temperature FROM MSFT_StorageReliabilityCounter");

            int idx = 0;
            foreach (ManagementObject mo in searcher.Get())
            {
                using (mo)
                {
                    if (mo["Temperature"] is null) continue;
                    int tempC = Convert.ToInt32(mo["Temperature"]);
                    if (tempC is <= 5 or >= 110) continue;

                    idx++;
                    string id = mo["DeviceId"]?.ToString() ?? idx.ToString();
                    list.Add(new ThermalProbeReading(
                        $"probe-ssd-{id}",
                        $"NVMe / Storage Drive #{id}",
                        ThermalProbeKind.Storage,
                        tempC,
                        "Windows Storage",
                        true));
                }
            }
        }
        catch
        {
            // Storage reliability counters unavailable on virtual disks
        }
        return list;
    }

    public void Dispose()
    {
        // Lifecycle cleanup is handled by FanCurveEngine (restores Auto fan control when configured)
    }
}
