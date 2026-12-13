# X23Tray — battery and settings indicator for EWEADN X23 series mice

**English** · [Русский](README.ru.md)

[![release](https://img.shields.io/github/v/release/akdengi/X23Tray?display_name=tag)](https://github.com/akdengi/X23Tray/releases/latest)
[![license](https://img.shields.io/github/license/akdengi/X23Tray)](LICENSE)

A Windows tray icon with the battery level of an EWEADN X23 Pro mouse (2.4 GHz dongle or
cable), plus a menu for the DPI step and polling rate. One C# file, built with the compiler
that ships with Windows — nothing to install.

Icons at 32 px and at the real 16 px tray size: 100%, 64%, 33%, 9%, charging, offline.

![100%](icons/32_100.png) ![64%](icons/32_64.png) ![33%](icons/32_33.png) ![9%](icons/32_9.png) ![charging](icons/32_chg.png) ![offline](icons/32_off.png)

![100%](icons/16_100.png) ![64%](icons/16_64.png) ![33%](icons/16_33.png) ![9%](icons/16_9.png) ![charging](icons/16_chg.png) ![offline](icons/16_off.png)

## What it shows

- The icon is a mouse with a small battery under it, so it is easy to tell apart from other
  tray icons. The battery fills from left to right with the charge, the colour follows the level
  (green, orange up to 40%, red at the threshold from the settings). ⚡ while charging; all grey
  when the dongle is missing or the mouse sleeps or is switched off. The exact percentage is in
  the tooltip and the menu.
- Tooltip with battery, connection (2.4 GHz, cable or Bluetooth), current DPI step and polling rate.
- A balloon warning on low battery (once per discharge).
- Refreshes every 30 seconds, on a left click and from the menu. If the mouse disappears the
  icon turns grey and recovers when the mouse is back.

## Menu

- Battery, connection (2.4 GHz dongle, cable or Bluetooth), current DPI step, polling rate.
  The connection is told the same way as in the EWEADN web utility: dongle `04F3:026F`, cable
  `04F3:026E`, Bluetooth — by the Bluetooth HID path in Windows. If several are present (say, the
  dongle is plugged in while the mouse is on the cable), the one the mouse answers on is used. Plugging the cable in or out
  switches the icon within a couple of seconds, no Refresh needed, and a short balloon
  says which connection is now used. Over Bluetooth the mouse starts answering about
  10 seconds after the switch (the BLE link needs that long); meanwhile the tooltip says
  "connecting over Bluetooth…" and the icon keeps the last state.
- **DPI step** — 1…6 (the table from the settings), sent to the mouse on selection.
- **Polling rate** — 125…8000 Hz, only the values the mouse supports.
- **Other settings — EWEADN web utility** — buttons, lighting, sleep, LOD and macros live in
  the official E-HUB utility, which opens in Chrome or Edge.
- **Run at Windows sign-in** — autostart via `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.
- **Open the settings file**, **Refresh** (ask the mouse for its state right now), **Language**,
  **Updates**, **Exit**. A second instance does not start.

## Updates

Starting with 0.0.3, X23Tray checks the [latest release](https://github.com/akdengi/X23Tray/releases/latest)
a minute after start and then every 6 hours. When a newer version is out, a balloon appears and
the menu gets **Install version …** at the top. Installing downloads `X23Tray.exe` from the
release, checks its SHA-256 against GitHub and its assembly name and version, puts it in place of
the running file (the old one is kept as `X23Tray.exe.old` until the new one starts) and restarts.
Settings and autostart stay as they are. If the folder is not writable (for example
`Program Files`), the release page opens instead.

The **Updates** submenu shows the installed version and has **Check now**, **Check automatically**
(the `updates=` line in the settings file) and **Releases page**. Versions 0.0.1 and 0.0.2 have
no updater: replace `X23Tray.exe` by hand once.

## Supported models

Tested on the **X23 Pro**. The X23 and X23 SE are configured by the same EWEADN web utility
(Elan `04F3` HID, interface `mi_01`, collections `COL03`/`COL04`), and this application now follows
that utility instead of hard-coded X23 Pro IDs, so they are expected to work. To check your mouse:

```bat
X23Status.exe --status
```

If it prints a `pid=` line followed by `link=1 … battery=` — the model is supported. If it prints
`no status report`, the protocol of that model differs; please open an issue with the full output.

## Languages

The interface speaks Russian, English, Simplified Chinese, German, Spanish, French and Italian.
Pick the language in the menu (**Language**), or set `lang=` in the settings file; by default the
language of Windows is used. All strings live in one table (`class L` in `X23Tray.cs`), so adding
another language is a few lines.

## Build and run

Needs 64-bit Windows 10/11 and .NET Framework 4.x (present by default).

```bat
build.cmd
```

The version from the `VERSION` file is embedded into both executables
(Explorer → Properties → Details).

- `X23Tray.exe` — the application itself, no console window;
- `X23Status.exe` — the same program in console mode, for diagnostics.

Run `X23Tray.exe`. Autostart is a menu item, or drop a shortcut into
`%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup`. Ready-made builds are on the
[Releases](https://github.com/akdengi/X23Tray/releases) page.

## Settings

`%APPDATA%\X23Tray\settings.ini` is created on the first run, comments in the current UI language:

```ini
dpi=800,1600,2400,3200,6400,12000
lowbattery=15
lang=
# Check GitHub for updates every 6 hours: 1 — yes, 0 — no
updates=1
```

The mouse does not store DPI values, only the step number, so the table lives in the file and is
sent to the mouse as a whole whenever a step is picked. It must match the EWEADN web utility.

## Releases

Releases are built by GitHub Actions ([release.yml](.github/workflows/release.yml)) on `windows-latest`
when a `v*` tag is pushed. Bump `VERSION`, commit, then tag with the release notes as the tag message:

```bat
git tag -a v0.0.4 -m "What's new …"
git push origin main v0.0.4
```

The workflow checks that the tag matches `VERSION`, builds with `build.cmd`, checks the version of
both exe files and the translation table, and creates the release with `X23Tray.exe` and
`X23Status.exe` (if the release already exists, it only replaces the files). The tag must match
`VERSION` and the file must be called `X23Tray.exe`, otherwise the updater will not install it.
Running the workflow by hand (Actions → release → Run workflow) only builds and checks; the exe
files are in the run's artifacts.

## Command line

```bat
X23Status.exe --status                 :: mouse state in one line
X23Status.exe --status --rate 1        :: state and switch to rate code 1 (1000 Hz)
X23Status.exe --test                   :: check the translation table
X23Status.exe --check-update           :: installed and latest version on GitHub
X23Tray.exe --render C:\temp\icons     :: draw the 16/20/24/32 px icons for review (creates the folder)
```

## How it works

The protocol was taken from the official EWEADN web utility at hub.eweadn.cn and talks to the
`mi_01` HID interface:

| | |
|---|---|
| 2.4 GHz dongle | `VID_04F3&PID_026F&MI_01`, collections `COL03` (input reports) and `COL04` (feature) |
| Cable | `VID_04F3&PID_026E&MI_01` |
| Status | input report 4: link, DPI step number, rate, battery, charge state, max rate, sensor type; requested with `GetFeature(5)` on `COL04` |
| Command | `SetFeature(6)` on `COL04`: `[cmd, seq, 1, checksum, data…, padding]`, confirmed by `GetFeature(6)` with byte 1 == 1; up to 3 attempts |
| Checksum | `6 + sum of bytes`, excluding position 3 |
| Polling rate | command 4, code: 8→125, 4→250, 2→500, 1→1000, 17→2000, 18→4000, 20→8000 Hz |
| DPI | command 2, X axis (2) and Y axis (18) separately: step, step mask, 8 little/big-endian pairs with the code `value/step − 1`; step 50 DPI (100 for sensor 17), ceiling 12000/26000/30000 by sensor type |

## Limitations

- The protocol is closed and was reverse-engineered from the web utility: a new firmware or a
  different hardware revision may break it — the program then simply shows "–".
- The DPI table and the low-battery threshold are set by hand and must match the web utility.
- The application makes no network calls; the only network action is opening the official
  EWEADN utility page in the browser from the menu.

## License

[MIT](LICENSE) © 2026 akdengi
