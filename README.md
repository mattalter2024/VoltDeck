# VoltDeck — Lightweight Control Center for Gigabyte AERO X16

**VoltDeck** is a lightweight, zero-bloat Windows 10/11 control center tailored for the **Gigabyte AERO X16** (EG61H / EG64H — AMD Ryzen AI 300 + NVIDIA RTX 5050/5060/5070 85 W TGP + 16" 165 Hz IPS + 76 Wh battery + 1-zone RGB keyboard), designed as a clean, transparent alternative to heavy OEM software like Gigabyte GiMATE.

> **Inspired by [G-Helper](https://github.com/seerge/g-helper)** — huge credit to [@seerge](https://github.com/seerge) and the [G-Helper](https://g-helper.com/) project for proving that gaming laptop control centers can be fast, native, respectful of user settings, and free of background bloat.

---

## Key Features

- **First-Run Hardware & Platform Pre-Check**
  - Runs automatically on first launch (or anytime via `--precheck` or **AERO X16 Extras**) to confirm your laptop platform (`GIGABYTE AERO X16`), AMD Ryzen AI 300 CPU family, Administrator elevation, Memory Integrity (`HVCI`), `ryzenadj.exe` availability, Hybrid GPU safety, NVIDIA NVML/`nvidia-smi`, display refresh modes, HID LampArray keyboard, and competing GiMATE services.
  - Locks CPU/GPU tuning until you explicitly confirm the detected hardware, and automatically re-prompts if your hardware changes.
- **GPU Control & Safe Discrete GPU Disabling (`Eco` Mode)**
  - **Eco (dGPU Off)**: Disables the discrete RTX GPU at the Windows PnP device level (`SetupAPI` / `CfgMgr32` `DICS_DISABLE`) so only the integrated Radeon 860M/890M runs (~0 W dGPU drain).
  - **Standard (Hybrid / Optimus)** & **Performance**: Re-enables the dGPU, reads live NVIDIA temperature/power/utilization via `nvidia-smi`, and supports NVIDIA TGP capping calibrated to the AERO X16's `35–85 W` thermal envelope.
  - **Black-Screen Guardrail**: Verifies an active integrated GPU before allowing dGPU disablement (protects against BIOS Discrete-Only MUX black screens).
- **Live Fan Status, Temperature Probes & Interactive Fan Curves**
  - **Dual-Fan Telemetry & Control (Zero Kernel Driver)**: Talks directly to Gigabyte's native ACPI-WMI interface (`root\WMI` `GB_WMIACPI_Get` / `GB_WMIACPI_Set`) for live CPU & GPU fan RPM, duty cycle %, and safe `0..229` fan duty control (`Auto`, `Silent`, `Balanced`, `Turbo 100%`, and `Custom Curve`).
  - **Multi-Sensor Temperature Probes**: Live color-coded thermal probes for **CPU Package** (`GB_WMIACPI` / Windows ACPI), **NVIDIA dGPU Core** (`nvml.dll`, automatically skipped in Eco mode so the dGPU stays asleep), **NVMe Storage Drives** (`MSFT_StorageReliabilityCounter`), **ACPI Chassis Thermal Zones**, and **Battery Pack**.
  - **Interactive G-Helper-Style Curve Editor**: Drag 6 control points independently for CPU and GPU fans (or link them) with live temperature crosshairs, configurable ramp-down hysteresis (`0–5 °C`), hard high-temperature safety floors (`≥ 85%` at `92 °C` CPU / `86 °C` GPU; `100%` at `95 °C` / `89 °C`), and **automatic BIOS Auto-Fan restoration on exit**.
- **Display Power Control (16" 1600p 165 Hz Panel)**
  - Instant refresh rate switching (`ChangeDisplaySettingsEx` — `165 Hz` on AC → `60 Hz` on Battery).
  - Internal panel brightness control via WMI (`WmiMonitorBrightnessMethods`).
  - Separate AC & Battery display sleep timeouts (`PowrProf`) + one-click **Turn Display Off Now**.
- **AERO X16 1-Zone Keyboard RGB & Idle Timeout (Native HID LampArray)**
  - Talks directly to the AERO X16 keyboard (`VID 0x0414`, `PID 0x8104` / `0x8105`) over standard Microsoft HID LampArray (`Usage Page 0x59 / Usage 0x01`) — **strictly avoids** Gigabyte's vendor channels (`0xFF00` / `0xFF01`) that can hang keyboard firmware.
  - Modes: `Off`, `Static` (10 curated swatches + full RGB picker), `Breathing`, `Rainbow`, and **`GPU Status`** (Emerald = Eco/dGPU Off, Cyan = Standard, Coral = Performance).
  - Separate AC & Battery **Idle Backlight Timeout** (`GetLastInputInfo`) that wakes immediately on keypress/mouse input, plus wake-from-sleep restore and global hotkeys (`Ctrl+Alt+K`, `Ctrl+Alt+Up/Down`).
- **Safe AMD Ryzen CPU Undervolting & NVIDIA RTX VF/Clock Tuning**
  - **AMD Ryzen AI 300**: Clamped negative **Curve Optimizer undervolting (`0` down to `-30`, positive overvolting blocked)** + `SPL` / `sPPT` TDP limits (`15–54 W`) + `Tctl` thermal target (`75–95 °C`) via `ryzenadj.exe`, plus native Windows **CPU Boost Policy** (`PowrProf`, works even with HVCI enabled).
  - **NVIDIA RTX 50-Series**: Clamped core (`-150..+175 MHz`) and GDDR7 memory (`0..+500 MHz`) VF offsets via official `nvml.dll`, plus optional peak core clock cap (`nvidia-smi -lgc 300,<MHz>`). Automatically skipped when the dGPU is off in `Eco` mode.
  - **BSOD Crash-Guard**: Persists a safety guard before applying custom undervolts/offsets; if a crash occurs before you click **Mark Stable** or exit cleanly, VoltDeck automatically disables custom undervolting on next launch.
- **On-Power (AC) & Off-Power (Battery) Profiles + GiMATE Service Stopper**
  - Automatic AC ↔ Battery profile switching (including per-profile **Fan Mode**) with **Manual Override Protection**, **Low Battery Guard** (`≤ 20%`), and a G-Helper-inspired **Stop & Disable GiMATE Services** panel.

---

## Quick Start (Windows 10 / 11 x64)

1. Download **`VoltDeck.exe`** (Standalone — no runtime needed) or **`VoltDeck-AeroX16-Lite-win-x64.zip`** (requires [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)) from [Releases](../../releases).
2. *(Recommended)* Disable **Windows Dynamic Lighting** (`Settings → Personalization → Dynamic Lighting`) and stop competing GiMATE services from VoltDeck's **AERO X16 Tools** tab.
3. *(Optional for AMD Curve Optimizer & TDP)* Place `ryzenadj.exe` from [RyzenAdj](https://github.com/FlyGoat/RyzenAdj) next to `VoltDeck.exe`.
4. Run **`VoltDeck.exe`** and confirm your hardware in the **First-Run Hardware Pre-Check**:
   - `VoltDeck.exe --minimized` — Start silently in the system tray.
   - `VoltDeck.exe --simulate` — Safe **AERO X16 Simulation Mode** (preview all controls, fan curves, and thermal probes without touching hardware).
   - `VoltDeck.exe --precheck` — Force the Hardware Pre-Check dialog on startup.

---

## Building & Testing from Source

```bash
# Run all 47 xUnit tests (Linux, macOS, or Windows)
dotnet test

# Build compact single-file Windows x64 executable (requires .NET 8 Desktop Runtime)
dotnet publish src/VoltDeck.App/VoltDeck.App.csproj -c Release -r win-x64 \
  -p:SelfContained=false -p:PublishSingleFile=true -o dist/single-lite

# Build standalone self-contained Windows x64 executable (no runtime required)
dotnet publish src/VoltDeck.App/VoltDeck.App.csproj -c Release -r win-x64 \
  --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -o dist/standalone
```

---

## Credits & Inspiration

VoltDeck would not exist without the incredible open-source hardware control community:

- **[G-Helper](https://github.com/seerge/g-helper)** by **[@seerge](https://github.com/seerge)** ([g-helper.com](https://g-helper.com/)) — Primary architectural and UX inspiration for VoltDeck's lightweight tray-first design, Eco/Standard/Performance GPU switching, automatic AC/Battery refresh-rate & keyboard-timeout profiles, safe AMD/NVIDIA tuning layers, and OEM background service stopper.
- **[AeroLED](https://github.com/Boberek2005/aeroled)** & **[Gigabyte-Gaming-A16-Linux-KB-Drivers](https://github.com/Luminous418/Gigabyte-Gaming-A16-Linux-KB-Drivers)** — Community documentation of the Gigabyte AERO X16 / A16 USB HID LampArray interface (`0414:8104`, Usage Page `0x59`), RGB-scaled brightness quirk, and firmware safety precautions around vendor channels `0xFF00`/`0xFF01`.
- **[RyzenAdj](https://github.com/FlyGoat/RyzenAdj)** — Open-source AMD Ryzen mobile SMU tuning CLI supported by VoltDeck's clamped Safe Tuning panel.

See also [docs/GIMATE_REVIEW.md](docs/GIMATE_REVIEW.md) for a detailed review of Gigabyte GiMATE and why VoltDeck was designed this way.

## Disclaimer & License

Unofficial open-source project, not affiliated with or endorsed by GIGABYTE, AMD, NVIDIA, or ASUS/G-Helper. Hardware power/voltage/clock controls are used at your own risk. Released under the [MIT License](LICENSE).
