using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace DayneJerWallpapers
{
    internal static class Paths
    {
        public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DayneJer Wallpapers");
        public static readonly string Library = Path.Combine(Root, "Library");
        public static readonly string Settings = Path.Combine(Root, "settings.json");
        public static readonly string LogFile = Path.Combine(Root, "log.txt");
        public static readonly string WebData = Path.Combine(Root, "WebView");
        public static string AppDir => AppContext.BaseDirectory;
        public static string Mpv => Path.Combine(AppDir, "mpv", "mpv.exe");
        static Paths() { Directory.CreateDirectory(Library); }
    }

    internal static class Log
    {
        static readonly object gate = new object();
        static Log() { try { if (File.Exists(Paths.LogFile) && new FileInfo(Paths.LogFile).Length > 2_000_000) File.Delete(Paths.LogFile); } catch { } }
        static void Write(string lvl, string msg)
        {
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {lvl} {msg}";
            Debug.WriteLine(line);
            try { lock (gate) File.AppendAllText(Paths.LogFile, line + Environment.NewLine); } catch { }
        }
        public static void I(string m) => Write("INFO", m);
        public static void W(string m) => Write("WARN", m);
        public static void E(string m, Exception e = null) => Write("ERROR", e == null ? m : $"{m}: {e}");
    }

    /// <summary>All video player processes go in this job: Windows closes them automatically if the app exits or crashes.</summary>
    internal static class ChildProcesses
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BASIC { public long a, b; public uint LimitFlags; public UIntPtr c, d; public uint e; public UIntPtr f; public uint g, h; }
        [StructLayout(LayoutKind.Sequential)]
        struct IO { public ulong a, b, c, d, e, f; }
        [StructLayout(LayoutKind.Sequential)]
        struct EXT { public BASIC Basic; public IO Io; public UIntPtr p, j, pu, ju; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref EXT info, int len);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr proc);
        static readonly IntPtr job;
        static ChildProcesses()
        {
            job = CreateJobObject(IntPtr.Zero, null);
            var info = new EXT(); info.Basic.LimitFlags = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (!SetInformationJobObject(job, 9, ref info, Marshal.SizeOf<EXT>())) Log.W("Job object setup failed");
        }
        public static void Add(Process p) { try { AssignProcessToJobObject(job, p.Handle); } catch (Exception e) { Log.W("Job assign failed: " + e.Message); } }
    }
}
