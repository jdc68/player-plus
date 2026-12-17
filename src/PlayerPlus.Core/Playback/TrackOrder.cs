namespace PlayerPlus.Core.Playback;

public enum RepeatMode
{
    Off,
    All,
    One,
}

public static class TrackOrder
{
    public static RepeatMode NextRepeat(RepeatMode mode) => mode switch
    {
        RepeatMode.Off => RepeatMode.All,
        RepeatMode.All => RepeatMode.One,
        _ => RepeatMode.Off,
    };

    // the place after the current one; round the end only with wrap, -1 past it
    public static int Step(int count, int current, int step, bool wrap)
    {
        if (count == 0) return -1;
        if (current < 0) return step > 0 ? 0 : count - 1;
        var next = current + step;
        if (next >= 0 && next < count) return next;
        return wrap ? (next % count + count) % count : -1;
    }

    // a random order that starts with the current track
    public static List<string> Shuffle(IReadOnlyList<string> tracks, string? first, Random random)
    {
        var order = tracks.ToList();
        for (var i = order.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        var at = first == null ? -1 : order.FindIndex(t => string.Equals(t, first, StringComparison.OrdinalIgnoreCase));
        if (at > 0) (order[0], order[at]) = (order[at], order[0]);
        return order;
    }
}
