using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace DayneJerWallpapers
{
    /// <summary>
    /// Sets the normal Windows wallpaper of each monitor to a still picture of its live wallpaper, so there's no flash of
    /// the old wallpaper while the app starts, and the desktop still looks right if the app is closed (Lively's DesktopAutoWallpaper).
    /// </summary>
    internal static class StillWallpaper
    {
        [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDesktopWallpaper
        {
            void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
            [return: MarshalAs(UnmanagedType.LPWStr)] string GetMonitorDevicePathAt(uint index);
            uint GetMonitorDevicePathCount();
            Native.RECT GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID);
            void SetBackgroundColor(uint color);
            uint GetBackgroundColor();
            void SetPosition(int position);
            int GetPosition();
        }
        [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")] class DesktopWallpaperClass { }
        const int DWPOS_FILL = 4;

        /// <summary>Set the still picture for the monitor whose area matches <paramref name="bounds"/>.</summary>
        public static void Set(Rectangle bounds, string imagePath)
        {
            try
            {
                var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
                dw.SetPosition(DWPOS_FILL);
                uint n = dw.GetMonitorDevicePathCount();
                for (uint i = 0; i < n; i++)
                {
                    var id = dw.GetMonitorDevicePathAt(i);
                    Native.RECT r;
                    try { r = dw.GetMonitorRECT(id); } catch { continue; } // monitor not attached
                    if (r.Left == bounds.Left && r.Top == bounds.Top && r.Width == bounds.Width && r.Height == bounds.Height)
                    {
                        if (!string.Equals(dw.GetWallpaper(id), imagePath, StringComparison.OrdinalIgnoreCase))
                            dw.SetWallpaper(id, imagePath);
                        return;
                    }
                }
                Log.W($"No monitor matched {bounds} for still wallpaper");
            }
            catch (Exception e) { Log.W("Still wallpaper failed: " + e.Message); }
        }
    }
}
