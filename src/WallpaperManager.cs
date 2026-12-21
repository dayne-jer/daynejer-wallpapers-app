using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace DayneJerWallpapers
{
    public sealed class MonitorInfo
    {
        public string key { get; set; }      // Windows device name
        public int order { get; set; }       // 0 = leftmost
        public bool primary { get; set; }    // main monitor (icons + taskbar)
        public int w { get; set; }
        public int h { get; set; }
        public string id { get; set; }       // wallpaper on it, or null
    }

    /// <summary>Runs one video player per monitor behind the desktop icons and keeps it there.</summary>
    internal sealed class WallpaperManager : IDisposable
    {
        sealed class Slot { public MpvPlayer Player; public string Id; public Rectangle Bounds; public int Restarts; }

        readonly Settings settings;
        readonly DesktopLayer layer = new();
        readonly Dictionary<string, Slot> slots = new();
        readonly PauseMonitor pause;
        readonly Timer health = new() { Interval = 2000 };
        readonly ShellWatcher shell;
        bool disposing, rebuilding;
        public event Action StateChanged;

        public WallpaperManager(Settings settings)
        {
            this.settings = settings;
            pause = new PauseMonitor(() => settings) { ForcePauseAll = settings.PausedByUser };
            pause.Changed += OnPauseChanged;
            health.Tick += (_, __) => HealthCheck();
            SystemEvents.DisplaySettingsChanged += OnDisplays;
            shell = new ShellWatcher(() => { Log.I("Taskbar re-created (Explorer restarted)"); _ = RebuildAsync(1500); });
        }

        public static Screen[] OrderedScreens() => Screen.AllScreens.OrderBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).ToArray();

        public List<MonitorInfo> Monitors()
        {
            var list = new List<MonitorInfo>();
            var screens = OrderedScreens();
            for (int i = 0; i < screens.Length; i++)
            {
                var s = screens[i];
                slots.TryGetValue(s.DeviceName, out var slot);
                list.Add(new MonitorInfo { key = s.DeviceName, order = i, primary = s.Primary, w = s.Bounds.Width, h = s.Bounds.Height, id = slot?.Id });
            }
            return list;
        }

        public bool Paused
        {
            get => settings.PausedByUser;
            set
            {
                Log.I(value ? "User paused all wallpapers" : "User resumed wallpapers");
                settings.PausedByUser = value; pause.ForcePauseAll = value; settings.Save();
                // Pause/resume every player straight away, then let the pause monitor take over again.
                foreach (var slot in slots.Values.ToList()) if (slot.Player.Running) _ = slot.Player.SetPaused(value, force: true);
                pause.Reset(); StateChanged?.Invoke();
            }
        }

        public async Task StartAsync()
        {
            if (!layer.Setup()) Log.W("Desktop layer not ready yet; will retry");
            foreach (var s in OrderedScreens())
                if (settings.Screens.TryGetValue(s.DeviceName, out var id) && Library.Has(id))
                    await StartSlot(s, id);
            UpdatePauseScreens();
            pause.Start();
            health.Start();
        }

        /// <summary>Put wallpapers on monitors (monitor key → wallpaper id; null id removes the wallpaper). Downloads first if needed.</summary>
        public async Task<bool> ApplyAsync(Dictionary<string, string> map, IProgress<double> progress = null)
        {
            var ids = map.Values.Where(v => v != null).Distinct().ToList();
            for (int i = 0; i < ids.Count; i++)
            {
                int k = i;
                var p = progress == null ? null : new Progress<double>(x => progress.Report((k + x) / ids.Count));
                if (!await Library.EnsureAsync(ids[i], p)) return false;
            }
            var screens = OrderedScreens();
            foreach (var (key, id) in map)
            {
                var screen = screens.FirstOrDefault(s => s.DeviceName == key);
                if (screen == null) continue;
                if (id == null) { RemoveSlot(key); settings.Screens.Remove(key); continue; }
                settings.Screens[key] = id;
                if (settings.MatchStillWallpaper) StillWallpaper.Set(screen.Bounds, Library.PosterPath(id));
                if (slots.TryGetValue(key, out var slot) && slot.Player.Running)
                {
                    if (slot.Id != id) { slot.Id = id; await slot.Player.Load(Library.VideoPath(id)); }
                }
                else await StartSlot(screen, id);
            }
            settings.Save();
            // Changing the Windows wallpaper can make Explorer rebuild the desktop layer; re-check right away.
            await Task.Delay(800);
            HealthCheck();
            UpdatePauseScreens();
            pause.Reset();
            StateChanged?.Invoke();
            return true;
        }

        /// <summary>Stop every live wallpaper (the matching still picture stays as the normal Windows wallpaper).</summary>
        public Task ClearAllAsync()
        {
            foreach (var key in slots.Keys.ToList()) RemoveSlot(key);
            settings.Screens.Clear();
            settings.Save();
            UpdatePauseScreens(); pause.Reset();
            if (layer.Parent != IntPtr.Zero) Native.RedrawWindow(layer.Parent, IntPtr.Zero, IntPtr.Zero, Native.RDW_INVALIDATE | Native.RDW_ALLCHILDREN | Native.RDW_UPDATENOW);
            StateChanged?.Invoke();
            return Task.CompletedTask;
        }

        /// <summary>A pause setting changed: re-check straight away.</summary>
        public void SettingsChanged() => pause.Reset();

        async Task StartSlot(Screen screen, string id)
        {
            RemoveSlot(screen.DeviceName);
            var player = new MpvPlayer();
            var slot = new Slot { Player = player, Id = id, Bounds = screen.Bounds };
            slots[screen.DeviceName] = slot;
            if (!await player.StartAsync(Library.VideoPath(id))) { Log.E($"Player failed on {screen.DeviceName}"); return; }
            player.Exited += () => OnPlayerExited(screen.DeviceName, player);
            if (!layer.Alive) layer.Setup();
            if (!layer.Attach(player.Window, screen.Bounds)) Log.E($"Attach failed on {screen.DeviceName}");
        }

        void OnPlayerExited(string key, MpvPlayer player)
        {
            if (disposing) return;
            // mpv stopped by itself (crash, driver reset...): start it again a few times, then give up.
            MainThread.Post(async () =>
            {
                if (!slots.TryGetValue(key, out var slot) || slot.Player != player) return;
                if (++slot.Restarts > 3) { Log.E($"Player on {key} keeps stopping; giving up"); return; }
                var screen = OrderedScreens().FirstOrDefault(s => s.DeviceName == key);
                if (screen == null) return;
                await Task.Delay(2000);
                int restarts = slot.Restarts;
                await StartSlot(screen, slot.Id);
                if (slots.TryGetValue(key, out var again)) again.Restarts = restarts;
                UpdatePauseScreens(); pause.Reset();
            });
        }

        void RemoveSlot(string key)
        {
            if (!slots.Remove(key, out var slot)) return;
            slot.Player.Dispose();
        }

        void UpdatePauseScreens()
        {
            var keys = slots.Keys.ToList();
            pause.Screens = keys.Select(k => slots[k].Bounds).ToArray();
            pauseKeys = keys;
        }
        List<string> pauseKeys = new();

        async void OnPauseChanged(bool[] paused)
        {
            Log.I("Pause state: " + string.Join(",", paused.Select((p, i) => (i < pauseKeys.Count ? pauseKeys[i] : "?") + "=" + (p ? "paused" : "playing"))));
            for (int i = 0; i < paused.Length && i < pauseKeys.Count; i++)
                if (slots.TryGetValue(pauseKeys[i], out var slot) && slot.Player.Running)
                    await slot.Player.SetPaused(paused[i]);
        }

        void OnDisplays(object s, EventArgs e) { Log.I("Displays changed"); _ = RebuildAsync(1000); }

        /// <summary>Monitors changed or Explorer restarted: find the desktop layer again and put every player back.</summary>
        public async Task RebuildAsync(int delayMs = 0)
        {
            if (rebuilding || disposing) return;
            rebuilding = true;
            try
            {
                if (delayMs > 0) await Task.Delay(delayMs);
                layer.Setup();
                var screens = OrderedScreens();
                foreach (var key in slots.Keys.ToList())
                    if (!screens.Any(s => s.DeviceName == key)) RemoveSlot(key); // monitor unplugged (setting kept for when it returns)
                foreach (var screen in screens)
                {
                    if (slots.TryGetValue(screen.DeviceName, out var slot) && slot.Player.Running)
                    {
                        slot.Bounds = screen.Bounds;
                        layer.Attach(slot.Player.Window, screen.Bounds);
                    }
                    else if (settings.Screens.TryGetValue(screen.DeviceName, out var id) && Library.Has(id))
                        await StartSlot(screen, id);
                }
                UpdatePauseScreens(); pause.Reset();
                StateChanged?.Invoke();
            }
            catch (Exception e) { Log.E("Rebuild failed", e); }
            finally { rebuilding = false; }
        }

        void HealthCheck()
        {
            if (rebuilding || slots.Count == 0) return;
            if (!layer.Alive) { Log.W("Desktop layer gone; rebuilding"); _ = RebuildAsync(); return; }
            foreach (var slot in slots.Values)
                if (slot.Player.Running && !layer.IsAttached(slot.Player.Window))
                {
                    Log.W("Wallpaper window detached; re-attaching");
                    _ = RebuildAsync();
                    return;
                }
            layer.EnsureWorkerWAtBottom();
        }

        public void Dispose()
        {
            disposing = true;
            health.Dispose(); pause.Dispose(); shell.Dispose();
            SystemEvents.DisplaySettingsChanged -= OnDisplays;
            foreach (var s in slots.Values) s.Player.Dispose();
            slots.Clear();
            // Repaint the desktop so the still wallpaper shows straight away.
            if (layer.Parent != IntPtr.Zero) Native.RedrawWindow(layer.Parent, IntPtr.Zero, IntPtr.Zero, Native.RDW_INVALIDATE | Native.RDW_ALLCHILDREN | Native.RDW_UPDATENOW);
        }
    }

    /// <summary>Hidden window that hears Windows announce a new taskbar (sent when Explorer restarts).</summary>
    internal sealed class ShellWatcher : NativeWindow, IDisposable
    {
        readonly uint msg = Native.RegisterWindowMessage("TaskbarCreated");
        readonly Action onRestart;
        public ShellWatcher(Action onRestart) { this.onRestart = onRestart; CreateHandle(new CreateParams { Caption = "DJW shell watcher" }); }
        protected override void WndProc(ref Message m)
        {
            if ((uint)m.Msg == msg) onRestart();
            base.WndProc(ref m);
        }
        public void Dispose() => DestroyHandle();
    }

    internal static class MainThread
    {
        public static System.Threading.SynchronizationContext Context;
        public static void Post(Action a) => Context?.Post(_ => a(), null);
        public static void Post(Func<Task> a) => Context?.Post(async _ => await a(), null);
    }
}
