# Player+

A fast, minimal media player for Windows 11: photos, video and music in one window, with the rest of the folder one click away. A companion to [Explorer+](https://github.com/jdc68/explorer-plus).

**Status:** early work. [PLAN.md](PLAN.md) holds the design, decisions and the task breakdown (in Russian).

## Build

Needs the .NET 10 SDK on Windows 11, and the MSVC C++ build tools (Visual Studio or Build Tools, "Desktop development with C++") for the small native `PlayerPlus.exe` launcher. Without MSVC the build warns and you start `PlayerPlus.App.exe` directly.

```powershell
./tools/get-libmpv.ps1   # downloads libmpv into deps/ and checks its SHA256
dotnet build PlayerPlus.slnx
dotnet test PlayerPlus.slnx
./tools/check-instance.ps1 -Files <photo>, <video>   # single instance and hand-off, after a Release build; windows open on the smallest screen
```

## Install and release

```powershell
./installer/build.ps1                # publishes a ReadyToRun build and makes artifacts/installer/PlayerPlus-<version>-x64.msi and winget manifests
./installer/build.ps1 -Install       # the same, then installs it for the current user and checks the installed files
./installer/build.ps1 -Release -Yes  # also tags v<version> and publishes a GitHub release with the MSI
./tools/perf.ps1                     # measures the performance budget (PLAN.md 4.7), writes artifacts/perf/perf-<date>.md
```

Without `-Version`, `build.ps1` raises the patch version in `Directory.Build.props`. The MSI installs per user to `%LocalAppData%\Programs\Player+` without admin rights and needs the .NET 10 Desktop Runtime. It registers Player+ in Open with for every format it plays, in Settings > Default apps and as "Play in Player+" on folders, adds Explorer thumbnails for the formats Windows has none for, and turns on Start with Windows on the first install. Uninstalling takes all of that away. Building the MSI needs the WiX SDK (restored from NuGet) and MSVC for `PlayerPlus.exe`; `tools/make-icons.ps1` redraws the icons.

Errors and crashes are written to `%AppData%\PlayerPlus\logs\errors.log` (About > Show error log).

`PlayerPlus.exe` is what shortcuts and file associations point at: it passes the files to a running Player+ over a named pipe, or starts `PlayerPlus.App.exe`. Closing the window keeps Player+ running in the background, so the next file opens at once. `PlayerPlus.exe --background` starts it hidden, `PlayerPlus.exe --exit` stops it. Set `PLAYERPLUS_PROFILE` to run a separate instance with its own settings.

## Idea

- Opens any common photo, video or audio file at once, with nothing to set up first.
- A side panel shows the other media files of the same folder, so the next one is one click or key away.
- Copy to clipboard, delete to the Recycle Bin and show in Explorer for every file.
- Together with Explorer+: the side panel keeps the order and the selection of its view, `Space` there previews files in Player+, and `Ctrl+Z` undoes a delete made here. The two talk over a named pipe ([docs/ipc.md](docs/ipc.md)).
- Video and audio play through libmpv (FFmpeg); photos decode through the Windows Imaging Component.

## License

[GPLv3](LICENSE). Bundles libmpv from [shinchiro/mpv-winbuild-cmake](https://github.com/shinchiro/mpv-winbuild-cmake) (GPLv3 build, with FFmpeg and the libraries listed there) and the [Geist](https://github.com/vercel/geist-font) fonts under the SIL Open Font License 1.1 ([OFL.txt](src/PlayerPlus.App/Assets/Fonts/OFL.txt)). The About window lists every third-party library of the build; `tools/check-licenses.ps1` keeps that list complete.
