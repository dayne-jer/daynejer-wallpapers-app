using System;
using System.Threading;
using System.Windows.Forms;

namespace DayneJerWallpapers
{
    internal static class Program
    {
        const string MutexName = "DayneJerWallpapers.SingleInstance";
        const string ShowEventName = "DayneJerWallpapers.Show";

        [STAThread]
        static void Main(string[] args)
        {
            bool startup = Array.Exists(args, a => a.Equals("--startup", StringComparison.OrdinalIgnoreCase));
            using var mutex = new Mutex(true, MutexName, out bool first);
            if (!first)
            {
                // Already running: ask the running copy to open its window, then quit.
                try { using var ev = EventWaitHandle.OpenExisting(ShowEventName); ev.Set(); } catch { }
                return;
            }
            using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (_, e) => Log.E("UI error", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.E("Fatal error", e.ExceptionObject as Exception);

            Log.I($"Starting {Application.ProductVersion} (startup={startup}) on {Environment.OSVersion}");
            var ctx = new TrayApp(startup, showEvent);
            Application.Run(ctx);
            Log.I("Stopped");
        }
    }
}
