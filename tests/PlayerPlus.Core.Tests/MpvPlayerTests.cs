using System.Collections.Concurrent;
using System.Diagnostics;
using PlayerPlus.Media;

namespace PlayerPlus.Core.Tests;

public sealed class MpvFactAttribute : FactAttribute
{
    public MpvFactAttribute()
    {
        if (!MpvLibrary.TryLoad(out var failure)) Skip = failure;
    }
}

public sealed class MpvPlayerTests : IDisposable
{
    private const string Clip = "av://lavfi:testsrc=duration=2:size=320x240:rate=25";
    private const string OtherClip = "av://lavfi:testsrc2=duration=3:size=160x120:rate=25";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private readonly string dir = Path.Combine(Path.GetTempPath(), "PlayerPlusMpv-" + Guid.NewGuid().ToString("N"));
    private readonly List<MpvPlayer> players = [];
    private readonly BlockingCollection<string> seen = [];

    public MpvPlayerTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        foreach (var p in players) p.Dispose();
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    [MpvFact]
    public void Api_version_is_2_or_newer()
    {
        Assert.True(MpvPlayer.ApiVersion >= new Version(2, 0));
    }

    [MpvFact]
    public void Plays_a_file_and_reports_its_properties()
    {
        var wav = Path.Combine(dir, "tone.wav");
        WriteSilence(wav, seconds: 5);
        var mpv = Player();
        mpv.Observe("duration", MpvFormat.Double);
        mpv.Observe("time-pos", MpvFormat.Double);
        mpv.Load(wav);

        Expect("loaded");
        Expect("duration=5");
        Assert.True(WaitFor(() => mpv.GetDouble("time-pos") > 0.2), "time doesn't move");
        Assert.Equal(8000, mpv.GetLong("audio-params/samplerate"));
    }

    [MpvFact]
    public void Second_file_opens_in_the_same_instance()
    {
        var mpv = Player();
        mpv.Load(Clip);
        Expect("loaded");

        mpv.Load(OtherClip);
        Expect("ended Stop");
        Expect("loaded");
        Assert.Equal(160, mpv.GetLong("width"));
        Assert.Equal(1, mpv.GetLong("playlist-count"));
    }

    [MpvFact]
    public void Missing_file_ends_with_an_error()
    {
        var mpv = Player();
        mpv.Load(Path.Combine(dir, "nope.mp4"));

        var end = Expect("ended Error");
        Assert.Contains("(", end);
    }

    [MpvFact]
    public void Observed_pause_follows_set()
    {
        var mpv = Player();
        mpv.Observe("pause", MpvFormat.Flag);
        mpv.Load(Clip);
        Expect("loaded");

        mpv.Set("pause", true);
        Expect("pause=True");
        Assert.True(mpv.GetFlag("pause"));
        mpv.Set("pause", false);
        Expect("pause=False");
    }

    [MpvFact]
    public void Events_come_on_the_given_context()
    {
        using var context = new QueueContext();
        var threads = new ConcurrentBag<int>();
        var mpv = Player(context);
        mpv.FileLoaded += () => threads.Add(Environment.CurrentManagedThreadId);
        mpv.Load(Clip);

        Expect("loaded");
        Assert.Equal([context.ThreadId], threads.Distinct());
    }

    [MpvFact]
    public void Stop_and_wait_lets_go_of_the_file()
    {
        var wav = Path.Combine(dir, "tone.wav");
        WriteSilence(wav, seconds: 5);
        var mpv = Player();
        mpv.Load(wav);
        Expect("loaded");

        Assert.True(mpv.StopAndWait(Wait));
        File.Delete(wav);
        Assert.False(File.Exists(wav));
    }

