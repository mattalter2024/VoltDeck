using System.Runtime.InteropServices;

namespace VoltDeck.App.Native;

/// <summary>
/// Dynamic loader for NVIDIA's official signed driver library (nvml.dll) to apply safe
/// GPU core and memory VF-curve clock offsets without any third-party kernel driver.
/// </summary>
internal static class NvmlNative
{
    private const int NVML_SUCCESS = 0;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlInitV2Delegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlShutdownDelegate();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetHandleByIndexV2Delegate(uint index, out IntPtr device);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceSetGpcClkVfOffsetDelegate(IntPtr device, int offsetMHz);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceSetMemClkVfOffsetDelegate(IntPtr device, int offsetMHz);

    private const uint NVML_TEMPERATURE_GPU = 0;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetTemperatureDelegate(IntPtr device, uint sensorType, out uint tempC);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetPowerUsageDelegate(IntPtr device, out uint milliwatts);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int NvmlDeviceGetFanSpeedDelegate(IntPtr device, out uint speedPercent);

    private static readonly string[] SearchPaths =
    [
        "nvml.dll",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvml.dll"),
        @"C:\Program Files\NVIDIA Corporation\NVSMI\nvml.dll"
    ];

    public static bool IsAvailable()
    {
        if (!TryLoadLibrary(out IntPtr lib)) return false;
        try
        {
            return NativeLibrary.TryGetExport(lib, "nvmlInit_v2", out _) &&
                   NativeLibrary.TryGetExport(lib, "nvmlDeviceSetGpcClkVfOffset", out _);
        }
        finally
        {
            NativeLibrary.Free(lib);
        }
    }

    public static bool TryReadGpuTelemetry(out int? temperatureC, out double? powerWatts, out int? fanPercent)
    {
        temperatureC = null;
        powerWatts = null;
        fanPercent = null;

        if (!TryLoadLibrary(out IntPtr lib))
            return false;

        try
        {
            if (!TryGetExport<NvmlInitV2Delegate>(lib, "nvmlInit_v2", out var init) ||
                !TryGetExport<NvmlShutdownDelegate>(lib, "nvmlShutdown", out var shutdown) ||
                !TryGetExport<NvmlDeviceGetHandleByIndexV2Delegate>(lib, "nvmlDeviceGetHandleByIndex_v2", out var getHandle))
            {
                return false;
            }

            if (init() != NVML_SUCCESS)
                return false;

            try
            {
                if (getHandle(0, out IntPtr device) != NVML_SUCCESS)
                    return false;

                bool any = false;
                if (TryGetExport<NvmlDeviceGetTemperatureDelegate>(lib, "nvmlDeviceGetTemperature", out var getTemp) &&
                    getTemp(device, NVML_TEMPERATURE_GPU, out uint rawTemp) == NVML_SUCCESS &&
                    rawTemp > 0 && rawTemp < 130)
                {
                    temperatureC = (int)rawTemp;
                    any = true;
                }

                if (TryGetExport<NvmlDeviceGetPowerUsageDelegate>(lib, "nvmlDeviceGetPowerUsage", out var getPower) &&
                    getPower(device, out uint mw) == NVML_SUCCESS)
                {
                    powerWatts = mw / 1000.0;
                    any = true;
                }

                if (TryGetExport<NvmlDeviceGetFanSpeedDelegate>(lib, "nvmlDeviceGetFanSpeed", out var getFan) &&
                    getFan(device, out uint pct) == NVML_SUCCESS &&
                    pct <= 100)
                {
                    fanPercent = (int)pct;
                    any = true;
                }

                return any;
            }
            finally
            {
                shutdown();
            }
        }
        catch
        {
            return false;
        }
        finally
        {
            NativeLibrary.Free(lib);
        }
    }

    public static bool TrySetClockOffsets(int coreOffsetMHz, int memOffsetMHz, out string message)
    {
        if (!TryLoadLibrary(out IntPtr lib))
        {
            message = "NVIDIA NVML library (nvml.dll) was not found. Ensure NVIDIA drivers are installed.";
            return false;
        }

        try
        {
            if (!TryGetExport<NvmlInitV2Delegate>(lib, "nvmlInit_v2", out var init) ||
                !TryGetExport<NvmlShutdownDelegate>(lib, "nvmlShutdown", out var shutdown) ||
                !TryGetExport<NvmlDeviceGetHandleByIndexV2Delegate>(lib, "nvmlDeviceGetHandleByIndex_v2", out var getHandle) ||
                !TryGetExport<NvmlDeviceSetGpcClkVfOffsetDelegate>(lib, "nvmlDeviceSetGpcClkVfOffset", out var setCore) ||
                !TryGetExport<NvmlDeviceSetMemClkVfOffsetDelegate>(lib, "nvmlDeviceSetMemClkVfOffset", out var setMem))
            {
                message = "Installed NVIDIA driver NVML does not export VF clock offset functions.";
                return false;
            }

            if (init() != NVML_SUCCESS)
            {
                message = "nvmlInit_v2 failed (discrete GPU may be sleeping or disabled).";
                return false;
            }

            try
            {
                if (getHandle(0, out IntPtr device) != NVML_SUCCESS)
                {
                    message = "Could not acquire NVIDIA GPU handle #0.";
                    return false;
                }

                int rcCore = setCore(device, coreOffsetMHz);
                int rcMem = setMem(device, memOffsetMHz);

                if (rcCore != NVML_SUCCESS || rcMem != NVML_SUCCESS)
                {
                    message = $"NVML rejected offsets (core code={rcCore}, mem code={rcMem}). Run as Administrator and verify dGPU is active.";
                    return false;
                }

                message = $"Applied NVIDIA VF offsets via NVML: Core {coreOffsetMHz:+#;-#;0} MHz, Memory {memOffsetMHz:+#;-#;0} MHz.";
                return true;
            }
            finally
            {
                shutdown();
            }
        }
        catch (Exception ex)
        {
            message = $"NVML tuning error: {ex.Message}";
            return false;
        }
        finally
        {
            NativeLibrary.Free(lib);
        }
    }

    private static bool TryLoadLibrary(out IntPtr handle)
    {
        foreach (var path in SearchPaths)
        {
            if (NativeLibrary.TryLoad(path, out handle))
                return true;
        }
        handle = IntPtr.Zero;
        return false;
    }

    private static bool TryGetExport<T>(IntPtr lib, string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? fn) where T : Delegate
    {
        if (NativeLibrary.TryGetExport(lib, name, out IntPtr ptr))
        {
            fn = Marshal.GetDelegateForFunctionPointer<T>(ptr);
            return true;
        }
        fn = null;
        return false;
    }
}
