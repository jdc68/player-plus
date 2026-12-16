using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using PlayerPlus.Interop;

namespace PlayerPlus.App.Views;

public sealed class MediaView : UserControl
{
    public MediaView()
    {
        Background = Brushes.Black;
        Content = Surface;
    }

    // mpv will render into this child window
    public VideoSurface Surface { get; } = new();
}

public sealed class VideoSurface : HwndHost
{
    private const string ClassName = "PlayerPlus.VideoSurface";
    private static readonly Lazy<bool> Registered = new(() => User32.RegisterBlackWindowClass(ClassName));

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var hwnd = User32.CreateWindowEx(0, Registered.Value ? ClassName : "static", null,
            User32.WS_CHILD | User32.WS_VISIBLE | User32.WS_CLIPSIBLINGS | User32.WS_CLIPCHILDREN,
            0, 0, 1, 1, parent.Handle, 0, User32.ExeModule, 0);
        return new HandleRef(this, hwnd);
    }

    protected override void DestroyWindowCore(HandleRef hwnd) => User32.DestroyWindow(hwnd.Handle);
}
