using VoltDeck.Core.Models;

namespace VoltDeck.Core.Services;

public sealed record GpuDisableValidation(
    bool CanDisable,
    GpuAdapterInfo? TargetDiscreteGpu,
    GpuAdapterInfo? FallbackIntegratedGpu,
    string Reason);

/// <summary>
/// Prevents black-screen hazards by verifying that a healthy integrated GPU is active
/// before allowing VoltDeck to disable a discrete GPU via Windows PnP.
/// </summary>
public static class GpuSafetyPolicy
{
    public static GpuRole ClassifyRole(string? name, string? pnpDeviceId)
    {
        var n = (name ?? string.Empty).ToUpperInvariant().Replace("(TM)", string.Empty).Replace("(R)", string.Empty);
        var id = (pnpDeviceId ?? string.Empty).ToUpperInvariant();

        // NVIDIA GPUs in laptops/desktops are discrete GPUs
        if (n.Contains("NVIDIA") || n.Contains("GEFORCE") || n.Contains("RTX") || n.Contains("GTX") ||
            n.Contains("QUADRO") || id.Contains("VEN_10DE"))
        {
            return GpuRole.Discrete;
        }

        // Intel discrete Arc A/B-series vs integrated UHD/Iris/Arc Graphics
        if (n.Contains("INTEL") || id.Contains("VEN_8086"))
        {
            if (n.Contains("ARC A") || n.Contains("ARC B") || n.Contains("ARC PRO"))
                return GpuRole.Discrete;
            return GpuRole.Integrated;
        }

        // AMD: discrete RX / Radeon Pro / FirePro vs integrated APU ("Radeon(TM) Graphics", "Radeon 780M/880M/890M", "Vega")
        if (n.Contains("AMD") || n.Contains("RADEON") || id.Contains("VEN_1002"))
        {
            if (n.Contains("RX ") || n.Contains("RADEON PRO") || n.Contains("FIREPRO") || n.Contains("W6") || n.Contains("W7"))
                return GpuRole.Discrete;
            return GpuRole.Integrated;
        }

        // Virtual / software adapters
        if (n.Contains("MICROSOFT BASIC") || n.Contains("PARSEC") || n.Contains("VIRTUAL"))
            return GpuRole.Unknown;

        return GpuRole.Unknown;
    }

    public static string DetectVendor(string? name, string? pnpDeviceId)
    {
        var n = (name ?? string.Empty).ToUpperInvariant();
        var id = (pnpDeviceId ?? string.Empty).ToUpperInvariant();

        if (n.Contains("NVIDIA") || id.Contains("VEN_10DE")) return "NVIDIA";
        if (n.Contains("AMD") || n.Contains("RADEON") || id.Contains("VEN_1002")) return "AMD";
        if (n.Contains("INTEL") || id.Contains("VEN_8086")) return "Intel";
        return "Other";
    }

    public static GpuDisableValidation EvaluateDisableDiscreteGpu(IReadOnlyList<GpuAdapterInfo> adapters)
    {
        var discreteGpus = adapters.Where(a => a.Role == GpuRole.Discrete).ToList();
        if (discreteGpus.Count == 0)
        {
            return new GpuDisableValidation(
                false,
                null,
                null,
                "No discrete GPU was detected on this system.");
        }

        var targetDgpu = discreteGpus.FirstOrDefault(g => g.IsEnabled) ?? discreteGpus[0];

        var enabledIntegrated = adapters.FirstOrDefault(a => a.Role == GpuRole.Integrated && a.IsEnabled);
        if (enabledIntegrated is null)
        {
            var disabledIntegrated = adapters.FirstOrDefault(a => a.Role == GpuRole.Integrated);
            var hint = disabledIntegrated is not null
                ? $"Integrated GPU '{disabledIntegrated.Name}' is currently disabled. Enable it before disabling the discrete GPU."
                : "No active integrated GPU was found (system may be in BIOS Discrete-Only MUX mode or desktop single-GPU mode). Switch MUX to Hybrid/Optimus first to avoid a black screen.";

            return new GpuDisableValidation(false, targetDgpu, null, hint);
        }

        if (targetDgpu.IsPrimaryDisplayOutput && !enabledIntegrated.IsPrimaryDisplayOutput && adapters.Count(a => a.IsEnabled) <= 1)
        {
            return new GpuDisableValidation(
                false,
                targetDgpu,
                enabledIntegrated,
                $"'{targetDgpu.Name}' is currently the sole active display output and cannot be safely disabled.");
        }

        return new GpuDisableValidation(
            true,
            targetDgpu,
            enabledIntegrated,
            $"Safe to disable '{targetDgpu.Name}'; display remains driven by '{enabledIntegrated.Name}'.");
    }
}
