using PlayerPlus.Core.Diagnostics;

namespace PlayerPlus.Core.Tests;

public sealed class ErrorLogTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 18, 14, 30, 5, 123);
    private readonly string dir = Path.Combine(Path.GetTempPath(), "pp-errors-" + Guid.NewGuid().ToString("N"));

    private string File => Path.Combine(dir, "logs", "errors.log");

    public void Dispose()
    {
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    [Fact]
    public void Entry_says_when_what_and_which_file()
    {
        var text = ErrorLog.Entry("UI thread", Thrown(), fatal: true, T0, @"E:\Video\a.mkv");

        Assert.StartsWith("2026-12-18 14:30:05.123  CRASH  UI thread", text);
        Assert.Contains("Player+ ", text);
        Assert.Contains(@"File: E:\Video\a.mkv", text);
        Assert.Contains("System.InvalidOperationException: broken", text);
        Assert.Contains(nameof(Thrown), text);
    }

    [Fact]
    public void Error_without_a_file_has_no_file_line()
    {
        var text = ErrorLog.Entry("task", new IOException("x"), fatal: false, T0, null);

        Assert.Contains("  ERROR  task", text);
        Assert.DoesNotContain("File:", text);
    }

    [Fact]
    public void Write_creates_the_folder_and_appends()
    {
        ErrorLog.Write(File, "one", new IOException("first"), false, T0, null);
        ErrorLog.Write(File, "two", new IOException("second"), true, T0, null);

        var text = System.IO.File.ReadAllText(File);
        Assert.Contains("first", text);
        Assert.Contains("second", text);
        Assert.True(text.IndexOf("first", StringComparison.Ordinal) < text.IndexOf("second", StringComparison.Ordinal));
    }

    [Fact]
    public void Full_log_moves_aside_and_starts_again()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        System.IO.File.WriteAllText(File, new string('x', (int)ErrorLog.MaxBytes));

        ErrorLog.Write(File, "after", new IOException("new"), false, T0, null);

        Assert.Contains("new", System.IO.File.ReadAllText(File));
        Assert.True(new FileInfo(File).Length < 10_000);
        Assert.Equal(ErrorLog.MaxBytes, new FileInfo(Path.Combine(dir, "logs", "errors.old.log")).Length);
    }

    [Fact]
    public void Unwritable_place_does_not_throw()
    {
        ErrorLog.Write(@"Q:\:bad\errors.log", "x", new IOException("x"), false, T0, null);
    }

    private static Exception Thrown()
    {
        try
        {
            throw new InvalidOperationException("broken");
        }
        catch (InvalidOperationException e)
        {
            return e;
        }
    }
}
