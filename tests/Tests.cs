using System;
using System.Drawing;
using DayneJerWallpapers;

static class Tests
{
    static int fails, runs;
    static void Check(string name, bool got, bool want)
    {
        runs++;
        if (got != want) { fails++; Console.WriteLine($"FAIL {name}: got {got}, want {want}"); }
        else Console.WriteLine($"ok   {name}");
    }
    static Rectangle R(int x, int y, int w, int h) => new Rectangle(x, y, w, h);

    static int Main()
    {
        var left = R(0, 0, 1920, 1080);
        var right = R(1920, 0, 2560, 1440);
        Check("empty desktop plays", Coverage.IsCovered(left, new Rectangle[0]), false);
        Check("small window plays", Coverage.IsCovered(left, new[] { R(100, 100, 800, 600) }), false);
        Check("maximised window pauses", Coverage.IsCovered(left, new[] { R(100, 100, 400, 300) }, new[] { true }), true);
        Check("near full-screen window pauses", Coverage.IsCovered(left, new[] { R(0, 0, 1920, 1040) }), true);
        Check("half the screen plays", Coverage.IsCovered(left, new[] { R(0, 0, 960, 1080) }), false);
        Check("two halves together pause", Coverage.IsCovered(left, new[] { R(0, 0, 960, 1080), R(960, 0, 960, 1080) }), true);
        Check("three quarters plays", Coverage.IsCovered(left, new[] { R(0, 0, 1440, 1080) }), false);
        Check("window on other monitor ignored", Coverage.IsCovered(left, new[] { R(1920, 0, 2560, 1440) }), false);
        Check("right monitor full window pauses", Coverage.IsCovered(right, new[] { R(1920, 0, 2560, 1400) }), true);
        Check("snapped thirds pause", Coverage.IsCovered(right, new[] { R(1920, 0, 853, 1440), R(2773, 0, 853, 1440), R(3626, 0, 854, 1440) }), true);
        Check("window hanging off edge counts only overlap", Coverage.IsCovered(left, new[] { R(-500, 0, 1500, 1080) }), false);

        runs++;
        int on = Coverage.MostlyOn(R(1800, 100, 600, 400), new[] { left, right });
        if (on != 1) { fails++; Console.WriteLine($"FAIL straddling window goes to right monitor: got {on}"); } else Console.WriteLine("ok   straddling window goes to right monitor");
        runs++;
        on = Coverage.MostlyOn(R(5000, 0, 100, 100), new[] { left, right });
        if (on != -1) { fails++; Console.WriteLine($"FAIL off-screen window: got {on}"); } else Console.WriteLine("ok   off-screen window");

        Console.WriteLine($"{runs - fails}/{runs} passed");
        return fails == 0 ? 0 : 1;
    }
}
