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
        if (AnimationShown)
        {
            chrome?.ShowToast("Animations can't be turned yet");
            return;
        }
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

    private bool savingRotation;

    internal async void SaveRotation()
    {
        if (savingRotation || ShownPhoto is not { } p) return;
        if (ImageHost.Turn == 0)
        {
            chrome?.ShowToast("Nothing to save, the photo is not turned");
            return;
        }
        var path = p.Path;
        var name = Path.GetFileName(path);
        RotationPlan plan;
        try
        {
            plan = PhotoRotation.Plan(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or COMException)
        {
            chrome?.ShowToast(NotSaved(e, copy: false));
            return;
        }
        if (plan.Kind == RotationSave.NoEncoder)
        {
            chrome?.ShowToast($"Rotation can't be saved in {plan.Format}, Windows has no encoder for it");
            return;
        }
        if (plan.Kind == RotationSave.Animated)
        {
            chrome?.ShowToast("Rotation can't be saved in an animated image");
            return;
        }

        var ask = ConfirmDialog.Create("Save the rotation?", name, ("Save as copy", Key.C), ("Replace original", Key.R));
        if (plan.Kind == RotationSave.Lossy) ask.Note($"{plan.Format} is written again at the highest quality, a small loss is possible.");
        else if (!string.Equals(plan.Extension, Path.GetExtension(path), StringComparison.OrdinalIgnoreCase))
            ask.Note($"It is a {plan.Format} inside, so a copy is named {plan.Extension}.");
        if (!ShowModal(ask)) return;
        // the shown photo may change meanwhile
        if (ShownPhoto is not { } shown || !string.Equals(shown.Path, path, StringComparison.OrdinalIgnoreCase) || ImageHost.Turn == 0) return;

        var copy = !ask.ChoseOther;
        var orientation = shown.Orientation;
        var encode = plan.Kind != RotationSave.Tag;
        var started = Stopwatch.GetTimestamp();
        long before = 0;
        string written;
        savingRotation = true;
        try
        {
            before = new FileInfo(path).Length;
            if (encode) chrome?.ShowToast("Saving…");
            written = encode
                ? await Task.Run(() => PhotoRotation.Save(path, orientation, copy))
                : PhotoRotation.Save(path, orientation, copy);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or COMException or NotSupportedException)
        {
            chrome?.ShowToast(NotSaved(e, copy));
            return;
        }
        finally
        {
            savingRotation = false;
        }
        PerfLog.RotationSaved(written, Stopwatch.GetElapsedTime(started).TotalMilliseconds, new FileInfo(written).Length - before);
        if (copy)
        {
            chrome?.ShowToast($"Saved as {Path.GetFileName(written)}");
            return;
        }

        ShellFiles.NotifyChanged(path);
        ThumbnailLoader.Forget(path);
        infoRead = null;
        if (!encode) ImageHost.RotationSaved();
        // new pixels, the photo is decoded again
        else if (string.Equals(currentPath, path, StringComparison.OrdinalIgnoreCase)) ShowContent(path);
        UpdateInfo();
        chrome?.ShowToast("Rotation saved");
    }

    private static string NotSaved(Exception e, bool copy) => e switch
    {
        UnauthorizedAccessException => copy ? "Not saved: can't write in this folder" : "Not saved: the file is read-only",
        FileNotFoundException or DirectoryNotFoundException => "Not saved: the file is gone",
        NotSupportedException => "Not saved: Windows can't write this format",
        InvalidDataException or COMException => "Not saved: can't change this file",
        _ => copy ? "Not saved: the copy can't be written" : "Not saved: the file is in use",
    };
}
