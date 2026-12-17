namespace PlayerPlus.Core.Playback;

public static class PlaybackSpeed
{
    public const double Min = 0.25;
    public const double Max = 2;
    public const double StepSize = 0.25;

    public static readonly double[] Choices = [0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2];

    // an odd speed set elsewhere lands on the grid first
    public static double Step(double current, int direction)
    {
        var grid = Math.Round(current / StepSize) * StepSize;
        if (direction > 0 && grid <= current + 1e-9) grid += StepSize;
        if (direction < 0 && grid >= current - 1e-9) grid -= StepSize;
        return Math.Clamp(grid, Min, Max);
    }

    public static string Label(double speed) => $"{speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}×";
}
