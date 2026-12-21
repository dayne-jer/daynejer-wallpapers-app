using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text.Json;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace DayneJerWallpapers
{
    /// <summary>The library is the website itself, opened in "app mode": Download buttons become "Set as wallpaper".</summary>
    internal sealed class LibraryWindow : Form
    {
        const string Origin = "https://dayne-jer.github.io";
        readonly WallpaperManager manager;
        readonly Settings settings;
        readonly WebView2 web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(11, 13, 23) };
        bool ready;

        public LibraryWindow(WallpaperManager manager, Settings settings)
        {
            this.manager = manager; this.settings = settings;
            Text = "DayneJer Wallpapers";
            Icon = TrayApp.LoadIcon("app.ico") ?? Icon;
            BackColor = Color.FromArgb(11, 13, 23);
            StartPosition = FormStartPosition.CenterScreen;
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(1500, wa.Width - 80), Math.Min(950, wa.Height - 60));
            MinimumSize = new Size(760, 520);
            Controls.Add(web);
            Load += async (_, __) => await InitAsync();
        }

        async System.Threading.Tasks.Task InitAsync()
        {
            try
            {
                var env = await CoreWebView2Environment.CreateAsync(null, Paths.WebData);
                await web.EnsureCoreWebView2Async(env);
            }
            catch (Exception e)
            {
                Log.E("WebView2 unavailable", e);
                var r = MessageBox.Show(this,
                    "The library needs Microsoft Edge WebView2, which is missing on this PC.\n\nOpen the Microsoft download page now? (It's free and quick.)",
                    "DayneJer Wallpapers", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r == DialogResult.Yes) Process.Start(new ProcessStartInfo("https://go.microsoft.com/fwlink/p/?LinkId=2124703") { UseShellExecute = true });
                Close();
                return;
            }
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = Debugger.IsAttached;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.WebMessageReceived += OnMessage;
            // "Full screen" on the page: make the window truly full screen (borderless, over the taskbar), and back.
            core.ContainsFullScreenElementChanged += (_, __) => SetFullScreen(core.ContainsFullScreenElement);
            // Links that leave the site (X, itch.io...) open in the normal browser.
            core.NewWindowRequested += (_, e) => { e.Handled = true; OpenOutside(e.Uri); };
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith(Library.Site, StringComparison.OrdinalIgnoreCase)) { e.Cancel = true; OpenOutside(e.Uri); }
            };
            core.NavigationCompleted += (_, e) => { if (!e.IsSuccess) ShowOffline(); };
            web.Source = new Uri(Library.Site + "?app=1");
        }

        static void OpenOutside(string uri)
        {
            if (uri.StartsWith("https://") || uri.StartsWith("http://")) Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }

        void ShowOffline()
        {
            web.CoreWebView2.NavigateToString("<html><body style='background:#0b0d17;color:#e8e8f0;font:16px Segoe UI;display:grid;place-items:center;height:95vh'>" +
                "<div style='text-align:center'><h2>Can't reach the wallpaper library</h2><p>Check your internet connection. Wallpapers already set keep playing.</p>" +
                "<button onclick=\"location.href='" + Library.Site + "?app=1'\" style='background:#ff5c9a;color:#fff;border:0;border-radius:8px;padding:10px 22px;font-size:15px;cursor:pointer'>Try again</button></div></body></html>");
        }

        // ---------- bridge: page ⇄ app ----------

        sealed class Msg
        {
            public string cmd { get; set; }
            public Dictionary<string, string> screens { get; set; }   // monitor order ("0","1"...) → wallpaper id (null = clear)
            public bool on { get; set; }
            public string key { get; set; }
        }

        async void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!e.Source.StartsWith(Origin + "/", StringComparison.OrdinalIgnoreCase)) return;
            Msg m;
            try { m = JsonSerializer.Deserialize<Msg>(e.WebMessageAsJson); } catch { return; }
            if (m == null) return;
            switch (m.cmd)
            {
                case "hello":
                    ready = true;
                    SendState();
                    break;
                case "apply":
                    if (m.screens == null) return;
                    var mons = manager.Monitors();
                    var map = new Dictionary<string, string>();
                    foreach (var (order, id) in m.screens)
                    {
                        if (!int.TryParse(order, out int i)) continue;
                        var mon = mons.FirstOrDefault(x => x.order == i);
                        if (mon != null && (id == null || IsId(id))) map[mon.key] = id;
                    }
                    if (map.Count == 0) return;
                    Post(new { type = "busy", on = true });
                    var progress = new Progress<double>(v => Post(new { type = "progress", v }));
                    bool ok = await manager.ApplyAsync(map, progress);
                    Post(new { type = "applied", ok });
                    SendState();
                    break;
                case "pause":
                    manager.Paused = m.on;
                    break;
                case "quit":
                    Log.I("Quit from the library window");
                    TrayApp.Current?.Quit();
                    break;
                case "clearAll":
                    await manager.ClearAllAsync();
                    SendState();
                    break;
                case "setting":
                    switch (m.key)
                    {
                        case "startup": settings.StartWithWindows = m.on; WindowsStartup.Apply(m.on); break;
                        case "covered": settings.PauseWhenCovered = m.on; break;
                        case "battery": settings.PauseOnBattery = m.on; break;
                        case "still": settings.MatchStillWallpaper = m.on; break;
                        default: return;
                    }
                    settings.Save(); manager.SettingsChanged(); SendState();
                    break;
            }
        }

        FormBorderStyle fsBorder; FormWindowState fsState; Rectangle fsBounds; bool fsOn;
        void SetFullScreen(bool on)
        {
            if (on == fsOn) return;
            fsOn = on;
            if (on)
            {
                fsBorder = FormBorderStyle; fsState = WindowState; fsBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                var screen = Screen.FromControl(this).Bounds;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = FormBorderStyle.None;
                Bounds = screen;
                TopMost = true;
            }
            else
            {
                TopMost = false;
                FormBorderStyle = fsBorder;
                Bounds = fsBounds;
                WindowState = fsState;
            }
        }

        static bool IsId(string id) => id.Length is > 0 and < 80 && id.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_');

        public void SendState()
        {
            if (!ready || web.CoreWebView2 == null) return;
            Post(new
            {
                type = "state",
                version = Application.ProductVersion,
                monitors = manager.Monitors(),
                paused = manager.Paused,
                settings = new { startup = settings.StartWithWindows, covered = settings.PauseWhenCovered, battery = settings.PauseOnBattery, still = settings.MatchStillWallpaper }
            });
        }

        void Post(object o)
        {
            try { web.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(o)); } catch (Exception e) { Log.W("Post failed: " + e.Message); }
        }
    }
}
