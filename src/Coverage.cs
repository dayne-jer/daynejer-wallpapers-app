using System;
using System.Collections.Generic;
using System.Drawing;

namespace DayneJerWallpapers
{
    /// <summary>
    /// Is a monitor covered by windows? Same rule as Lively (WindowUtil.IsDisplayCoveredByWindowGrid):
    /// covered if any window on it is maximised, one window covers 95%+ of it, or all windows together cover 95%+ of it
    /// (measured on a grid of 50 px tiles). Pure logic, no Windows calls, so it can be tested anywhere.
    /// </summary>
    public static class Coverage
    {
        public const int Tile = 50;
        public const double Threshold = 0.05; // uncovered share that still counts as covered

        public static bool IsCovered(Rectangle screen, IReadOnlyList<Rectangle> windows, IReadOnlyList<bool> maximised = null)
        {
            if (windows == null || windows.Count == 0 || screen.Width <= 0 || screen.Height <= 0) return false;
            if (maximised != null) foreach (var m in maximised) if (m) return true;

            int cols = (int)Math.Ceiling(screen.Width / (double)Tile), rows = (int)Math.Ceiling(screen.Height / (double)Tile);
            int total = rows * cols, coveredCount = 0;
            var covered = new bool[rows, cols];
            foreach (var w in windows)
            {
                var r = Rectangle.Intersect(w, screen);
                if (r.Width <= 0 || r.Height <= 0) continue;
                if ((double)r.Width * r.Height >= 0.95 * screen.Width * screen.Height) return true;
                int x0 = Math.Max(0, (r.Left - screen.Left) / Tile), x1 = Math.Min(cols - 1, (r.Right - screen.Left - 1) / Tile);
                int y0 = Math.Max(0, (r.Top - screen.Top) / Tile), y1 = Math.Min(rows - 1, (r.Bottom - screen.Top - 1) / Tile);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                        if (!covered[y, x])
                        {
                            covered[y, x] = true;
                            if ((double)(total - ++coveredCount) / total <= Threshold) return true;
                        }
            }
            return false;
        }

        /// <summary>Which monitor a window mostly sits on (index), or -1.</summary>
        public static int MostlyOn(Rectangle window, IReadOnlyList<Rectangle> screens)
        {
            int best = -1; long bestArea = 0;
            for (int i = 0; i < screens.Count; i++)
            {
                var r = Rectangle.Intersect(window, screens[i]);
                long a = (long)Math.Max(0, r.Width) * Math.Max(0, r.Height);
                if (a > bestArea) { bestArea = a; best = i; }
            }
            return best;
        }
    }
}
