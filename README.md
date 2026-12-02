# Minibar

One window for the drink apps: **Echoa**, **Fizz**, **Juice**, **Pour** and **Pulp**.

- See which apps are running and for how long, start or stop them, and switch "Start with Windows" on or off.
- Open each app's folder, data folder or log.
- Updates page: checks each app's GitHub releases and updates it in one click (with a backup and rollback).
- Back up and restore every app's settings in one zip.
- Install button: anything not on this PC installs from GitHub in one click (so new users only need Minibar).
- Fizz notice: what Fizz needs installed (PawnIO) and the anti-cheat note, with download links.
- Tray brightness fixes (new in 2.5.1): first tray click updates live without sticking on "Reading brightness...", stays cleanly above the Windows 11 taskbar (including auto-hide), and can be dragged anywhere (double-click the header to reset).
- More display controls (new in 2.5.0): an arrow next to a monitor's input pill opens Contrast, Sharpness and Color preset for monitors that support them, read only when you open it.
- Night schedule, Dim now and Sync brightness (new in 2.4.0): dims every screen to your night level on a timer, one click Dim now, and one slider (or the laptop's brightness keys) for all screens. Plus Hz and input switchers per monitor, Update all, and Apply theme to all apps.
- Brightness slider in the tray (new in 2.3.0, off by default): a tray icon that opens a small slider per screen, and Minibar can start with Windows hidden in the tray.
- Memory page (new in 2.2.0): RAM in use, the 10 apps using the most memory with a Close button each, and a Clean RAM button (one admin prompt, shows how much was really freed).
- Theme (new in 2.1.1, warmed up in 2.3.1): Dark (default), OLED (pure black) or Light (warm rose-clay light), switched live in Settings, title bar included.
- Displays page (new in 2.1.0): every screen's real name, resolution, scale and refresh rate, with a brightness slider (WMI for a laptop screen, DDC/CI for external monitors).
- Side menu (new in 1.9.0): device batteries from Juice, Refill's last move with Undo and Pause, an update card with Update all, and a count on the Updates tab.

## Install

From [Releases](../../releases), pick one:

- **`Minibar-Setup-x.y.z.exe`**: installs Minibar just for you (no admin) into `%LOCALAPPDATA%\Programs\Minibar`, with a Start menu entry and a clean uninstall in Installed apps.
- **`Minibar.exe`** (or `Minibar-x.y.z.zip`): portable, run it from any folder.

Both update themselves from here (Minibar downloads the zip). If SmartScreen appears: More info > Run anyway (it isn't signed).

Full notes: [docs/README.txt](docs/README.txt)

## Build

C# WinForms, .NET Framework 4.8, no packages.

```
cd src
dotnet build -c Release
```

The setup carries the built Minibar.exe inside it, so build `src` first, then `dotnet build setup -c Release`.
On Linux, `./build.sh` does both and writes the release files (zip, setup, exe) into `release/`.

Tests (all safe to run on Windows: they use a temp folder and never touch your screens): build `tests/sidemenu`, `tests/minibar` and `tests/setup` with `-c Release`, then run `SideMenuTests.exe` (add `render <folder>` for pictures), `MinibarTests.exe` and `SetupTests.exe` from their `bin\Release\net48` folders.

## Third-party

- **Lexend** (Medium and Bold), the font Minibar uses, built into Minibar.exe and the setup. Copyright 2018 The Lexend Project Authors, licensed under the [SIL Open Font License 1.1](src/fonts/OFL.txt). From [Google Fonts](https://fonts.google.com/specimen/Lexend).

## License
PolyForm Noncommercial License 1.0.0: free to use, copy and change for non-commercial purposes, not for selling or other commercial use. See `LICENSE`. Lexend keeps its own license (see above).
