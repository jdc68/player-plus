using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PlayerPlus.Core.Playback;
using PlayerPlus.Interop;

namespace PlayerPlus.App;

internal static class AudioCover
{
    private const int Size = 800;
    private static readonly string[] FolderNames = ["cover", "folder", "front", "albumart"];
    private static readonly string[] FolderExtensions = [".jpg", ".jpeg", ".png"];

    // the picture in the file first, then cover.jpg or folder.jpg beside it; null when there is none
    public static void Load(string path, Action<ImageSource?> done)
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var thread = new Thread(() =>
        {
            ImageSource? cover = null;
            try
            {
                cover = FromFile(path) ?? FromTag(path) ?? FromFolder(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException
                or System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
            {
            }
            dispatcher.BeginInvoke(() => done(cover));
        });
        // the shell wants an STA thread
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    private static BitmapSource? FromFile(string path)
    {
        if (ShellThumbnails.Get(path, Size, thumbnailOnly: true) is not { } pixels) return null;
        var format = pixels.HasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32;
        var image = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, format, null, pixels.Bgra, pixels.Width * 4);
        image.Freeze();
        return image;
    }

    private static BitmapImage? FromTag(string path)
    {
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (CoverArt.Read(file) is not { } picture) return null;
        var image = new BitmapImage();
        image.BeginInit();
        image.StreamSource = new MemoryStream(picture);
        image.DecodePixelWidth = Size;
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static BitmapImage? FromFolder(string path)
    {
        if (Path.GetDirectoryName(path) is not { } dir) return null;
        foreach (var name in FolderNames)
        {
            foreach (var extension in FolderExtensions)
            {
                var file = Path.Combine(dir, name + extension);
                if (!File.Exists(file)) continue;
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(file);
                image.DecodePixelWidth = Size;
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                image.Freeze();
                return image;
            }
        }
        return null;
    }
}
