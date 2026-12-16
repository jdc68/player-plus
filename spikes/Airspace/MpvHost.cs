using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace PlayerPlus.Spikes.Airspace;

internal sealed class MpvHost : HwndHost
{
    public nint Child { get; private set; }

    public event Action? Moved;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        Child = Win32.CreateWindowEx(0, "static", "", Win32.WS_CHILD | Win32.WS_VISIBLE | Win32.WS_CLIPCHILDREN | Win32.WS_CLIPSIBLINGS,
            0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (Child == 0) throw new InvalidOperationException("Could not create the video window");
        return new HandleRef(this, Child);
    }

    protected override void DestroyWindowCore(HandleRef hwnd) => Win32.DestroyWindow(hwnd.Handle);

    protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == Win32.WM_WINDOWPOSCHANGED) Moved?.Invoke();
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }
}
