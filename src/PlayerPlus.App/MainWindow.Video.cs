using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using PlayerPlus.Core.Formats;
using PlayerPlus.Core.Playback;
using PlayerPlus.Imaging;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

public partial class MainWindow
{
    private bool savingFrame;

    internal bool VideoShown => state.Mode == ChromeMode.Video && MediaHost.Path != null && !MediaHost.IsAnimation && CurrentKind != MediaKind.Audio;

    internal async void SaveScreenshot()
    {
        if (!VideoShown || savingFrame || MediaHost.Path is not { } video) return;
        savingFrame = true;
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Player+");
            Directory.CreateDirectory(folder);
            var file = FreeName(folder, $"{Path.GetFileNameWithoutExtension(video)} {Stamp(MediaHost.Position)}");
            chrome?.ShowToast(await MediaHost.SaveFrame(file) ? $"Saved {Path.GetFileName(file)} to Pictures\\Player+" : "Can't save the screenshot");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            chrome?.ShowToast("Can't save the screenshot");
        }
        finally
        {
            savingFrame = false;
        }
    }

    // a file name can't hold ':'
    private static string Stamp(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return $"{(int)t.TotalHours}-{t:mm\\-ss\\.fff}";
    }

    private static string FreeName(string folder, string name)
    {
        var file = Path.Combine(folder, name + ".png");
        for (var i = 2; File.Exists(file); i++) file = Path.Combine(folder, $"{name} ({i}).png");
        return file;
    }

    // the frame goes through a temporary PNG, then the same clipboard path as a photo
    private async void CopyFrame()
    {
        if (!VideoShown || savingFrame) return;
        savingFrame = true;
        var file = Path.Combine(Path.GetTempPath(), $"PlayerPlus-frame-{Environment.ProcessId}.png");
        try
        {
            if (!await MediaHost.SaveFrame(file))
            {
                chrome?.ShowToast("Can't copy the frame");
                return;
            }
            var picture = await Task.Run(() => PictureClipboard.Prepare(file, PhotoOrientation.Normal, cameraPreview: false));
            chrome?.ShowToast(PictureClipboard.Put(picture) ? "Frame copied" : "Clipboard is busy, try again");
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidDataException or OutOfMemoryException)
        {
            chrome?.ShowToast("Can't copy the frame");
        }
        finally
        {
            savingFrame = false;
            try
            {
                File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // the temp folder keeps it
            }
        }
    }

    internal void ToggleLoop()
    {
        if (!VideoShown || !App.Settings.Current.AbLoop) return;
        var (from, to) = MediaHost.ToggleLoop();
        var duration = MediaHost.Duration;
        chrome?.ShowToast((from, to) switch
        {
            ({ } a, { } b) => $"Loop {ChromeWindow.Clock(a, duration)} – {ChromeWindow.Clock(b, duration)}",
            ({ } a, null) => $"Loop from {ChromeWindow.Clock(a, duration)}, press L at the end",
            _ => "Loop off",
        });
    }

    internal void SetAspect(string? aspect)
    {
        if (!VideoShown || !App.Settings.Current.AspectRatio) return;
        MediaHost.SetAspect(aspect);
        ResetVideoZoom();
        chrome?.ShowToast($"Aspect ratio {VideoShape.AspectLabel(aspect)}");
    }

    internal void NextAspect() => SetAspect(VideoShape.NextAspect(MediaHost.Aspect));

    internal void RotateVideo()
    {
        if (!VideoShown) return;
        MediaHost.Rotate();
        ResetVideoZoom();
        chrome?.ShowToast(MediaHost.Rotation == 0 ? "Rotation off" : $"Rotated {MediaHost.Rotation}°");
    }

    private User32.WINDOWPLACEMENT? beforePip;
    private bool pinnedBeforePip;
    private (double Width, double Height) minBeforePip;

    internal bool InPip => beforePip != null;

    // a small video in the corner of the screen, above other windows
    internal void TogglePip()
    {
        // a song has the mini player instead
        if (SongShown)
        {
            ToggleMiniPlayer();
            return;
        }
        if (InPip)
        {
            LeavePip();
            return;
        }
        if (!VideoShown || !IsVisible || WindowState == WindowState.Minimized) return;
        if (IsFullscreen) LeaveFullscreen();
        var placement = User32.Placement(Hwnd);
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var window = User32.ClientScreenRect(Hwnd);
        var work = User32.WorkAreaAt(window.Left + window.Width / 2, window.Top + window.Height / 2);
        var (w, h) = MediaHost.ShownSize() ?? (16, 9);
        var width = PipWidth * scale;
        var height = width * h / w;
        if (height > work.Height * 0.5)
        {
            height = work.Height * 0.5;
            width = height * w / h;
        }
        var margin = (int)(16 * scale);
        int pw = (int)Math.Round(width), ph = (int)Math.Round(height);

        beforePip = placement;
        pinnedBeforePip = pinned;
        minBeforePip = (MinWidth, MinHeight);
        MinWidth = MinHeight = 0;
        SyncPanels();
        Quietly(() =>
        {
            if (WindowState == WindowState.Maximized) User32.ShowWindow(Hwnd, User32.SW_RESTORE);
            User32.SetWindowPos(Hwnd, 0, work.Left + work.Width - pw - margin, work.Top + work.Height - ph - margin, pw, ph,
                User32.SWP_NOZORDER | User32.SWP_NOACTIVATE);
        });
        pinned = true;
        ApplyPin();
        chrome?.SetPip(true);
    }

    private const double PipWidth = 480;

    private void LeavePip()
    {
        if (beforePip is not { } placement) return;
        beforePip = null;
        (MinWidth, MinHeight) = minBeforePip;
        // a hidden window stays hidden, Windows would show it for the placement
        if (!IsVisible) placement.ShowCmd = User32.SW_HIDE;
        Quietly(() => User32.SetWindowPlacement(Hwnd, placement));
        pinned = pinnedBeforePip;
        ApplyPin();
        chrome?.SetPip(false);
        SyncPanels();
    }
}
