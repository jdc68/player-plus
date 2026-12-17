using System.Runtime.InteropServices;

namespace PlayerPlus.Interop;

public static class ShellDesktop
{
    // the taskbar goes under a full screen window even while it keeps its caption style
    public static void MarkFullscreen(nint hwnd, bool fullscreen)
    {
        var taskbar = (ITaskbarList2)new TaskbarList();
        try
        {
            if (taskbar.HrInit() >= 0) taskbar.MarkFullscreenWindow(hwnd, fullscreen);
        }
        finally
        {
            Marshal.ReleaseComObject(taskbar);
        }
    }

    // every monitor, the position the user picked stays
    public static void SetWallpaper(string path)
    {
        var wallpaper = (IDesktopWallpaper)new DesktopWallpaper();
        try
        {
            Marshal.ThrowExceptionForHR(wallpaper.SetWallpaper(null, path));
        }
        finally
        {
            Marshal.ReleaseComObject(wallpaper);
        }
    }

    // null when monitors show different pictures or a slideshow
    public static string? Wallpaper()
    {
        var wallpaper = (IDesktopWallpaper)new DesktopWallpaper();
        try
        {
            return wallpaper.GetWallpaper(null, out var path) >= 0 ? path : null;
        }
        finally
        {
            Marshal.ReleaseComObject(wallpaper);
        }
    }

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarList;

    [ComImport]
    [Guid("602D4995-B13A-429b-A66E-1935E44F4317")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList2
    {
        [PreserveSig] int HrInit();
        [PreserveSig] int AddTab(nint hwnd);
        [PreserveSig] int DeleteTab(nint hwnd);
        [PreserveSig] int ActivateTab(nint hwnd);
        [PreserveSig] int SetActiveAlt(nint hwnd);
        [PreserveSig] int MarkFullscreenWindow(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
    }

    [ComImport]
    [Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaper;

    [ComImport]
    [Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        [PreserveSig] int SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] string path);
        [PreserveSig] int GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitor, [MarshalAs(UnmanagedType.LPWStr)] out string path);
    }
}
