using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace DayneJerWallpapers
{
    /// <summary>The app lives in the system tray; the library window opens on demand.</summary>
    internal sealed class TrayApp : ApplicationContext
    {
        readonly Settings settings = Settings.Load();
        readonly NotifyIcon tray;
        readonly WallpaperManager manager;
        readonly Control ui = new();   // gives us a handle on the UI thread for cross-thread calls
        LibraryWindow window;
        ToolStripMenuItem pauseItem;
        RegisteredWaitHandle showWait;

        public static TrayApp Current { get; private set; }
        public void Quit() => MainThread.Post(ExitThread);

        public TrayApp(bool startup, EventWaitHandle showEvent)
        {
            Current = this;
            ui.CreateControl();
            MainThread.Context = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            manager = new WallpaperManager(settings);
            manager.StateChanged += () => MainThread.Post(UpdateMenu);

            tray = new NotifyIcon { Icon = LoadIcon("tray.ico") ?? SystemIcons.Application, Text = "DayneJer Wallpapers", Visible = true, ContextMenuStrip = BuildMenu() };
            tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowLibrary(); };

            showWait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, __) => MainThread.Post(ShowLibrary), null, -1, false);

            if (settings.FirstRun) { WindowsStartup.Apply(settings.StartWithWindows); }
            _ = StartAsync(startup);
        }

        async Task StartAsync(bool startup)
        {
            try { await manager.StartAsync(); }
            catch (Exception e) { Log.E("Start failed", e); }
            if (!startup || settings.FirstRun) ShowLibrary();
            if (settings.FirstRun) { settings.FirstRun = false; settings.Save(); }
            UpdateMenu();
        }

        public static Icon LoadIcon(string name)
        {
            try
            {
                var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("DayneJerWallpapers.assets." + name);
                return s == null ? null : new Icon(s);
            }
            catch { return null; }
        }

        ContextMenuStrip BuildMenu()
        {
            var m = new ContextMenuStrip();
            m.Items.Add("Open wallpapers", null, (_, __) => ShowLibrary()).Font = new Font(m.Font, FontStyle.Bold);
            pauseItem = new ToolStripMenuItem("Pause wallpapers", null, (_, __) => { manager.Paused = !manager.Paused; });
            m.Items.Add(pauseItem);
            m.Items.Add("Turn off wallpapers", null, async (_, __) => await manager.ClearAllAsync());
            m.Items.Add(new ToolStripSeparator());

            var opts = new ToolStripMenuItem("Settings");
            opts.DropDownItems.Add(Toggle("Start with Windows", () => settings.StartWithWindows, v => { settings.StartWithWindows = v; WindowsStartup.Apply(v); }));
            opts.DropDownItems.Add(Toggle("Pause when a window covers the screen", () => settings.PauseWhenCovered, v => settings.PauseWhenCovered = v));
            opts.DropDownItems.Add(Toggle("Pause on battery", () => settings.PauseOnBattery, v => settings.PauseOnBattery = v));
            opts.DropDownItems.Add(Toggle("Match the normal Windows wallpaper", () => settings.MatchStillWallpaper, v => settings.MatchStillWallpaper = v));
            opts.DropDownItems.Add(new ToolStripSeparator());
            opts.DropDownItems.Add("Open app folder", null, (_, __) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Paths.Root}\"") { UseShellExecute = true }));
            m.Items.Add(opts);
            m.Items.Add("Website", null, (_, __) => Process.Start(new ProcessStartInfo(Library.Site) { UseShellExecute = true }));
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Exit", null, (_, __) => ExitThread());
            m.Opening += (_, __) => UpdateMenu();
            return m;
        }

        ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set)
        {
            var item = new ToolStripMenuItem(text) { Checked = get(), CheckOnClick = true };
            item.CheckedChanged += (_, __) => { set(item.Checked); settings.Save(); manager.SettingsChanged(); };
            return item;
        }

        void UpdateMenu()
        {
            if (pauseItem != null) pauseItem.Text = manager.Paused ? "Resume wallpapers" : "Pause wallpapers";
            window?.SendState();
        }

        void ShowLibrary()
        {
            if (window == null || window.IsDisposed)
            {
                window = new LibraryWindow(manager, settings);
                window.FormClosed += (_, __) => window = null;
                window.Show();
            }
            if (window.WindowState == FormWindowState.Minimized) window.WindowState = FormWindowState.Normal;
            window.Activate();
        }

        protected override void ExitThreadCore()
        {
            showWait?.Unregister(null);
            window?.Close();
            tray.Visible = false;
            tray.Dispose();
            manager.Dispose();
            base.ExitThreadCore();
        }
    }
}
