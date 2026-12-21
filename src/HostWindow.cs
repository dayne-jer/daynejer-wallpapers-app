using System;
using System.Windows.Forms;

namespace DayneJerWallpapers
{
    /// <summary>
    /// A plain black window owned by this app that mpv draws into (mpv --wid). We move this window, not mpv's,
    /// behind the desktop icons: re-parenting a window of our own process is reliable on every Windows build,
    /// while re-parenting mpv's own top-level window failed on Windows 11 24H2+ ("Attach failed").
    /// </summary>
    internal sealed class HostWindow : NativeWindow, IDisposable
    {
        public HostWindow()
        {
            CreateHandle(new CreateParams
            {
                Caption = "DJWallpaperHost",
                X = -32000, Y = -32000, Width = 320, Height = 180,
                Style = Native.WS_POPUP | 0x02000000 /*WS_CLIPCHILDREN*/,
                ExStyle = Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE
            });
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_ERASEBKGND = 0x14, WM_MOUSEACTIVATE = 0x21;
            if (m.Msg == WM_MOUSEACTIVATE) { m.Result = new IntPtr(3) /*MA_NOACTIVATE*/; return; }
            if (m.Msg == WM_ERASEBKGND) { m.Result = new IntPtr(1); return; }
            base.WndProc(ref m);
        }

        public void Dispose() { if (Handle != IntPtr.Zero) DestroyHandle(); }
    }
}
