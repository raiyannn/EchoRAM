# EchoRAM

EchoRAM is a lightweight, portable Windows RAM optimizer and background process manager written in C# (.NET Framework 4.5, WinForms). It uses native Windows NT kernel memory APIs to clear standby caches and trim idle background working sets without touching active games or anti-cheat services.

![EchoRAM Dashboard](docs/screenshot.png)

## Download

Grab the latest standalone `EchoRAM.exe` from the **[Releases](../../releases/latest)** page.

- Single portable executable — no installer or extra DLLs required.
- Generates a default `config.json` and `EchoRAM.log` in its folder on first run.
- Place `EchoRAM.exe` in a permanent folder before enabling **Start with Windows**, since the scheduled task points to that path.

## What It Does

- **Kernel Memory Cleanup**: Queries real NT `SYSTEM_MEMORY_LIST_INFORMATION` counters (`True Free`, `Modified`, `Standby 0–7`) and flushes Standby List, Modified Page List, System File Cache, and Working Sets via native Windows APIs.
- **Auto & Idle Triggers**: Automatically clears cached RAM when True Free RAM drops critically low or your PC goes idle.
- **Zero-Stutter Game Shield**:
  - **Pre-Game & Post-Load Optimization**: Performs a full cache and background cleanup on game launch, elevates CPU priority, disables Windows 11 EcoQoS/timer throttling once per game PID (avoiding repeated handle probes on kernel anti-cheats), and reclaims minimized launcher RAM 90s after launch.
  - **Standby Starvation Guard**: Keeps True Free RAM above a safe floor (default `768 MB`) during gameplay by purging Priority-0 Standby cache with zero SSD writes and zero working-set page faults.
  - **Anti-Thrash Protection**: Protects GPU drivers (AMD Radeon / NVIDIA / Intel), `csrss` raw input, Steam Input, and major anti-cheats (EAC, BattlEye, Vanguard, ACE, GameGuard), skips tiny `< 25 MB` OS services mid-game, and automatically backs off when background apps are already lean.
- **Process Manager & Whitelist**: View top RAM-using apps, trim processes manually, and exclude apps like `Discord`, `Spotify`, or `obs64` from background trims.
- **Dashboard & Themes**: Live RAM composition bar, recent flush history, Dark/Light/System theme toggle, and `Ctrl+Alt+F` global hotkey.
- **Auto-Updates**: Checks GitHub Releases for new versions and supports 1-click self-updating.

## Requirements

- **OS**: Windows 10 or Windows 11 (64-bit)
- **Runtime**: .NET Framework 4.5 or newer (pre-installed on Windows 10/11)
- **Permissions**: Administrator privileges (required by Windows to flush NT kernel memory lists). Enabling **Start with Windows** in Settings or the tray menu registers a Task Scheduler entry (`\EchoRAM`) so it starts at logon without UAC prompts.

## Usage

1. Run `EchoRAM.exe` and accept the Administrator UAC prompt.
2. EchoRAM starts in your **System Tray**. Double-click the tray icon to open the Dashboard, or right-click for quick flush options, top RAM consumers, and auto-start controls.
3. Press `Ctrl+Alt+F` anytime to trigger an immediate flush.
4. *(Optional)* Open **Settings** in the Dashboard to enable **Start EchoRAM on Windows logon** (which also adds a Start Menu shortcut), customize thresholds, or change the hotkey.

> **Note on Windows SmartScreen:** Because `EchoRAM.exe` is an unsigned open-source binary, Windows SmartScreen may show *"Windows protected your PC"* on first launch when downloaded from the internet. Click **More info → Run anyway**.

## Project Structure

```text
├── EchoRAM.sln                  # Visual Studio solution
├── EchoRAM.csproj               # .NET Framework 4.5 project file
├── ram_icon.ico                 # Application icon
├── src/
│   ├── Program.cs               # Entry point, elevation, CLI flags, AutoStartManager
│   ├── NativeMethods.cs         # NT kernel & Win32 P/Invoke wrappers
│   ├── AppSettings.cs           # JSON configuration model & persistence
│   ├── Monitors.cs              # CPU usage monitor & global hotkey window
│   ├── UITheme.cs               # Dark theme colors & GDI+ helpers
│   ├── TrayAppContext.cs        # Tray icon, menu, background monitor, flush logic
│   ├── DashboardForm*.cs        # WinForms dashboard & views
│   ├── Setup/SetupProgram.cs    # Optional standalone auto-start setup utility
│   └── Build/BuildProgram.cs    # Optional standalone csc.exe build helper
├── LICENSE
└── README.md
```

## License

This project is licensed under the [MIT License](LICENSE).
