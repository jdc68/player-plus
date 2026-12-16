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

`PlayerPlus.exe` is what shortcuts and file associations point at: it passes the files to a running Player+ over a named pipe, or starts `PlayerPlus.App.exe`. Closing the window keeps Player+ running in the background, so the next file opens at once. `PlayerPlus.exe --background` starts it hidden, `PlayerPlus.exe --exit` stops it. Set `PLAYERPLUS_PROFILE` to run a separate instance with its own settings.

## Idea

- Opens any common photo, video or audio file at once, with nothing to set up first.
- A side panel shows the other media files of the same folder, so the next one is one click or key away.
- Copy to clipboard, delete to the Recycle Bin and show in Explorer for every file.
- Video and audio play through libmpv (FFmpeg); photos decode through the Windows Imaging Component.

## License

[GPLv3](LICENSE). Bundles the [Geist](https://github.com/vercel/geist-font) fonts under the SIL Open Font License 1.1 ([OFL.txt](src/PlayerPlus.App/Assets/Fonts/OFL.txt)).
