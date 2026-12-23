using System.Reflection;
using System.Runtime.InteropServices;

namespace PlayerPlus.Media;

public static class MpvLibrary
{
    public const string FileName = "libmpv-2.dll";

    private static readonly Lock Gate = new();
    private static nint handle;
    private static string? error;

    static MpvLibrary() =>
        NativeLibrary.SetDllImportResolver(typeof(MpvLibrary).Assembly, Resolve);

    public static string Path { get; } = System.IO.Path.Combine(
        // in the thumbnail process BaseDirectory is System32
        System.IO.Path.GetDirectoryName(typeof(MpvLibrary).Assembly.Location) ?? AppContext.BaseDirectory, FileName);

    public static bool IsLoaded => handle != 0;

    // 117 MB of code, so it is mapped only when video is near
    public static bool TryLoad(out string? failure)
    {
        lock (Gate)
        {
            if (handle == 0 && error == null)
            {
                try
                {
                    handle = NativeLibrary.Load(Path);
                }
                catch (Exception e) when (e is DllNotFoundException or BadImageFormatException)
                {
                    error = File.Exists(Path) ? e.Message : $"{FileName} is missing";
                }
            }
            failure = error;
            return handle != 0;
        }
    }

    public static void Preload() => ThreadPool.QueueUserWorkItem(state => TryLoad(out _));

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? path) =>
        name == FileName && TryLoad(out _) ? handle : 0;
}
