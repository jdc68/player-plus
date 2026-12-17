namespace PlayerPlus.Core.Playback;

public static class VideoShape
{
    // null is the file's own shape
    public static readonly IReadOnlyList<string?> Aspects = [null, "16:9", "4:3", "21:9", "1:1", "9:16"];

    public static string? NextAspect(string? current)
    {
        var at = -1;
        for (var i = 0; i < Aspects.Count; i++)
        {
            if (Aspects[i] == current) at = i;
        }
        return Aspects[(at + 1) % Aspects.Count];
    }

    public static string AspectLabel(string? aspect) => aspect ?? "Auto";

    public static int NextRotation(int degrees) => ((degrees / 90 * 90 % 360 + 360) % 360 + 90) % 360;
}
