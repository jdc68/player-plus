using System.IO;
using Microsoft.Win32;
using PlayerPlus.Core.Playback;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private static readonly HashSet<string> SubtitleFiles = new(StringComparer.OrdinalIgnoreCase) { ".srt", ".ass", ".ssa", ".vtt", ".sub", ".sup" };

    // turned on, subtitles stay on for the next files until turned off
    private bool subtitlesOn;

    private void WireTracks()
    {
        MediaHost.PreferAudio(App.Settings.Current.AudioLanguage);
        MediaHost.TracksLoaded += () =>
        {
            if (!subtitlesOn || MediaHost.IsAnimation) return;
            if (Tracks.Pick(MediaHost.Tracks, TrackKind.Subtitle, App.Settings.Current.SubtitleLanguage) is { } track)
                MediaHost.SelectTrack(TrackKind.Subtitle, track.Id);
        };
    }

    internal void ToggleSubtitles()
    {
        if (SongShown)
        {
            ToggleLyrics();
            return;
        }
        if (MediaHost.Subtitle != null)
        {
            SetSubtitle(null, remember: false);
            return;
        }
        if (Tracks.Pick(MediaHost.Tracks, TrackKind.Subtitle, App.Settings.Current.SubtitleLanguage) is { } track)
            SetSubtitle(track, remember: false);
        else
            chrome?.ShowToast("No subtitles");
    }

    internal void SetSubtitle(MediaTrack? track, bool remember)
    {
        subtitlesOn = track != null;
        MediaHost.SelectTrack(TrackKind.Subtitle, track?.Id);
        if (remember && track?.Language is { } language)
        {
            App.Settings.Current.SubtitleLanguage = language;
            SaveSettings();
        }
        chrome?.ShowToast(track == null ? "Subtitles off" : $"Subtitles: {track.Label}");
    }

    internal void SetAudio(MediaTrack track, int place, int count)
    {
        MediaHost.SelectTrack(TrackKind.Audio, track.Id);
        if (track.Language is { } language)
        {
            App.Settings.Current.AudioLanguage = language;
            MediaHost.PreferAudio(language);
            SaveSettings();
        }
        chrome?.ShowToast(count > 1 ? $"Audio: {track.Label} ({place}/{count})" : $"Audio: {track.Label}");
    }

    internal void NextAudio()
    {
        var audio = MediaHost.Tracks.Where(t => t.Kind == TrackKind.Audio).ToList();
        if (audio.Count == 0)
        {
            chrome?.ShowToast("No audio");
            return;
        }
        if (audio.Count == 1)
        {
            chrome?.ShowToast($"Only one audio track: {audio[0].Label}");
            return;
        }
        var next = (audio.FindIndex(t => t.Selected) + 1) % audio.Count;
        SetAudio(audio[next], next + 1, audio.Count);
    }

    internal void PickSubtitleFile()
    {
        if (MediaHost.Path is not { } video) return;
        var dialog = new OpenFileDialog
        {
            Title = "Add subtitles",
            Filter = "Subtitles|" + string.Join(";", SubtitleFiles.Select(e => "*" + e)),
            InitialDirectory = Path.GetDirectoryName(video),
        };
        if (ShowSystemDialog(dialog)) AddSubtitles([dialog.FileName]);
    }

    // subtitle files dropped on a playing video go into it, anything else opens as usual
    private bool AddSubtitles(IReadOnlyList<string> paths)
    {
        var files = paths.Where(p => SubtitleFiles.Contains(Path.GetExtension(p)) && File.Exists(p)).ToList();
        if (files.Count == 0 || state.Mode != ChromeMode.Video || MediaHost.Path == null || MediaHost.IsAnimation) return false;
        foreach (var file in files) MediaHost.AddSubtitle(file);
        subtitlesOn = true;
        chrome?.ShowToast($"Subtitles: {Path.GetFileName(files[^1])}");
        return true;
    }
}
