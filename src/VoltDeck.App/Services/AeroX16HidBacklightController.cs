using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using VoltDeck.App.Native;
using VoltDeck.Core.Interfaces;
using VoltDeck.Core.Models;
using VoltDeck.Core.Services;

namespace VoltDeck.App.Services;

/// <summary>
/// Native Windows USB HID LampArray driver targeting the Gigabyte AERO X16 1-zone RGB keyboard
/// (VID 0x0414, PID 0x8104/0x8105, Usage Page 0x59 / Usage 0x01).
/// Strictly avoids Gigabyte's vendor-specific HID interfaces (0xFF00/0xFF01) to prevent firmware hangs.
/// </summary>
public sealed class AeroX16HidBacklightController : IKeyboardBacklightController
{
    private readonly object _sync = new();
    private SafeFileHandle? _handle;
    private string _devicePath = string.Empty;
    private string _deviceName = "Not detected";
    private ushort _vendorId;
    private ushort _productId;
    private ushort _featureReportLength = 10;
    private ushort _lampCount = 1;
    private RgbColor _lastEffectiveColor = RgbColor.Off;
    private bool _hostControlClaimed;
    private bool _disposed;

    public KeyboardBacklightStatus GetDeviceStatus()
    {
        lock (_sync)
        {
            if (_handle is null || _handle.IsInvalid || _handle.IsClosed)
            {
                TryDiscoverAndOpenLocked();
            }

            return new KeyboardBacklightStatus
            {
                IsDeviceConnected = _handle is { IsInvalid: false, IsClosed: false },
                DeviceName = _deviceName,
                VendorId = _vendorId,
                ProductId = _productId,
                EffectiveColor = _lastEffectiveColor
            };
        }
    }

    public OperationResult SetColor(RgbColor color, int brightnessPercent)
    {
        lock (_sync)
        {
            if (!EnsureOpenLocked())
            {
                return OperationResult.Fail(
                    "AERO X16 HID LampArray keyboard (VID 0414 / Usage Page 0x59) not detected. " +
                    "Ensure Windows Dynamic Lighting is disabled in Settings > Personalization > Dynamic Lighting.");
            }

            if (!_hostControlClaimed)
            {
                var ctrl = PadFeatureReport(LampArrayProtocol.BuildControlReport(autonomousMode: false), _featureReportLength);
                if (!HidNative.HidD_SetFeature(_handle!, ctrl, (uint)ctrl.Length))
                {
                    ResetHandleLocked();
                    return OperationResult.Fail($"Failed to claim LampArray host control (Win32 error {Marshal.GetLastWin32Error()}).");
                }
                _hostControlClaimed = true;
            }

            var update = PadFeatureReport(
                LampArrayProtocol.BuildRangeUpdateReport(color, brightnessPercent, _lampCount),
                _featureReportLength);

            if (!HidNative.HidD_SetFeature(_handle!, update, (uint)update.Length))
            {
                int err = Marshal.GetLastWin32Error();
                ResetHandleLocked();
                return OperationResult.Fail($"HID LampArray write failed (Win32 error {err}). Check that GiMATE / Windows Dynamic Lighting is not locking the device.");
            }

            _lastEffectiveColor = color.ScaleBrightness(brightnessPercent);
            return OperationResult.Ok($"Set AERO X16 keyboard backlight to {color.ToHex()} @ {Math.Clamp(brightnessPercent, 0, 100)}%.");
        }
    }

    public OperationResult TurnOff() => SetColor(RgbColor.Off, 0);

    private bool EnsureOpenLocked()
    {
        if (_handle is { IsInvalid: false, IsClosed: false })
            return true;

        return TryDiscoverAndOpenLocked();
    }

