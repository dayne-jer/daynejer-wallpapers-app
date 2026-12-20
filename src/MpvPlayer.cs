using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace DayneJerWallpapers
{
    /// <summary>
    /// One mpv video player per monitor. Same approach as Lively's VideoMpvPlayer: mpv opens its own window off-screen,
    /// we move that window behind the desktop icons, and control it (pause / play / change video) over a named pipe.
    /// </summary>
    internal sealed class MpvPlayer : IDisposable
    {
        readonly string pipe = "djw-mpv-" + Guid.NewGuid().ToString("N");
        Process proc;
        public IntPtr Window { get; private set; }
        public string File { get; private set; }
        public bool Paused { get; private set; }
        public bool Running => proc != null && !proc.HasExited;
        public event Action Exited;

        public async Task<bool> StartAsync(string file)
        {
            File = file;
            var args = new StringBuilder()
                .Append("--no-config --idle=yes --force-window=yes --loop-file=inf --keep-open=yes ")
                .Append("--no-audio --mute=yes --no-osc --no-osd-bar --osd-level=0 --no-input-default-bindings --input-vo-keyboard=no ")
                .Append("--input-cursor=no --cursor-autohide=no --no-window-dragging --no-border --stop-screensaver=no ")
                .Append("--media-controls=no --hwdec=auto-safe --keepaspect=yes --panscan=1.0 --background=color --background-color=#000000 ")
                .Append("--geometry=-9999:-9999 --autofit=320x180 --window-minimized=yes --taskbar-progress=no --title=DJWallpaper ")
                .Append("--msg-level=all=warn --log-file=").Append(Quote(Path.Combine(Paths.Root, "mpv.log"))).Append(' ')
                .Append("--input-ipc-server=").Append(pipe).Append(' ')
                .Append(Quote(file))
                .ToString();
            try
            {
                proc = new Process
                {
                    StartInfo = new ProcessStartInfo(Paths.Mpv, args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(Paths.Mpv) },
                    EnableRaisingEvents = true
                };
                proc.Exited += (_, __) => { Log.W("mpv exited"); Exited?.Invoke(); };
                proc.Start();
                ChildProcesses.Add(proc);
            }
            catch (Exception e) { Log.E("Could not start mpv", e); return false; }

            // Wait for mpv's window (up to 10 s).
            for (int i = 0; i < 100 && Window == IntPtr.Zero; i++)
            {
                await Task.Delay(100);
                if (proc.HasExited) return false;
                proc.Refresh();
                Window = proc.MainWindowHandle;
            }
            if (Window == IntPtr.Zero) { Log.E("mpv window not found"); return false; }
            Log.I($"mpv started {Path.GetFileName(file)} hwnd={Window}");
            return true;
        }

        public Task Load(string file) { File = file; return Send("loadfile", file, "replace"); }
        public async Task SetPaused(bool pause)
        {
            if (pause == Paused) return;
            Paused = pause;
            await Send("set_property", "pause", pause);
        }

        async Task Send(params object[] command)
        {
            var json = new StringBuilder("{\"command\":[");
            for (int i = 0; i < command.Length; i++)
            {
                if (i > 0) json.Append(',');
                json.Append(command[i] switch
                {
                    bool b => b ? "true" : "false",
                    string s => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"",
                    _ => command[i].ToString()
                });
            }
            json.Append("]}\n");
            try
            {
                using var client = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous);
                using var cts = new CancellationTokenSource(1500);
                await client.ConnectAsync(cts.Token);
                var bytes = Encoding.UTF8.GetBytes(json.ToString());
                await client.WriteAsync(bytes, 0, bytes.Length, cts.Token);
                await client.FlushAsync(cts.Token);
            }
            catch (Exception e) { Log.W($"mpv command failed ({command[0]}): {e.Message}"); }
        }

        static string Quote(string s) => "\"" + s + "\"";

        public void Dispose()
        {
            try { if (proc != null && !proc.HasExited) { proc.Kill(); proc.WaitForExit(1000); } } catch { }
            proc?.Dispose(); proc = null; Window = IntPtr.Zero;
        }
    }
}
