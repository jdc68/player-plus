using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public static partial class User32
{
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AllowSetForegroundWindow(uint processId);
}
