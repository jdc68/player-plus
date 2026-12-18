using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace PlayerPlus.Core.Diagnostics;

public static class ErrorLog
{
    // past this the log moves to errors.old.log, so two files at most
    public const long MaxBytes = 1024 * 1024;

    private static readonly Lock Gate = new();

    public static string Folder => Path.Combine(AppPaths.DataFolder, "logs");

    public static string File => Path.Combine(Folder, "errors.log");

    // the file open at the moment, so a crash says what it was playing
    public static string? CurrentFile { get; set; }

    private static Exception? lastFatal;

    // a crash on the UI thread reaches both the dispatcher and the app domain, it is written once
    public static void Write(string what, Exception error, bool fatal = false)
    {
        if (fatal && ReferenceEquals(Interlocked.Exchange(ref lastFatal, error), error)) return;
        Write(File, what, error, fatal, DateTime.Now, CurrentFile);
    }

    // never throws: a broken log must not take the player down with it
    internal static void Write(string file, string what, Exception error, bool fatal, DateTime at, string? current)
    {
        try
        {
            var text = Entry(what, error, fatal, at, current);
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var info = new FileInfo(file);
                if (info.Exists && info.Length + text.Length > MaxBytes)
                    System.IO.File.Move(file, Path.ChangeExtension(file, ".old.log"), overwrite: true);
                System.IO.File.AppendAllText(file, text, new UTF8Encoding(false));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }
    }

    internal static string Entry(string what, Exception error, bool fatal, DateTime at, string? current)
    {
        var b = new StringBuilder();
        b.Append(at.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(fatal ? "  CRASH  " : "  ERROR  ").AppendLine(what);
        b.Append("Player+ ").Append(AppInfo.Version).Append(", ").Append(RuntimeInformation.OSDescription)
            .Append(", .NET ").AppendLine(Environment.Version.ToString());
        if (current != null) b.Append("File: ").AppendLine(current);
        b.AppendLine(error.ToString());
        b.AppendLine();
        return b.ToString();
    }
}
