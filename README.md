<p align="center"><img src="logo/logo256.png" width="96" alt="Minibar logo"></p>
<h1 align="center">Minibar</h1>
<p align="center">One window to install, update and run every drink app.</p>
<p align="center"><a href="../../releases/latest"><b>Download the latest release</b></a></p>

## What's new in 3.0.4

- Logos on the Updates page no longer go missing depending on which tab you opened first.

## What's new in 3.0.3

- Minibar reads each app's version from its exe on every check, so an app that updated itself (like Blend) no longer shows an old Update button.
- The version refreshes when an app exits or its exe changes.
- Version names like v1.10.0, 1.10 and 1.10.0 BETA count as the same number.

## What's new in 3.0.1
- Smoother animations across the window, cards and tray brightness popup, with a Smooth UI switch in Settings.
- Click the Minibar logo at the top-left to collapse or expand the sidebar.
- Warm stone Light theme with sharper contrast across all accent colours, plus Ctrl+Backspace / Ctrl+Delete word editing in text boxes.

## Features
- Installs Echoa, Fizz, Juice, Pour, Pulp, Refill and Blend (beta) from GitHub in one click.
- Updates every app from its releases, with a backup and rollback.
- Start, stop and "Start with Windows" (for the apps that run in the background), plus each app's folders and logs.
- Backs up and restores every app's settings in one zip.
- Displays: brightness for every screen, night schedule, refresh rate and input switching.
- Memory page with the heaviest apps and a Clean RAM button.
- Side menu with Juice batteries and Refill's last move.
- Dark, OLED and Light themes, applied to every app at once.

## Install
From [Releases](../../releases/latest), pick one:

- **`Minibar-Setup-x.y.z.exe`**: installs just for you (no admin), with a Start menu entry and a clean uninstall.
- **`Minibar.exe`** (or the zip): portable, run it from any folder.

Both update themselves. If SmartScreen warns, click **More info > Run anyway** (the exe is unsigned). Full notes: [docs/README.txt](docs/README.txt).

## Build
C# WinForms, .NET Framework 4.8, no packages.
```
cd src
dotnet build -c Release
```
Then `dotnet build setup -c Release` for the installer. On Linux, `./build.sh` builds both into `release/`.

Tests use a temp folder and never touch your screens: build `tests/sidemenu`, `tests/minibar` and `tests/setup` with `-c Release` and run their exes.

## Third-party
- [Lexend](https://fonts.google.com/specimen/Lexend), SIL Open Font License 1.1 (`src/fonts/OFL.txt`).

## License
PolyForm Noncommercial 1.0.0: free for non-commercial use. See `LICENSE`.