    [MpvFact]
    public void Dispose_while_playing_is_quick_and_final()
    {
        var mpv = Player();
        mpv.Load(Clip);
        Expect("loaded");

        var clock = Stopwatch.StartNew();
        mpv.Dispose();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"dispose took {clock.ElapsedMilliseconds} ms");
        Assert.Throws<ObjectDisposedException>(() => mpv.Load(Clip));
    }

    [MpvFact]
    public void Bad_option_throws()
    {
        var e = Assert.Throws<MpvException>(() => new MpvPlayer([new("no-such-option", "1")]));
        Assert.True(e.Error < 0);
    }

    [MpvFact]
    public void Side_sound_runs_at_1x_next_to_a_picture_at_2x()
    {
        var wav = Path.Combine(dir, "tone.wav");
        WriteSilence(wav, seconds: 30);
        var picture = Player();
        picture.Set("speed", 2.0);
        picture.Load(wav);
        using var sound = new SideSound(null, new KeyValuePair<string, string>("ao", "null"));
        sound.Play(wav, 5, "1", 100, muted: false, paused: false);
        Assert.True(WaitFor(() => sound.Position > 5.2 && picture.GetDouble("time-pos") > 0.2), "not playing");

        var (from, shown, clock) = (sound.Position!.Value, picture.GetDouble("time-pos")!.Value, Stopwatch.StartNew());
        Thread.Sleep(2000);
        var seconds = clock.Elapsed.TotalSeconds;
        Assert.InRange((sound.Position!.Value - from) / seconds, 0.85, 1.15);
        Assert.InRange((picture.GetDouble("time-pos")!.Value - shown) / seconds, 1.7, 2.3);

        sound.Seek(20);
        Assert.True(WaitFor(() => sound.Position >= 20), "didn't follow the seek");
        sound.Stop(Wait);
        picture.StopAndWait(Wait);
        File.Delete(wav);
        Assert.Null(sound.Path);
    }

    [MpvFact]
    public void Preview_gives_small_frames_and_lets_go_of_the_file()
    {
        // white for a second, then black
        var file = Path.Combine(dir, "clip.y4m");
        using (var w = new BinaryWriter(File.Create(file)))
        {
            w.Write("YUV4MPEG2 W640 H360 F10:1 Ip A1:1 C420jpeg\n"u8);
            for (var i = 0; i < 20; i++)
            {
                w.Write("FRAME\n"u8);
                w.Write(Enumerable.Repeat((byte)(i < 10 ? 235 : 16), 640 * 360).ToArray());
                w.Write(Enumerable.Repeat((byte)128, 640 * 360 / 2).ToArray());
            }
        }
        using var frames = new BlockingCollection<MpvImage>();
        using var preview = new FramePreview(null, (_, frame) => frames.Add(frame));

        preview.Show(file, 0.2);
        Assert.True(frames.TryTake(out var white, Wait), "no first frame");
        preview.Show(file, 1.5);
        Assert.True(frames.TryTake(out var black, Wait), "no second frame");

        Assert.Equal((320, 180), (white.Width, white.Height));
        Assert.True(white.Pixels[0] > 200, $"white is {white.Pixels[0]}");
        Assert.True(black.Pixels[0] < 50, $"black is {black.Pixels[0]}");
        preview.Stop(Wait);
        File.Delete(file);
    }

    private MpvPlayer Player(SynchronizationContext? context = null)
    {
        var mpv = new MpvPlayer(
        [
            new("vo", "null"), new("ao", "null"), new("idle", "yes"), new("keep-open", "yes"),
            new("config", "no"), new("terminal", "no"),
        ], context);
        mpv.FileLoaded += () => seen.Add("loaded");
        mpv.FileEnded += e => seen.Add($"ended {e.Reason} ({e.ErrorText})");
        mpv.PropertyChanged += (name, value) => seen.Add($"{name}={value}");
        players.Add(mpv);
        return mpv;
    }

    private string Expect(string prefix)
    {
        var clock = Stopwatch.StartNew();
        var log = new List<string>();
        while (clock.Elapsed < Wait)
        {
            if (!seen.TryTake(out var e, 100)) continue;
            log.Add(e);
            if (e.StartsWith(prefix, StringComparison.Ordinal)) return e;
        }
        Assert.Fail($"no \"{prefix}\" in: {string.Join(", ", log)}");
        return "";
    }

    private static bool WaitFor(Func<bool> done)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Wait)
        {
            if (done()) return true;
            Thread.Sleep(20);
        }
        return false;
    }

    private static void WriteSilence(string path, int seconds)
    {
        const int rate = 8000;
        var data = rate * 2 * seconds;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + data); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data); w.Write(new byte[data]);
    }

    private sealed class QueueContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback, object?)> queue = [];
        private readonly Thread thread;

        public QueueContext()
        {
            thread = new Thread(() => { foreach (var (cb, s) in queue.GetConsumingEnumerable()) cb(s); }) { IsBackground = true };
            thread.Start();
        }

        public int ThreadId => thread.ManagedThreadId;

        public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));

        public void Dispose() => queue.CompleteAdding();
    }
}
