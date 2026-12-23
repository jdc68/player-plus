using System.Globalization;

namespace PlayerPlus.Media;

// mpv has one speed for picture and sound, so a video at another speed gets its sound from a second engine at 1×
public sealed class SideSound(SynchronizationContext? context, params KeyValuePair<string, string>[] extra) : IDisposable
{
    private MpvPlayer? player;

    public string? Path { get; private set; }

    public double? Position => Path != null ? player?.GetDouble("time-pos") : null;

    public void Play(string path, double at, string? track, double volume, bool muted, bool paused)
    {
        var p = player ??= new MpvPlayer(
        [
            new("vid", "no"), new("sid", "no"), new("force-window", "no"), new("audio-display", "no"),
            new("idle", "yes"), new("keep-open", "yes"), new("keep-open-pause", "no"),
            new("volume-max", "200"), new("replaygain", "track"),
            new("config", "no"), new("terminal", "no"), new("osc", "no"), new("load-scripts", "no"), new("ytdl", "no"),
            new("input-default-bindings", "no"),
            .. extra,
        ], context);
        Path = path;
        p.Set("start", at.ToString(CultureInfo.InvariantCulture));
        p.Set("aid", track ?? "auto");
        p.Set("volume", volume);
        p.Set("mute", muted);
        p.Set("pause", paused);
        p.Load(path);
    }

    public void Seek(double at) => Try(p => p.Command("seek", at.ToString(CultureInfo.InvariantCulture), "absolute+exact"));

    public void Pause(bool paused) => Try(p => p.Set("pause", paused));

    public void SetVolume(double volume, bool muted) => Try(p =>
    {
        p.Set("volume", volume);
        p.Set("mute", muted);
    });

    public void SelectTrack(string track) => Try(p => p.Set("aid", track));

    // with a timeout it waits until the file is free
    public void Stop(TimeSpan? wait = null)
    {
        Try(p =>
        {
            if (wait is { } timeout) p.StopAndWait(timeout);
            else p.Command("stop");
        });
        Path = null;
    }

    public void Dispose()
    {
        player?.Dispose();
        player = null;
        Path = null;
    }

    private void Try(Action<MpvPlayer> action)
    {
        if (player == null || Path == null) return;
        try
        {
            action(player);
        }
        catch (MpvException)
        {
        }
    }
}
