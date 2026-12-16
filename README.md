# Player+

A fast, minimal media player for Windows 11: photos, video and music in one window, with the rest of the folder one click away. A companion to [Explorer+](https://github.com/jdc68/explorer-plus).

**Status:** early work. [PLAN.md](PLAN.md) holds the design, decisions and the task breakdown (in Russian).

## Build

Needs the .NET 10 SDK on Windows 11.

```powershell
./tools/get-libmpv.ps1   # downloads libmpv into deps/ and checks its SHA256
dotnet build PlayerPlus.slnx
dotnet test PlayerPlus.slnx
```

## Idea

- Opens any common photo, video or audio file at once, with nothing to set up first.
- A side panel shows the other media files of the same folder, so the next one is one click or key away.
- Copy to clipboard, delete to the Recycle Bin and show in Explorer for every file.
- Video and audio play through libmpv (FFmpeg); photos decode through the Windows Imaging Component.

## License

[GPLv3](LICENSE).
