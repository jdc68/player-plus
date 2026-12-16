using System.IO;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace PlayerPlus.Spikes.Startup;

// keep WPF types out of this class: a second instance must exit before WPF loads
internal static partial class Program
{
    public const string PipeName = "PlayerPlus.Spike.Startup";
    private const string MutexName = @"Local\PlayerPlus.Spike.Startup";

    [STAThread]
    private static int Main(string[] args)
    {
        var mainAt = Now();
        var opts = Options.Parse(args);
        using var mutex = new Mutex(true, MutexName, out var first);
        if (!first) return SendToFirst(opts);
        if (opts.Command == "quit") return 0;
        return RunApp(opts, mainAt);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApp(Options opts, long mainAt) => App.Run(opts, mainAt);

    private static int SendToFirst(Options opts)
    {
        var line = $"{CreationTime()}\t{opts.Command}\t{opts.File}\n";
        using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
        {
            pipe.Connect(2000);
            var bytes = Encoding.UTF8.GetBytes(line);
            pipe.Write(bytes);
            pipe.Flush();
        }
        if (opts.Log != null)
        {
            var wpf = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "PresentationFramework");
            File.AppendAllText(opts.Log, $"client\tsent_ms={Ms(CreationTime(), Now()):F1}\twpf_loaded={wpf}\n");
        }
        return 0;
    }

    public static long Now() => DateTime.UtcNow.ToFileTimeUtc();

    public static double Ms(long from, long to) => (to - from) / 10_000.0;

    public static long CreationTime()
    {
        GetProcessTimes(GetCurrentProcess(), out var created, out _, out _, out _);
        return created;
    }

    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);
}

internal sealed record Options(string? File, string? Log, bool Exit, bool Background, bool WpfDecode, string Command)
{
    public static Options Parse(string[] args)
    {
        string? file = null, log = null;
        bool exit = false, background = false, wpfDecode = false;
        var command = "open";
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--log" when i + 1 < args.Length: log = args[++i]; break;
                case "--exit": exit = true; break;
                case "--background": background = true; break;
                case "--wpf-decode": wpfDecode = true; break;
                case "--quit": command = "quit"; break;
                default: file = Path.GetFullPath(args[i]); break;
            }
        }
        return new Options(file, log, exit, background, wpfDecode, command);
    }
}
