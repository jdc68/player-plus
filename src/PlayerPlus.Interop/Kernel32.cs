using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public static partial class Kernel32
{
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ProcessIdToSessionId(uint processId, out uint sessionId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetNamedPipeServerProcessId(nint pipe, out uint processId);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(nint process, out long created, out long exited, out long kernel, out long user);

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    public static uint CurrentSessionId() =>
        ProcessIdToSessionId((uint)Environment.ProcessId, out var id) ? id : 0;

    public static long CurrentProcessCreationTime() =>
        GetProcessTimes(GetCurrentProcess(), out var created, out _, out _, out _) ? created : 0;
}
