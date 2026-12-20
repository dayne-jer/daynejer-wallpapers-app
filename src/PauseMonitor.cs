using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DayneJerWallpapers
{
    /// <summary>
    /// Decides, every half second, which monitors' wallpapers should be paused (Lively's Playback.cs, "grid" algorithm).
    /// Pauses everything when: the PC is locked, a remote-desktop session is running, a full-screen DirectX game is running,
    /// or (if the user turned it on) the laptop is on battery. Otherwise pauses each monitor that is covered by windows.
    /// </summary>
    internal sealed class PauseMonitor : IDisposable
    {
        static readonly HashSet<string> Ignore = new(StringComparer.OrdinalIgnoreCase)
        {
            "WorkerW", "Progman", "Windows.UI.Core.CoreWindow", "MultitaskingViewFrame", "XamlExplorerHostIslandWindow",
            "WindowsDashboard", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "RainmeterMeterWindow", "_cls_desk_",
            "TopLevelWindowForOverflowXamlIsland", "Windows.UI.Input.InputSite.WindowClass"
        };

        [DllImport("user32.dll")] static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
        [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr hWnd, out uint key, out byte alpha, out uint flags);
        const int WS_EX_APPWINDOW = 0x40000;

        readonly Timer timer = new Timer { Interval = 500 };
        readonly Func<Settings> settings;
        bool locked;
        public event Action<bool[]> Changed; // per screen (same order as Screens), true = paused
        public Rectangle[] Screens = Array.Empty<Rectangle>();
        bool[] last = Array.Empty<bool>();
        public bool ForcePauseAll; // user pressed "Pause" in the tray

        public PauseMonitor(Func<Settings> settings)
        {
            this.settings = settings;
            timer.Tick += (_, __) => Tick();
            SystemEvents.SessionSwitch += OnSession;
        }

        void OnSession(object s, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock) locked = true;
            else if (e.Reason == SessionSwitchReason.SessionUnlock) locked = false;
            Tick();
        }

        public void Start() { timer.Start(); Tick(); }
        public void Stop() => timer.Stop();
        public void Reset() { last = Array.Empty<bool>(); Tick(); }

        void Tick()
        {
            try
            {
                var s = settings();
                var n = Screens.Length;
                var paused = new bool[n];
                bool all = ForcePauseAll || locked || SystemInformation.TerminalServerSession
                    || (s.PauseOnBattery && SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline)
                    || (Native.SHQueryUserNotificationState(out int q) == 0 && q == Native.QUNS_RUNNING_D3D_FULL_SCREEN);
                if (all) for (int i = 0; i < n; i++) paused[i] = true;
                else if (s.PauseWhenCovered && n > 0)
                {
                    var rects = new List<Rectangle>[n];
                    var maxed = new List<bool>[n];
                    for (int i = 0; i < n; i++) { rects[i] = new List<Rectangle>(); maxed[i] = new List<bool>(); }
                    foreach (var (r, z) in VisibleWindows())
                    {
                        int home = Coverage.MostlyOn(r, Screens);
                        for (int i = 0; i < n; i++)
                        {
                            if (!r.IntersectsWith(Screens[i])) continue;
                            rects[i].Add(r); maxed[i].Add(z && i == home);
                        }
                    }
                    for (int i = 0; i < n; i++) paused[i] = Coverage.IsCovered(Screens[i], rects[i], maxed[i]);
                }
                if (!Same(paused, last)) { last = paused; Changed?.Invoke(paused); }
            }
            catch (Exception e) { Log.W("Pause check failed: " + e.Message); }
        }

        static bool Same(bool[] a, bool[] b) { if (a.Length != b.Length) return false; for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false; return true; }

        /// <summary>Normal app windows a person can see (same filter as Lively's IsVisibleTopLevelWindows).</summary>
        static List<(Rectangle, bool)> VisibleWindows()
        {
            var list = new List<(Rectangle, bool)>();
            uint me = (uint)Environment.ProcessId;
            Native.EnumWindows((h, _) =>
            {
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.IsCloaked(h)) return true;
                if (GetAncestor(h, 2 /*GA_ROOT*/) != h || GetWindowTextLength(h) == 0) return true;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                if ((ex & Native.WS_EX_TOOLWINDOW) != 0) return true;
                if ((ex & Native.WS_EX_NOACTIVATE) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
                if ((ex & Native.WS_EX_TRANSPARENT) != 0) return true;
                if ((ex & Native.WS_EX_LAYERED) != 0 && GetLayeredWindowAttributes(h, out _, out byte a, out uint f) && (f & Native.LWA_ALPHA) != 0 && a == 0) return true;
                if (Ignore.Contains(Native.ClassName(h))) return true;
                Native.GetWindowThreadProcessId(h, out uint pid);
                if (pid == me && Native.ClassName(h).StartsWith("WindowsForms", StringComparison.Ordinal) == false) { /* our library window counts like any app */ }
                if (!Native.GetWindowRect(h, out var r) || r.Width <= 0 || r.Height <= 0) return true;
                list.Add((Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), Native.IsZoomed(h)));
                return true;
            }, IntPtr.Zero);
            return list;
        }

        public void Dispose() { timer.Dispose(); SystemEvents.SessionSwitch -= OnSession; }
    }
}
