using System.IO;
using System.Windows.Media.Imaging;

namespace PlayerPlus.Spikes.Photo;

internal readonly record struct PhotoInfo(int Width, int Height, ushort Orientation);

internal static class Decoders
{
    public static PhotoInfo ReadInfo(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
        var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        ushort orientation = 1;
        if (frame.Metadata is BitmapMetadata meta && meta.ContainsQuery("/app1/ifd/{ushort=274}") && meta.GetQuery("/app1/ifd/{ushort=274}") is ushort o)
            orientation = o;
        return new PhotoInfo(frame.PixelWidth, frame.PixelHeight, orientation);
    }

    public static BitmapSource Decode(string path, int? width)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        var bi = new BitmapImage();
        bi.BeginInit();
        bi.StreamSource = fs;
        bi.CacheOption = BitmapCacheOption.OnLoad;
        bi.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        if (width is { } w) bi.DecodePixelWidth = w;
        bi.EndInit();
        bi.Freeze();
        return bi;
    }
}
