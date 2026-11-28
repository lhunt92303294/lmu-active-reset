# LMU Active Reset  v0.11.4

A Windows app for **Le Mans Ultimate**: save the state of your car in an **offline** session and jump back to it with
one key or wheel button, so you can practise the same corner or sector again and again. With sounds, an attempt timer
and practice log, saved checkpoints for another day and a small status overlay on top of the game.

- **Offline only.** Active Reset works in offline sessions with LMU started without Easy Anti-Cheat, and refuses while
  Easy Anti-Cheat is loaded. Only your own car is reset.
- **Two reset engines, picked by the app:** the *exact restore* drives the reset module of
  [Sector](https://github.com/sector-lmu/Sector) by illandiii (MIT) on the LMU build it supports; on other builds the
  *position restore* uses the reset engine of Inactive Reset by Kyraws (MIT). Only one engine ever runs at a time.
- Shared privately. Not for public release (see *Licence*).

## Download and install

No building needed: every version is ready to install on the **[Releases](../../releases/latest)** page.

1. Open the latest release and download **`LMU Active Reset Setup <version>.exe`** under *Assets*.
2. Run it and press **Install**. It installs for your Windows user only (no administrator rights), adds a Start menu
   shortcut and an uninstaller under *Windows Settings → Apps*.
3. Windows may say "Windows protected your PC" because the setup is not code-signed: **More info → Run anyway**.

To update, run the setup of a newer release - your settings and saved checkpoints are kept. Runs on any 64-bit
Windows 10/11 PC; nothing else has to be installed.

How to use it is explained step by step in [`TUTORIAL.md`](TUTORIAL.md); what changed per version is in
[`CHANGELOG.md`](CHANGELOG.md).

## Building it yourself (only for changing the code)

Releases are built automatically by GitHub (see *Releases* below), so this is only needed to work on the code.

You need **Visual Studio 2026** with the **.NET desktop development** workload (it includes the .NET 10 SDK).
The first build downloads a few packages from NuGet (WebView2 for the window, NAudio for reading custom sound files).

**In Visual Studio:** open `LmuActiveReset.sln` and press **F5** (Debug) or **Ctrl+F5** (run without debugger).

**Installer and program folder:** double-click `build.bat`. It creates, in the `dist` folder:

- `LMU Active Reset Setup 0.11.4.exe` – one click installs the app for the current Windows user in
  `%LOCALAPPDATA%\Programs\LMU Active Reset` (no administrator rights), with a Start menu shortcut, an optional
  desktop shortcut and an entry under *Windows Settings → Apps* (with an uninstaller). Running a newer setup updates the
  installed version in place; settings are kept.
- `LMU Active Reset\` – the same program without installing (keep the whole folder together).

It runs on any 64-bit Windows 10/11 PC without installing .NET. If the build fails, the details are in `build-log.txt`.
When you release a new version, change `VERSION` at the top of `build.bat` together with `<Version>` in both `.csproj`
files and `AppInfo.Version`.

When **Zig 0.16** is found (`%ZIG%` or `C:\zig\zig.exe`), `build.bat` first rebuilds Sector's build packs for other LMU
builds (`third_party\sector-native`); without Zig the packs already in `third_party\sector-runtime\builds` are used.

The setup is not code-signed, so Windows SmartScreen shows "Windows protected your PC" the first time:
**More info → Run anyway**.

The window uses the **Microsoft Edge WebView2 Runtime**, which is part of Windows 10/11. If it is missing, the app says
so and offers the download page.

## Releases (built by GitHub)

For whoever publishes new versions.

`.github/workflows/release.yml` builds the installer on a Windows machine at GitHub and publishes it as a release:

1. Change the version in `build.bat` (`VERSION`), both `.csproj` files (`<Version>`) and `AppInfo.Version`, and add a
   `## vX.Y.Z` section to `CHANGELOG.md` (it becomes the release notes). Commit and push.
2. **Actions → Release → Run workflow**, tick **Publish** (and *pre-release* for a test version) and run it. GitHub
   builds `LMU Active Reset Setup X.Y.Z.exe` in a few minutes, creates the tag `vX.Y.Z` and publishes the release with
   the installer. (Creating the release on github.com with a new tag `vX.Y.Z`, or pushing that tag, works too.)
3. A version that doesn't match `VERSION` in `build.bat`, or a tag that already exists without a release, stops the
   build with a clear message.

**Run workflow** without *Publish* builds only; the installer is then under the run's *Artifacts*.

## Project layout

| Path | What it is |
|---|---|
| `src/LmuActiveReset/App.xaml`, `MainWindow.xaml` | The app and its window (WPF) |
| `src/LmuActiveReset/Host/` | Serves the front end and its JSON API straight into the window (no web server, no network port) |
| `src/LmuActiveReset/Reset/` | Active Reset: game detection, EAC block, offline-session check, launch without EAC, listener process, wheel buttons, sounds, attempt timer |
| `src/LmuActiveReset/Reset/BasicReset.cs` | The position restore (Inactive Reset's engine) for LMU builds Sector does not support |
| `src/LmuActiveReset/Overlay.cs` | The status overlay (always-on-top window) |
| `src/LmuActiveReset/SupportLog.cs` | "Copy log for help" |
| `src/LmuActiveReset/web/` | The user interface (HTML / CSS / JavaScript, no build step) |
| `src/Setup/` | The installer / uninstaller (.NET Framework 4.8, part of every Windows 10/11) |
| `third_party/sector-runtime/` | Sector's reset runtime (module, listener, embedded Python); see `third_party/README.md` |
| `third_party/sector-native/` | Sector's module source and the per-LMU-build layouts the build packs are made from |
| `third_party/inactive-reset/` | Inactive Reset's reset engine (MIT, Kyraws) with LMU Active Reset's changes; see `README-ACTIVE-RESET.txt` |

## Developer notes

- Set the environment variable `LMU_ACTIVE_RESET_DEVTOOLS=1` before starting the app to enable the browser developer tools
  (F12) inside the window.
- Settings live in `%APPDATA%\LMU Active Reset\` (`reset.json`, `config.json`); errors are written to
  `error.log` there, and "Copy log" also saves `support-log.txt` there.
- Active Reset copies the reset runtime to `%LOCALAPPDATA%\LMU Active Reset\reset-runtime\` (the listener writes
  its logs and a per-load copy of the module next to itself). Saved checkpoints are in
  `%LOCALAPPDATA%\LMU Active Reset\saved-checkpoints\`.
- The installer embeds a zip of the program folder (`-p:Payload=...`); without it the same project is the uninstaller.
  It only deletes files listed in `install-files.txt` in the install folder.
- **Never commit a copy of the LMU executable** (or any other game file) to this repository. `.gitignore` blocks the
  usual names, but check `git status` before committing.

## Licence

Freeware – see `LICENSE`. Third-party components keep their own licences (`THIRD_PARTY_LICENSES.txt`,
`third_party/LICENSE-Sector.txt`, `third_party/LICENSE-MinHook.txt`, `third_party/inactive-reset/LICENSE-InactiveReset.txt`).
Before any public release, check the Le Mans Ultimate EULA and ask Studio 397.

LMU Active Reset is a fan-made tool. It is not affiliated with, endorsed by or sponsored by Motorsport Games,
Studio 397, Le Mans Ultimate, the ACO or the FIA World Endurance Championship. All trademarks belong to their owners.
