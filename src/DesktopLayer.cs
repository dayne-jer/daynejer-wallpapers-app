using System;
using System.Drawing;

namespace DayneJerWallpapers
{
    /// <summary>
    /// Finds the layer behind the desktop icons and attaches wallpaper windows to it.
    /// Two cases (same as Lively, WinDesktopCore.SetupDesktopLayer / TryAttachToDesktop):
    ///  - Classic Windows 10/11: Explorer spawns a "WorkerW" window behind the icons; wallpaper windows become its children.
    ///  - Newer Windows 11 (24H2 "raised desktop"): Progman has WS_EX_NOREDIRECTIONBITMAP, the icons (SHELLDLL_DefView) are a
    ///    layered child of Progman and WorkerW is a child of Progman too. Wallpaper windows become layered children of Progman,
    ///    z-ordered just under the icons and above WorkerW.
    /// </summary>
    internal sealed class DesktopLayer
    {
        public IntPtr Progman { get; private set; }
        public IntPtr WorkerW { get; private set; }
        public IntPtr ShellView { get; private set; }
        public bool Raised { get; private set; }
        public IntPtr Parent => Raised ? Progman : WorkerW;

        public bool Setup()
        {
            Progman = Native.FindWindow("Progman", null);
            if (Progman == IntPtr.Zero) { Log.W("Progman not found"); return false; }
            Raised = Native.HasExStyle(Progman, Native.WS_EX_NOREDIRECTIONBITMAP);

            // Ask Explorer to create the WorkerW behind the icons (does nothing if it already exists).
            Native.SendMessageTimeout(Progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), Native.SMTO_NORMAL, 1000, out _);

            IntPtr worker = IntPtr.Zero, shell = IntPtr.Zero;
            Native.EnumWindows((top, _) =>
            {
                var p = Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (p != IntPtr.Zero)
                {
                    shell = p;
                    worker = Native.FindWindowEx(IntPtr.Zero, top, "WorkerW", null); // the WorkerW right after it
                }
                return true;
            }, IntPtr.Zero);

            if (Raised)
            {
                worker = Native.FindWindowEx(Progman, IntPtr.Zero, "WorkerW", null);
                if (shell == IntPtr.Zero) shell = Native.FindWindowEx(Progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            }
            WorkerW = worker; ShellView = shell;
            Log.I($"Desktop layer: raised={Raised} progman={Progman} workerW={WorkerW} shellView={ShellView}");
            return Raised ? (Progman != IntPtr.Zero && ShellView != IntPtr.Zero) : WorkerW != IntPtr.Zero;
        }

        /// <summary>True while the windows we attached to still exist (Explorer can restart and destroy them).</summary>
        public bool Alive => Native.IsWindow(Progman) && (Raised ? Native.IsWindow(ShellView) : Native.IsWindow(WorkerW));

        /// <summary>Attach a wallpaper window and size it to cover one monitor (bounds in screen pixels).</summary>
        public bool Attach(IntPtr hwnd, Rectangle bounds)
        {
            if (Raised)
            {
                int style = Native.GetWindowLong(hwnd, Native.GWL_STYLE);
                style = (style & ~(Native.WS_POPUP | Native.WS_CAPTION | Native.WS_THICKFRAME)) | Native.WS_CHILD;
                Native.SetWindowLong(hwnd, Native.GWL_STYLE, style);
                Native.SetWindowLong(hwnd, Native.GWL_EXSTYLE, Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE) | Native.WS_EX_LAYERED);
                Native.SetLayeredWindowAttributes(hwnd, 0, 255, Native.LWA_ALPHA);
                if (Native.SetParent(hwnd, Progman) == IntPtr.Zero && Native.GetParent(hwnd) != Progman) { Log.W($"SetParent(Progman) failed, error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}"); return false; }
                Place(hwnd, bounds);
                // Just under the icons...
                Native.SetWindowPos(hwnd, ShellView, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                EnsureWorkerWAtBottom();
            }
            else
            {
                int style = Native.GetWindowLong(hwnd, Native.GWL_STYLE);
                Native.SetWindowLong(hwnd, Native.GWL_STYLE, (style & ~(Native.WS_POPUP | Native.WS_CAPTION | Native.WS_THICKFRAME)) | Native.WS_CHILD);
                if (Native.SetParent(hwnd, WorkerW) == IntPtr.Zero && Native.GetParent(hwnd) != WorkerW) { Log.W($"SetParent(WorkerW) failed, error {System.Runtime.InteropServices.Marshal.GetLastWin32Error()}"); return false; }
                Place(hwnd, bounds);
            }
            Native.ShowWindow(hwnd, 4 /*SW_SHOWNOACTIVATE*/);
            Native.RedrawWindow(Parent, IntPtr.Zero, IntPtr.Zero, Native.RDW_INVALIDATE | Native.RDW_ALLCHILDREN | Native.RDW_UPDATENOW);
            return true;
        }

        /// <summary>Position a child window over a monitor, converting screen pixels to the parent's coordinates.</summary>
        public void Place(IntPtr hwnd, Rectangle bounds)
        {
            var p = new Native.POINT { X = bounds.X, Y = bounds.Y };
            Native.ScreenToClient(Parent, ref p);
            Native.SetWindowPos(hwnd, IntPtr.Zero, p.X, p.Y, bounds.Width, bounds.Height, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER);
        }

        /// <summary>Raised desktop: WorkerW must stay the bottom child of Progman, or it can cover the wallpaper.</summary>
        public void EnsureWorkerWAtBottom()
        {
            if (!Raised || WorkerW == IntPtr.Zero) return;
            var first = Native.GetWindow(Progman, Native.GW_CHILD);
            var last = first == IntPtr.Zero ? IntPtr.Zero : Native.GetWindow(first, Native.GW_HWNDLAST);
            if (last != WorkerW)
                Native.SetWindowPos(WorkerW, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        /// <summary>Our wallpaper window is still in the right place (parent alive and correct).</summary>
        public bool IsAttached(IntPtr hwnd) => Native.IsWindow(hwnd) && Native.GetParent(hwnd) == Parent && Alive;
    }
}
