namespace PlayerPlus.Imaging;

public static class Dib
{
    private const int DibHeader = 40;
    // 96 dpi in pixels per metre
    private const int PixelsPerMetre = 3780;

    // 24-bit, bottom-up; see-through pixels land on white as most apps paste them
    public static byte[] FromBgra(byte[] bgra, int w, int h)
    {
        var stride = (w * 3 + 3) & ~3;
        var dib = new byte[DibHeader + (long)stride * h];
        var head = dib.AsSpan();
        BitConverter.TryWriteBytes(head[0..], DibHeader);
        BitConverter.TryWriteBytes(head[4..], w);
        BitConverter.TryWriteBytes(head[8..], h);
        BitConverter.TryWriteBytes(head[12..], (short)1);
        BitConverter.TryWriteBytes(head[14..], (short)24);
        BitConverter.TryWriteBytes(head[20..], stride * h);
        BitConverter.TryWriteBytes(head[24..], PixelsPerMetre);
        BitConverter.TryWriteBytes(head[28..], PixelsPerMetre);
        Parallel.For(0, h, y =>
        {
            var from = (long)y * w * 4;
            var to = DibHeader + (long)(h - 1 - y) * stride;
            for (var x = 0; x < w; x++, from += 4, to += 3)
            {
                int a = bgra[from + 3];
                if (a == 255)
                {
                    dib[to] = bgra[from];
                    dib[to + 1] = bgra[from + 1];
                    dib[to + 2] = bgra[from + 2];
                }
                else
                {
                    dib[to] = (byte)((bgra[from] * a + 255 * (255 - a)) / 255);
                    dib[to + 1] = (byte)((bgra[from + 1] * a + 255 * (255 - a)) / 255);
                    dib[to + 2] = (byte)((bgra[from + 2] * a + 255 * (255 - a)) / 255);
                }
            }
        });
        return dib;
    }
}
