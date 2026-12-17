# Viper V380 Control

An ultra-lightweight, native 64-bit Windows (.NET 10 WPF + System Tray) replacement control center for the **Patriot Viper V380** USB 7.1 Gaming Headset (`VID_260D`, `PID_2002`, C-Media CM6533 / `VIPER380.sys` / `CMEFFECTAPO_VIPER380.dll`).

Zero Qt4, zero Electron, zero WebView2, zero `osConfLib.dll`, and zero Administrator privileges required for daily use.

## Root Causes Fixed vs. Stock Software

Reverse engineering `Patriot Viper V380.exe` and `osConfLib.dll` revealed why the OEM software behaves poorly:

1. **Unconditional window popup on boot**: `Startup\Patriot Viper V380.lnk` launches without flags and `main()` unconditionally calls `QWidget::showNormal()`.
2. **Settings never persist or restore**: The OEM binary embeds an `asInvoker` manifest (disabling Windows VirtualStore) while attempting to write INI files into read-only `C:\Program Files (x86)\Patriot Viper V380\modules\setting\p1.bin` (`ACCESS_DENIED`). On startup, `main.qml` also initializes all DSP modules with `isSendData = false`.
3. **Broken Magic Voice & Capture DSP**:
   - `main.qml` checks `parseInt("true") === 1` (`NaN`), always resetting Magic Voice OFF in the UI.
   - `Patriot Viper V380.exe` aborts before SET whenever `PropertyControl(GET)` returns `ERROR_FILE_NOT_FOUND` on uninitialized `FxProperties` keys.
   - Capture endpoint discovery hardcodes device index `0` instead of enumerating all active capture endpoints.
   - `VIPER380.inf` registers only `DEFAULT` streaming mode on the Capture APO, omitting `COMMUNICATIONS`, `SPEECH`, and `MEDIA` — causing Discord, Zoom, Meet, Chrome/WebRTC, and OBS to bypass Magic Voice and Xear ENC.

## Unlocked Hardware & Driver Capabilities

Inspecting `VIPER380.sys` (feature bitmask `0x003E1084`) and its `GlobalTopo` kernel streaming graph revealed **7 capabilities** already active in the driver/silicon that the OEM UI hides:

- **Zero-Latency Hardware Sidetone** (`CM6533 GlobalTopo` `Sub[1]`/`Sub[2]` -> `SUM`)
- **Xear Dynamic Bass** (Level `0..10`, Cut-off `100..400 Hz`)
- **Xear Surround Max** (Room Size `Small/Medium/Large`, Mode `Music/Gaming` or `Movie`)
- **Xear Audio Brilliant** (Level `0..6`)
- **Xear Smart Volume** (Target Level `0..100%`, `Music` / `Speech` reference)
- **Xear ENC Noise Cancellation Strength** (`8..20 dB`) + **Self-Calibration**
- **Microphone Echo** (`-12..+12 dB`)

Plus full working implementations of:
- **7.1 Virtual Surround** (`IKsControl::KsProperty` on `Xear Surround Headphone` node)
- **10-Band Equalizer** (`30 Hz..16 kHz`, `-20..+20 dB`) with live EQ curve visualizer, 12 curated presets, and built-in **Default** + **CS2** competitive profiles in `%APPDATA%\ViperV380Control\config.json`
- **Two-Way Windows Core Audio Sync** (`IAudioEndpointVolumeCallback` + `IMMNotificationClient`) — headset scroll wheel, Windows volume mixer, and external mic/speaker mute changes stay live-synced with the UI, header status badges, System Tray, and headset LEDs without echo loops
- **Live Post-APO Microphone Monitor ("Listen to this microphone")** — native zero-dependency WASAPI shared-mode Capture -> Render monitor so you can hear your processed mic in real time (Magic Voice, LoL Voices, Mic Echo, ENC) without Admin privileges and with automatic stop on exit
- **Xear Voice Clarity** (`0..6`, Noise Suppression `0..20 dB`) & **Xear Magic Voice** (`Monster`, `Cartoon`, `Male`, `Female`)
- **LoL Voices (`Voces de LOL`)** — Dedicated tab with 12 calibrated champion voice presets combining native zero-CPU C-Media Capture APO controls (`Magic Voice`, `Microphone Echo -12..+12 dB`, `ENC 8..20 dB`, and `Mic Gain`)
- **Bilingual UI (Español / English)** — Instant live language toggle in the header bar, System tab, and System Tray (persisted in `config.json`)
- **Native USB HID RGB Lighting** (`MI_03`, `G,B,R` byte order, 4-packet `FF 02/03/04/01` sequence, Constant/Streaming/Breathing/Neon/Rhythm + status indicator sync)
- **Physical Inline Button Sync** (full 16-byte Input Report `0x01`: Mic Mute `0x40`, 7.1 `0x04`, ENC `0x80`)
- **Optional UAC-Elevated VoIP Capture APO Repair** (backs up original registry value before adding `COMMUNICATIONS`/`SPEECH`/`MEDIA` modes, with one-click Restore)

## Legal & Unofficial Disclaimer

This is an independent, clean-room open-source utility developed through interoperability analysis. It does **not** redistribute any proprietary binaries, drivers, DLLs, firmware, or assets from Patriot Memory LLC, C-Media Electronics Inc., or Riot Games. All trademarks belong to their respective owners.

## Build, Test & Publish

```powershell
# Run all unit tests
dotnet test

# Run non-destructive live hardware probe against a connected Viper V380
dotnet run --project src/ViperV380.App -- --probe

# Publish ultra-lightweight single-file Release executable (uses installed .NET 10 Desktop Runtime)
dotnet publish src/ViperV380.App/ViperV380.App.csproj -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o publish
```

## CLI Flags

- `--minimized` — Start silently in the Windows System Tray and immediately apply the active saved profile.
- `--probe` — Run a read-only / non-destructive hardware check (Render, Capture, HID, 7.1 node, Sidetone, COM write+readback+restore, VoIP APO status).
- `--repair-capture-apo [--endpoint <guid>] [--backup-path <path>]` — Elevated helper to register VoIP Capture APO modes with automatic backup.
- `--restore-capture-apo [--backup-path <path>]` — Elevated helper to restore the backed-up Capture APO modes.
- `--restart-audio` — Elevated helper to restart `AudioEndpointBuilder` and `Audiosrv` so Windows reloads Capture APO processing modes.

## Architecture

- `src/ViperV380.Core` — Pure domain models, byte-exact HID & Xear APO codecs, atomic JSON profile store, Capture APO repair planner, and `HeadsetCoordinator`.
- `src/ViperV380.Hardware` — Direct Core Audio COM (`IPolicyConfigVista`, `IKsControl`, `IDeviceTopology`, `IAudioEndpointVolume`, `IAudioMeterInformation`), native Win32 HID (`SetupDi`/`HidD`/`WriteFile`/overlapped `FileStream`), and `WindowsSystemIntegration`.
- `src/ViperV380.App` — Native .NET 10 WPF dark studio console + System Tray daemon with zero browser runtime overhead.
- `tests/ViperV380.Tests` — xUnit test suite covering protocol encoding/decoding, persistence, repair planning, and coordinator orchestration.
