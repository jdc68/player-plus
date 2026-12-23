using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public static partial class User32
{
    public const int WM_WINDOWPOSCHANGED = 0x0047;
    public const int WM_NCCALCSIZE = 0x0083;
    public const int WM_APPCOMMAND = 0x0319;
    public const int WM_NCHITTEST = 0x0084;
    public const int HTCLIENT = 1;
    public const int WM_SETCURSOR = 0x0020;
    private const short HTERROR = -2;
    public const int WM_SYSCOMMAND = 0x0112;
    public const int SC_SIZE = 0xF000;
    public const int SC_DRAGMOVE = 0xF012;
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_NOACTIVATE = 0x08000000;
    public const int WS_EX_TOOLWINDOW = 0x00000080;
    public const int WS_CHILD = 0x40000000;
    public const int WS_VISIBLE = 0x10000000;
    public const int WS_CLIPCHILDREN = 0x02000000;
    public const int WS_CLIPSIBLINGS = 0x04000000;
    public const uint SWP_NOSIZE = 0x0001;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const uint SWP_FRAMECHANGED = 0x0020;
    public const uint SWP_NOOWNERZORDER = 0x0200;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    // a mouse button pressed over a window a modal dialog has disabled; Windows would beep and flash the dialog
    public static bool IsBlockedClick(nint lParam) =>
        (short)(lParam & 0xFFFF) == HTERROR && ((lParam >> 16) & 0xFFFF) is 0x0201 or 0x0204 or 0x0207;

    [StructLayout(LayoutKind.Sequential)]
    public record struct RECT(int Left, int Top, int Right, int Bottom)
    {
        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int Size;
        public RECT Monitor, Work;
        public uint Flags;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AllowSetForegroundWindow(uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnableWindow(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool enable);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    public static bool IsShiftDown() => GetAsyncKeyState(0x10) < 0;

    [LibraryImport("user32.dll")]
    public static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    public static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    public static partial nint SetFocus(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetClientRect(nint hwnd, out RECT rect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ClientToScreen(nint hwnd, ref POINT point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT point);

    public static (int X, int Y) CursorPos() => GetCursorPos(out var p) ? (p.X, p.Y) : (int.MinValue, int.MinValue);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsZoomed(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ReleaseCapture();

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    public static partial nint SendMessage(nint hwnd, int msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static partial nint GetWindowLongPtr(nint hwnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    public static partial nint SetWindowLongPtr(nint hwnd, int index, nint value);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint CreateWindowEx(int exStyle, string className, string? windowName, int style,
        int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool DestroyWindow(nint hwnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct WNDCLASSEX
    {
        public int Size;
        public uint Style;
        public nint WndProc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background, MenuName, ClassName, SmallIcon;
    }

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW")]
    private static partial ushort RegisterClassEx(in WNDCLASSEX wc);

    [LibraryImport("gdi32.dll")]
    private static partial nint GetStockObject(int index);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static partial nint GetModuleHandle(nint name);

    public static nint ExeModule => GetModuleHandle(0);

    // a plain window painted black, DefWindowProc does the rest
    public static bool RegisterBlackWindowClass(string name)
    {
        const int BLACK_BRUSH = 4;
        var className = Marshal.StringToHGlobalUni(name);
        try
        {
            var wc = new WNDCLASSEX
            {
                Size = Marshal.SizeOf<WNDCLASSEX>(),
                WndProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW"),
                Instance = ExeModule,
                Background = GetStockObject(BLACK_BRUSH),
                ClassName = className,
            };
            return RegisterClassEx(wc) != 0;
        }
        finally
        {
            Marshal.FreeHGlobal(className);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromRect(ref RECT rect, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(nint monitor, ref MONITORINFO info);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(POINT point, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumDisplayMonitors(nint dc, nint clip, delegate* unmanaged<nint, nint, RECT*, nint, int> callback, nint data);

    // the biggest monitor in pixels, so a photo decoded once stays sharp on any screen
    public static unsafe (int Width, int Height) LargestMonitor()
    {
        (int W, int H) best = (0, 0);
        EnumDisplayMonitors(0, 0, &OnMonitor, (nint)(&best));
        return best.W > 0 ? best : (1920, 1080);
    }

    [UnmanagedCallersOnly]
    private static unsafe int OnMonitor(nint monitor, nint dc, RECT* rect, nint data)
    {
        var best = ((int W, int H)*)data;
        if ((long)rect->Width * rect->Height > (long)best->W * best->H) *best = (rect->Width, rect->Height);
        return 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WINDOWPLACEMENT
    {
        public int Length, Flags, ShowCmd;
        public POINT MinPosition, MaxPosition;
        public RECT NormalPosition;
    }

    public const int SW_RESTORE = 9;
    public const int SW_HIDE = 0;
    public const int SW_SHOWMAXIMIZED = 3;

    public static WINDOWPLACEMENT Placement(nint hwnd)
    {
        var p = new WINDOWPLACEMENT { Length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        GetWindowPlacement(hwnd, ref p);
        return p;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint hwnd, ref WINDOWPLACEMENT placement);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPlacement(nint hwnd, in WINDOWPLACEMENT placement);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(nint hwnd, int command);

    public static RECT MonitorRect(nint hwnd)
    {
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref info);
        return info.Monitor;
    }

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hwnd, uint flags);

    public static RECT WorkAreaAt(int x, int y)
    {
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfo(MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST), ref info);
        return info.Work;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(nint hwnd, out RECT rect);

    public static RECT ClientScreenRect(nint hwnd)
    {
        GetClientRect(hwnd, out var client);
        var origin = new POINT();
        ClientToScreen(hwnd, ref origin);
        return new RECT(origin.X, origin.Y, origin.X + client.Width, origin.Y + client.Height);
    }

    // a maximized window hangs past the work area by its frame, the client must not
    public static void ClipToWorkArea(nint calcSizeParams)
    {
        var r = Marshal.PtrToStructure<RECT>(calcSizeParams);
        var info = new MONITORINFO { Size = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST), ref info)) return;
        var w = info.Work;
        r = new RECT(Math.Max(r.Left, w.Left), Math.Max(r.Top, w.Top), Math.Min(r.Right, w.Right), Math.Min(r.Bottom, w.Bottom));
        Marshal.StructureToPtr(r, calcSizeParams, false);
    }
}
