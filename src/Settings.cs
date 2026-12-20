using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace DayneJerWallpapers
{
    public sealed class Settings
    {
        /// <summary>Which wallpaper is on which monitor (Windows device name, e.g. \\.\DISPLAY1 → wallpaper id).</summary>
        public Dictionary<string, string> Screens { get; set; } = new();
        public bool PauseWhenCovered { get; set; } = true;
        public bool PauseOnBattery { get; set; } = false;
        public bool StartWithWindows { get; set; } = true;
        public bool MatchStillWallpaper { get; set; } = true;
        public bool FirstRun { get; set; } = true;
        public bool PausedByUser { get; set; } = false;

        static readonly JsonSerializerOptions opts = new() { WriteIndented = true };

        public static Settings Load()
        {
            try { if (File.Exists(Paths.Settings)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(Paths.Settings)) ?? new Settings(); }
            catch (Exception e) { Log.W("Settings unreadable, using defaults: " + e.Message); }
            return new Settings();
        }

        public void Save()
        {
            try
            {
                var tmp = Paths.Settings + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, opts));
                File.Move(tmp, Paths.Settings, true);
            }
            catch (Exception e) { Log.W("Could not save settings: " + e.Message); }
        }
    }

    internal static class WindowsStartup
    {
        const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "DayneJer Wallpapers";
        public static void Apply(bool on)
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(Key, true) ?? Registry.CurrentUser.CreateSubKey(Key);
                var exe = Environment.ProcessPath;
                if (on && exe != null) k.SetValue(Name, $"\"{exe}\" --startup");
                else if (k.GetValue(Name) != null) k.DeleteValue(Name, false);
            }
            catch (Exception e) { Log.W("Startup setting failed: " + e.Message); }
        }
    }
}
