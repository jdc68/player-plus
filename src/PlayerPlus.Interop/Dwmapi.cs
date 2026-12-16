using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public static partial class Dwmapi
{
    private const int DWMWA_CLOAK = 13;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    public static bool Cloak(nint hwnd, bool cloak)
    {
        var value = cloak ? 1 : 0;
        return DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref value, sizeof(int)) == 0;
    }
}
