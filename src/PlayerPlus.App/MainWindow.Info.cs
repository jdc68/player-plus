using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using PlayerPlus.Core.Playback;
using PlayerPlus.Imaging;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private const double InfoWidth = 280;

    private static readonly string[] InfoProperties =
    [
        "System.Photo.DateTaken", "System.Photo.CameraManufacturer", "System.Photo.CameraModel", "System.Photo.LensModel",
        "System.Photo.FNumber", "System.Photo.ExposureTime", "System.Photo.ISOSpeed", "System.Photo.FocalLength",
        "System.Size", "System.DateModified",
    ];

    private bool infoShown;
    private (string Path, Dictionary<string, string> Values)? infoRead;

    internal bool InfoShown => infoShown;

    internal void ToggleInfo()
    {
        if (!infoShown && !InfoFits) return;
        infoShown = !infoShown;
        UpdateInfo();
    }

    // a photo, a video or a song; the mini player and picture in picture have no room for it
    private bool InfoFits => state.Mode != ChromeMode.Empty && currentPath != null && !InPip && !InMini;

    // the panel follows the shown file; the shell reads the file off the UI thread
    private async void UpdateInfo()
    {
        var show = infoShown && InfoFits;
        ZoomMap.Margin = new Thickness(0, 80, show ? 16 + InfoWidth + 12 : 16, 0);
        if (chrome != null) chrome.ZoomMap.Margin = ZoomMap.Margin;
        if (!show)
        {
            chrome?.ShowInfo(null, []);
            return;
        }
        var path = currentPath!;
        if (infoRead is not { } read || !string.Equals(read.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            chrome?.ShowInfo(Path.GetFileName(path), InfoRows(path, []));
            Dictionary<string, string> values;
            try
            {
                values = await Task.Run(() => ShellProperties.Read(path, InfoProperties));
            }
            catch (Exception e) when (e is COMException or InvalidCastException)
            {
                values = [];
            }
            infoRead = (path, values);
            if (!string.Equals(path, currentPath, StringComparison.OrdinalIgnoreCase) || !infoShown) return;
        }
        chrome?.ShowInfo(Path.GetFileName(path), InfoRows(path, infoRead!.Value.Values));
    }

    private List<(string Label, string Value)> InfoRows(string path, Dictionary<string, string> v)
    {
        string? Get(string name) => v.TryGetValue(name, out var s) ? Clean(s) : null;
        var rows = new List<(string, string)>();
        void Add(string label, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value)) rows.Add((label, value));
        }

        if (state.Mode == ChromeMode.Video)
        {
            MediaRows(Add);
            Add("Size", Get("System.Size"));
            Add("Modified", Get("System.DateModified"));
            Add("Folder", Path.GetDirectoryName(path));
            return rows;
        }

        Add("Taken", Get("System.Photo.DateTaken"));
        var maker = Get("System.Photo.CameraManufacturer");
        var model = Get("System.Photo.CameraModel");
        Add("Camera", maker != null && model != null && !model.StartsWith(maker, StringComparison.OrdinalIgnoreCase) ? $"{maker} {model}" : model ?? maker);
        Add("Lens", Get("System.Photo.LensModel"));
        Add("Exposure", Join(Get("System.Photo.FNumber"), Get("System.Photo.ExposureTime"), Get("System.Photo.ISOSpeed"), Get("System.Photo.FocalLength")));
        string? size = null;
        if (ImageHost.Picture is { } p && string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            var (w, h) = p.Orientation.SwapsSides() ? (p.Height, p.Width) : (p.Width, p.Height);
            size = $"{w} × {h} · {w * (double)h / 1e6:0.#} MP";
        }
        Add("Size", Join(size, Get("System.Size")));
        Add("Modified", Get("System.DateModified"));
        Add("Folder", Path.GetDirectoryName(path));
        return rows;
    }

    // mpv knows the streams once the file is open; until then only the shell's rows show
    private void MediaRows(Action<string, string?> add)
    {
        if (!Same(MediaHost.Path, currentPath)) return;
        var facts = MediaHost.Facts();
        if (SongShown)
        {
            var tags = MediaHost.Tags;
            add("Artist", tags?.Artist);
            add("Album", Join(tags?.Album, tags?.Year));
            add("Genre", MediaHost.Tag("genre"));
            add("Length", facts?.Length);
            add("Audio", facts?.Audio);
            add("Bitrate", facts?.Bitrate);
            return;
        }
        add("Length", facts?.Length);
        add("Video", facts?.Video);
        add("Audio", facts?.Audio);
        add("Bitrate", facts?.Bitrate);
        var tracks = MediaHost.Tracks;
        string? Labels(TrackKind kind) =>
            Join(tracks.Where(t => t.Kind == kind).Select(t => t.Label).ToArray());
        if (tracks.Count(t => t.Kind == TrackKind.Audio) > 1) add("Audio tracks", Labels(TrackKind.Audio));
        add("Subtitles", Labels(TrackKind.Subtitle));
    }

    // the streams are read a moment after the file opens
    private void WireInfo()
    {
        MediaHost.TracksLoaded += RefreshInfo;
        MediaHost.TagsRead += RefreshInfo;
        MediaHost.FrameSized += RefreshInfo;
    }

    private void RefreshInfo()
    {
        if (infoShown) UpdateInfo();
    }

    private static string? Join(params string?[] parts)
    {
        var text = string.Join(" · ", parts.Where(s => !string.IsNullOrWhiteSpace(s)));
        return text.Length > 0 ? text : null;
    }

    // the shell wraps dates and numbers in direction marks
    private static string Clean(string s) => new(s.Where(c => c is not ('‎' or '‏' or >= '‪' and <= '‮')).ToArray());

    internal async void SetWallpaper()
    {
        if (ShownPhoto is not { } p) return;
        var turned = ImageHost.Turn != 0;
        try
        {
            await Task.Run(() => ShellDesktop.SetWallpaper(p.Path));
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException)
        {
            chrome?.ShowToast("Can't set this photo as the background");
            return;
        }
        chrome?.ShowToast(turned ? "Set as desktop background, without the unsaved turn" : "Set as desktop background");
    }
}
