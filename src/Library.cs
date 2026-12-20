using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace DayneJerWallpapers
{
    public sealed class WallpaperInfo
    {
        public string id { get; set; }
        public string t { get; set; }
        public int r { get; set; }
    }

    /// <summary>The wallpapers live on the website; the app downloads each one the first time it is used and keeps it.</summary>
    internal static class Library
    {
        public const string Site = "https://dayne-jer.github.io/wallpapers/";
        static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(5) };
        static readonly string CatalogCache = Path.Combine(Paths.Root, "catalog.json");

        public static string VideoPath(string id) => Path.Combine(Paths.Library, Safe(id) + ".mp4");
        public static string PosterPath(string id) => Path.Combine(Paths.Library, Safe(id) + ".jpg");
        public static bool Has(string id) => File.Exists(VideoPath(id));

        static string Safe(string id)
        {
            foreach (var c in id) if (!(char.IsLetterOrDigit(c) || c == '-' || c == '_')) throw new ArgumentException("bad wallpaper id");
            return id;
        }

        public static async Task<List<WallpaperInfo>> CatalogAsync()
        {
            try
            {
                var json = await http.GetStringAsync(Site + "catalog.json?t=" + DateTime.UtcNow.Ticks);
                File.WriteAllText(CatalogCache, json);
                return JsonSerializer.Deserialize<List<WallpaperInfo>>(json);
            }
            catch (Exception e)
            {
                Log.W("Catalog download failed, using saved copy: " + e.Message);
                try { return JsonSerializer.Deserialize<List<WallpaperInfo>>(File.ReadAllText(CatalogCache)); } catch { return new List<WallpaperInfo>(); }
            }
        }

        /// <summary>Make sure the video and its still picture are on disk. Reports progress 0..1.</summary>
        public static async Task<bool> EnsureAsync(string id, IProgress<double> progress = null)
        {
            try
            {
                if (!File.Exists(PosterPath(id))) await Download(Site + id + ".jpg", PosterPath(id), null);
                if (!File.Exists(VideoPath(id))) await Download(Site + id + ".mp4", VideoPath(id), progress);
                progress?.Report(1);
                return true;
            }
            catch (Exception e) { Log.E($"Download of {id} failed", e); return false; }
        }

        static async Task Download(string url, string dest, IProgress<double> progress)
        {
            var tmp = dest + ".part";
            using (var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                long total = resp.Content.Headers.ContentLength ?? -1, done = 0;
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = File.Create(tmp);
                var buf = new byte[81920]; int n;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
            File.Move(tmp, dest, true);
            Log.I($"Downloaded {Path.GetFileName(dest)}");
        }
    }
}
