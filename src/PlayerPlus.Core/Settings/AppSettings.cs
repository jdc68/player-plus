using System.Text.Json;
using System.Text.Json.Serialization;

namespace PlayerPlus.Core.Settings;

public sealed class AppSettings
{
    // closing the window hides it, the next open is instant
    public bool KeepRunning { get; set; } = true;

    public bool ShowPanel { get; set; } = true;

    // the side panel next to a photo, beside the thumbnails
    public bool ShowPhotoSidebar { get; set; }

    public bool IncludeSubfolders { get; set; }

    // decoded photos kept for instant switching
    public int PhotoCacheMb { get; set; } = 300;

    public static readonly int[] PhotoCacheChoices = [100, 300, 500, 1000];

    public long PhotoCacheBytes => Math.Clamp(PhotoCacheMb, 50, 8000) * 1024L * 1024;

    public int SlideshowSeconds { get; set; } = 3;

    public static readonly int[] SlideshowChoices = [2, 3, 5, 10];

    public TimeSpan SlideshowInterval => TimeSpan.FromSeconds(Math.Clamp(SlideshowSeconds, 1, 600));

    // percent, shared by every video and song
    public int Volume { get; set; } = 100;

    // arrows and the ±buttons; Shift takes three steps
    public int SeekSeconds { get; set; } = 5;

    public static readonly int[] SeekChoices = [1, 2, 3, 5, 10, 15, 20, 30];

    public int SeekStep => Math.Clamp(SeekSeconds, 1, 30);

    // at the end of a video the next one of the panel plays
    public bool AutoNext { get; set; }

    // songs have their own switch, on as before it was there
    public bool SongAutoNext { get; set; } = true;

    // off by default: L and A do nothing and the menu leaves them out
    public bool AbLoop { get; set; }

    public bool AspectRatio { get; set; }

    // Z: the video covers the window, no black bars
    public bool VideoFill { get; set; }

    // the language picked last; offered first in the next file
    public string? AudioLanguage { get; set; }

    public string? SubtitleLanguage { get; set; }

    // songs open in the mini player, as they were left
    public bool MiniPlayer { get; set; }

    // the mini player's place on screen, in pixels
    public int? MiniPlayerX { get; set; }

    public int? MiniPlayerY { get; set; }

    // the words beside the cover, when a song has them
    public bool ShowLyrics { get; set; }

    public bool Shuffle { get; set; }

    public Playback.RepeatMode Repeat { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
