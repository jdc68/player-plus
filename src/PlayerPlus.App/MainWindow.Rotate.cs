using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using PlayerPlus.App.Panels;
using PlayerPlus.App.Views;
using PlayerPlus.Core.Input;
using PlayerPlus.Imaging;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

public partial class MainWindow
{
    // the last photo stays on screen while the next decodes, a turn must not land on it
    private PhotoPicture? ShownPhoto =>
        state.Mode == ChromeMode.Photo && ImageHost.Picture is { } p && string.Equals(p.Path, currentPath, StringComparison.OrdinalIgnoreCase) ? p : null;

    internal bool CanSaveRotation => ShownPhoto != null && ImageHost.Turn != 0;

    internal void RotatePhoto(int quarterTurns)
    {
        if (ShownPhoto == null) return;
        ImageHost.Rotate(quarterTurns);
        Sharpen();
        UpdateInfo();
        var turn = ImageHost.Turn;
        chrome?.ShowToast(turn == 0 ? "As saved" : $"{(turn == 90 ? "Turned right" : turn == 270 ? "Turned left" : "Turned 180°")} · {ShortcutExtension.Text(Command.SaveRotation)} saves");
    }

    // the screen copy was decoded for the stored shape; a turned photo may need a bigger one
    private void Sharpen()
    {
        if (ShownPhoto is not { IsPreview: false, Bitmap: BitmapSource bitmap } p) return;
        var (w, h) = User32.LargestMonitor();
        if (PhotoSource.FitSize(p.Width, p.Height, p.Orientation, w, h).Width > bitmap.PixelWidth) photos.Refine(p.Path, p.Orientation);
    }

    internal void SaveRotation()
    {
        if (ShownPhoto is not { } p) return;
        if (ImageHost.Turn == 0)
        {
            chrome?.ShowToast("Nothing to save, the photo is not turned");
            return;
        }
        if (!JpegOrientation.CanWrite(p.Path))
        {
            chrome?.ShowToast("Rotation can be saved only in JPEG");
            return;
        }
        if (!JpegOrientation.HoldsJpeg(p.Path))
        {
            chrome?.ShowToast("Can't save: the file is named .jpg but is not a JPEG inside");
            return;
        }
        var ask = ConfirmDialog.Create("Save the rotation?", Path.GetFileName(p.Path),
            ("Save as copy", Key.C), ("Replace original", Key.R));
        if (!ShowModal(ask)) return;
        // the shown photo may change meanwhile
        if (ShownPhoto is not { } shown || !string.Equals(shown.Path, p.Path, StringComparison.OrdinalIgnoreCase) || ImageHost.Turn == 0) return;
        p = shown;
        if (!ask.ChoseOther)
        {
            SaveRotatedCopy(p);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        long before;
        try
        {
            before = new FileInfo(p.Path).Length;
            JpegOrientation.Write(p.Path, p.Orientation);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or COMException)
        {
            chrome?.ShowToast(e switch
            {
                UnauthorizedAccessException => "Not saved: the file is read-only",
                FileNotFoundException or DirectoryNotFoundException => "Not saved: the file is gone",
                InvalidDataException or COMException => "Not saved: can't change this file",
                _ => "Not saved: the file is in use",
            });
            return;
        }
        PerfLog.RotationSaved(p.Path, Stopwatch.GetElapsedTime(started).TotalMilliseconds, new FileInfo(p.Path).Length - before);
        ImageHost.RotationSaved();
        infoRead = null;
        UpdateInfo();
        ShellFiles.NotifyChanged(p.Path);
        ThumbnailLoader.Forget(p.Path);
        chrome?.ShowToast("Rotation saved");
    }

    // the original stays on screen, still turned
    private void SaveRotatedCopy(PhotoPicture p)
    {
        var started = Stopwatch.GetTimestamp();
        string copy;
        try
        {
            copy = JpegOrientation.WriteCopy(p.Path, p.Orientation);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or COMException)
        {
            chrome?.ShowToast(e switch
            {
                UnauthorizedAccessException => "Not saved: can't write in this folder",
                FileNotFoundException or DirectoryNotFoundException => "Not saved: the file is gone",
                InvalidDataException or COMException => "Not saved: can't change this file",
                _ => "Not saved: the copy can't be written",
            });
            return;
        }
        PerfLog.RotationSaved(copy, Stopwatch.GetElapsedTime(started).TotalMilliseconds, new FileInfo(copy).Length - new FileInfo(p.Path).Length);
        chrome?.ShowToast($"Saved as {Path.GetFileName(copy)}");
    }
}
