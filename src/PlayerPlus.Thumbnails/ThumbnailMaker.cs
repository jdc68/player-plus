using PlayerPlus.Core.Playback;
using PlayerPlus.Imaging;
using PlayerPlus.Media;

namespace PlayerPlus.Thumbnails;

public static class ThumbnailMaker
{
    private const int MaxPicture = 256 << 20;
    // enough of a video for its first seconds
    private const int VideoStart = 32 << 20;
    private static readonly double[] VideoTimes = [3, 0];
    private static readonly TimeSpan VideoWait = TimeSpan.FromSeconds(6);

    // told by content, the shell gives no name; premultiplied BGRA rows
    public static PhotoThumbnail? Make(Stream file, int size)
    {
        var head = new byte[Math.Min(16, file.Length)];
        file.Position = 0;
        file.ReadExactly(head);
        if (head.AsSpan().StartsWith("FLV"u8)) return Video(file, size);
        if (IsMusic(head)) return CoverArt.Read(file) is { } cover ? Picture(cover, "", size) : null;
        if (file.Length > MaxPicture) return null;
        file.Position = 0;
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        return Picture(bytes, Codecs.FormatOf(head, "") == null ? "drawing.svg" : "", size);
    }

    private static bool IsMusic(ReadOnlySpan<byte> head) =>
        head.StartsWith("MAC "u8) || head.StartsWith("wvpk"u8) || head.StartsWith("DSD "u8) || head.StartsWith("FRM8"u8) || head.StartsWith("ID3"u8);

    private static unsafe PhotoThumbnail Picture(byte[] file, string name, int size)
    {
        using var photo = PhotoSource.Open(file, name);
        var (w, h) = PhotoSource.FitSize(photo.Width, photo.Height, PhotoOrientation.Normal, size, size);
        var pixels = new byte[w * 4 * h];
        fixed (byte* p = pixels) photo.CopyPixels(w, h, (nint)p, w * 4, pixels.Length);
        if (photo.IsOpaque) Fill(pixels);
        return new PhotoThumbnail(w, h, pixels);
    }

    private static PhotoThumbnail? Video(Stream file, int size)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"playerplus-thumb-{Guid.NewGuid():N}.flv");
        try
        {
            using (var copy = File.Create(temp))
            {
                file.Position = 0;
                var chunk = new byte[1 << 20];
                int n;
                while (copy.Length < VideoStart && (n = file.Read(chunk)) > 0) copy.Write(chunk, 0, n);
            }
            foreach (var time in VideoTimes)
            {
                using var ready = new ManualResetEventSlim();
                MpvImage? frame = null;
                using (var preview = new FramePreview(null, (_, image) =>
                {
                    frame = image;
                    ready.Set();
                }, size))
                {
                    preview.Show(temp, time);
                    ready.Wait(VideoWait);
                }
                if (frame == null) continue;
                var pixels = new byte[frame.Width * 4 * frame.Height];
                for (var y = 0; y < frame.Height; y++) frame.Pixels.AsSpan(y * frame.Stride, frame.Width * 4).CopyTo(pixels.AsSpan(y * frame.Width * 4));
                Fill(pixels);
                return new PhotoThumbnail(frame.Width, frame.Height, pixels);
            }
            return null;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static void Fill(byte[] pixels)
    {
        for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
    }
}