    private bool TryDiscoverAndOpenLocked()
    {
        ResetHandleLocked();
        var candidates = EnumerateLampArrayCandidates();

        // Prefer Gigabyte AERO X16 VID 0x0414 (PID 0x8104 / 0x8105), then any other LampArray device
        var selected = candidates
            .OrderByDescending(c => c.VendorId == AeroX16Spec.KeyboardVendorId && AeroX16Spec.KnownKeyboardProductIds.Contains(c.ProductId))
            .ThenByDescending(c => c.VendorId == AeroX16Spec.KeyboardVendorId)
            .FirstOrDefault();

        if (selected is null)
        {
            _deviceName = "No HID LampArray keyboard found";
            return false;
        }

        var rwHandle = HidNative.CreateFile(
            selected.Path,
            HidNative.GENERIC_READ | HidNative.GENERIC_WRITE,
            HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE,
            IntPtr.Zero,
            HidNative.OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (rwHandle.IsInvalid)
        {
            rwHandle.Dispose();
            return false;
        }

        _handle = rwHandle;
        _devicePath = selected.Path;
        _vendorId = selected.VendorId;
        _productId = selected.ProductId;
        _featureReportLength = Math.Max((ushort)10, selected.FeatureReportLength);
        _deviceName = $"{selected.ProductName} ({_vendorId:X4}:{_productId:X4})";
        _lampCount = ReadLampCountLocked();
        _hostControlClaimed = false;
        return true;
    }

    private ushort ReadLampCountLocked()
    {
        try
        {
            var buf = new byte[Math.Max(26, (int)_featureReportLength)];
            buf[0] = LampArrayProtocol.ReportIdAttributes;
            if (HidNative.HidD_GetFeature(_handle!, buf, (uint)buf.Length))
            {
                ushort count = (ushort)(buf[1] | (buf[2] << 8));
                if (count >= 1 && count <= 512) return count;
            }
        }
        catch
        {
            // Default to 1-zone AERO X16 lamp count
        }
        return 1;
    }

    private sealed record HidCandidate(
        string Path,
        ushort VendorId,
        ushort ProductId,
        ushort FeatureReportLength,
        string ProductName);

    private static List<HidCandidate> EnumerateLampArrayCandidates()
    {
        var results = new List<HidCandidate>();
        HidNative.HidD_GetHidGuid(out Guid hidGuid);

        IntPtr devInfo = SetupApiNative.SetupDiGetClassDevs(
            ref hidGuid,
            null,
            IntPtr.Zero,
            HidNative.DIGCF_PRESENT | HidNative.DIGCF_DEVICEINTERFACE);

        if (devInfo == IntPtr.Zero || devInfo == new IntPtr(-1))
            return results;

        try
        {
            uint index = 0;
            while (true)
            {
                var ifaceData = new HidNative.SP_DEVICE_INTERFACE_DATA
                {
                    cbSize = (uint)Marshal.SizeOf<HidNative.SP_DEVICE_INTERFACE_DATA>()
                };

                if (!HidNative.SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref hidGuid, index++, ref ifaceData))
                    break;

                HidNative.SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, IntPtr.Zero, 0, out uint reqSize, IntPtr.Zero);
                if (reqSize == 0) continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)reqSize);
                try
                {
                    // On x64 cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W is 8; on x86 it is 6
                    Marshal.WriteInt32(detailBuf, IntPtr.Size == 8 ? 8 : 6);
                    if (!HidNative.SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, detailBuf, reqSize, out _, IntPtr.Zero))
                        continue;

                    string? path = Marshal.PtrToStringUni(IntPtr.Add(detailBuf, 4));
                    if (string.IsNullOrWhiteSpace(path)) continue;

                    // Query-only handle (access=0) to inspect UsagePage safely before ever opening R/W
                    using var queryHandle = HidNative.CreateFile(
                        path,
                        0,
                        HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE,
                        IntPtr.Zero,
                        HidNative.OPEN_EXISTING,
                        0,
                        IntPtr.Zero);

                    if (queryHandle.IsInvalid) continue;

                    var attrs = new HidNative.HIDD_ATTRIBUTES { Size = (uint)Marshal.SizeOf<HidNative.HIDD_ATTRIBUTES>() };
                    if (!HidNative.HidD_GetAttributes(queryHandle, ref attrs)) continue;

                    if (!HidNative.HidD_GetPreparsedData(queryHandle, out IntPtr preparsed)) continue;
                    try
                    {
                        if (HidNative.HidP_GetCaps(preparsed, out var caps) < 0) continue;

                        // Strictly enforce LampArray usage page 0x59 / usage 0x01 and reject 0xFF00/0xFF01
                        if (!LampArrayProtocol.IsSafeLampArrayInterface(caps.UsagePage, caps.Usage))
                            continue;

                        string prodName = ReadProductString(queryHandle) ?? "HID LampArray Keyboard";
                        results.Add(new HidCandidate(
                            path,
                            attrs.VendorID,
                            attrs.ProductID,
                            caps.FeatureReportByteLength,
                            prodName));
                    }
                    finally
                    {
                        HidNative.HidD_FreePreparsedData(preparsed);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            SetupApiNative.SetupDiDestroyDeviceInfoList(devInfo);
        }

        return results;
    }

    private static string? ReadProductString(SafeFileHandle handle)
    {
        var buf = new byte[256];
        if (!HidNative.HidD_GetProductString(handle, buf, (uint)buf.Length))
            return null;

        return Encoding.Unicode.GetString(buf).TrimEnd('\0');
    }

    private static byte[] PadFeatureReport(byte[] payload, ushort reportByteLength)
    {
        int targetLen = Math.Max(payload.Length, (int)reportByteLength);
        if (payload.Length == targetLen) return payload;
        var padded = new byte[targetLen];
        Array.Copy(payload, padded, payload.Length);
        return padded;
    }

    private void ResetHandleLocked()
    {
        _handle?.Dispose();
        _handle = null;
        _hostControlClaimed = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_sync)
        {
            ResetHandleLocked();
        }
    }
}
