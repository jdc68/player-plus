using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public static partial class Dwmapi
{
    private const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
    private const int DWMWA_CLOAK = 13;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_DONOTROUND = 1;
    private const int DWMWCP_ROUND = 2;
    private const int DWMWA_BORDER_COLOR = 34;
    private const uint DWMWA_COLOR_DEFAULT = 0xFFFFFFFF;
    private const uint DWMWA_COLOR_NONE = 0xFFFFFFFE;

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    public static bool Cloak(nint hwnd, bool cloak)
    {
        var value = cloak ? 1 : 0;
        return DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref value, sizeof(int)) == 0;
    }

    public static bool Animate(nint hwnd, bool animate)
    {
        var value = animate ? 0 : 1;
        return DwmSetWindowAttribute(hwnd, DWMWA_TRANSITIONS_FORCEDISABLED, ref value, sizeof(int)) == 0;
    }

    public static bool UseDarkFrame(nint hwnd)
    {
        var value = 1;
        return DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int)) == 0;
    }

    // the 1 px line Windows 11 draws around a window
    public static bool Border(nint hwnd, bool show)
    {
        var value = unchecked((int)(show ? DWMWA_COLOR_DEFAULT : DWMWA_COLOR_NONE));
        return DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref value, sizeof(int)) == 0;
    }

    public static bool RoundCorners(nint hwnd, bool round = true)
    {
        var value = round ? DWMWCP_ROUND : DWMWCP_DONOTROUND;
        return DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref value, sizeof(int)) == 0;
    }
}
