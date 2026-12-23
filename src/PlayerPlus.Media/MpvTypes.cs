namespace PlayerPlus.Media;

public enum MpvFormat
{
    None = 0,
    String = 1,
    Flag = 3,
    Int64 = 4,
    Double = 5,
}

public enum MpvEndReason
{
    Eof = 0,
    Stop = 2,
    Quit = 3,
    Error = 4,
    Redirect = 5,
}

public readonly record struct MpvEndFile(MpvEndReason Reason, int Error, string? ErrorText);

public readonly record struct MpvLogMessage(string Prefix, string Level, string Text);

// 32-bit BGR rows, the fourth byte unused
public sealed record MpvImage(int Width, int Height, int Stride, byte[] Pixels);

public sealed class MpvException(string message, int error = 0) : Exception(message)
{
    public int Error { get; } = error;
}
