using System.Runtime.InteropServices;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;

namespace VoltDeck.App.Services;

/// <summary>
/// Queries Windows GetLastInputInfo to measure keyboard/mouse idle duration for automatic keyboard backlight timeout.
/// </summary>
public sealed class WindowsUserIdleProvider : IUserIdleTimeProvider
{
    public TimeSpan GetUserIdleDuration()
    {
        var info = new HidNative.LASTINPUTINFO
        {
            cbSize = (uint)Marshal.SizeOf<HidNative.LASTINPUTINFO>()
        };

        if (!HidNative.GetLastInputInfo(ref info))
            return TimeSpan.Zero;

        uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(elapsedMs);
    }
}
