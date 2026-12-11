namespace VoltDeck.Core.Models;

/// <summary>
/// Controls discrete GPU availability and power priority.
/// </summary>
public enum GpuMode
{
    /// <summary>
    /// Disables the discrete GPU at the Windows PnP device level so only the integrated GPU runs (~0W dGPU draw).
    /// </summary>
    Eco = 0,

    /// <summary>
    /// Enables the discrete GPU in standard Windows Hybrid / Optimus mode.
    /// </summary>
    Standard = 1,

    /// <summary>
    /// Enables the discrete GPU with high-performance power settings and configured AC wattage limit.
    /// </summary>
    Performance = 2
}

public enum GpuRole
{
    Unknown = 0,
    Integrated = 1,
    Discrete = 2
}

public enum PowerSource
{
    Unknown = 0,
    OnBattery = 1,
    PluggedIn = 2
}

public enum WindowsPowerPlan
{
    PowerSaver = 0,
    Balanced = 1,
    HighPerformance = 2
}
