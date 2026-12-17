using System.Buffers.Binary;
using PlayerPlus.Imaging;

namespace PlayerPlus.Core.Tests;

public sealed class DibTests
{
    [Fact]
    public void Rows_go_bottom_up_padded_and_alpha_lands_on_white()
    {
        // 3 × 2: top row red, half-transparent blue, clear; bottom row green, white, black
        byte[] bgra =
        [
            0, 0, 255, 255, 255, 0, 0, 128, 10, 20, 30, 0,
            0, 255, 0, 255, 255, 255, 255, 255, 0, 0, 0, 255,
        ];

        var dib = Dib.FromBgra(bgra, 3, 2);

        Assert.Equal(40, BinaryPrimitives.ReadInt32LittleEndian(dib));
        Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(4)));
        Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(8)));
        Assert.Equal(24, BinaryPrimitives.ReadInt16LittleEndian(dib.AsSpan(14)));
        // 9 bytes a row, padded to 12
        Assert.Equal(40 + 12 * 2, dib.Length);
        Assert.Equal<byte>([0, 255, 0, 255, 255, 255, 0, 0, 0, 0, 0, 0], dib.AsSpan(40, 12).ToArray());
        Assert.Equal<byte>([0, 0, 255, 255, 127, 127, 255, 255, 255, 0, 0, 0], dib.AsSpan(52, 12).ToArray());
    }
}
