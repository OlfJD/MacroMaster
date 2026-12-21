using System.Globalization;
using MacroMaster.Core.Models;
using MacroMaster.Core.Native;

namespace MacroMaster.UI.Editor;

/// <summary>The line under "Steps" in the editor: how many there are and how long one run takes.</summary>
public static class StepSummary
{
    public static string Describe(IReadOnlyCollection<MacroAction> steps)
    {
        var (ms, waitsForPixel) = Estimate(steps);
        string count = steps.Count == 1 ? "1 step" : $"{steps.Count} steps";
        string time = ms < 1 ? (waitsForPixel ? "takes until the pixel shows up" : "takes no time")
                             : $"takes about {Duration(ms)}" + (waitsForPixel ? ", plus waiting for a pixel" : "");
        return $"{count} · {time}";
    }

    /// <summary>Milliseconds one run takes, counted the way the engine plays it (repeat blocks, nested ones too).</summary>
    public static (double Ms, bool WaitsForPixel) Estimate(IEnumerable<MacroAction> steps)
    {
        double ms = 0; // double: nested repeats of long waits don't fit a long
        bool waitsForPixel = false;
        var open = new Stack<(double Before, int Times)>();

        foreach (var a in steps)
        {
            switch (a.Type)
            {
                case ActionType.Delay:
                    ms += Math.Max(0, a.DelayMs);
                    break;
                case ActionType.KeyTap or ActionType.MouseClick:
                    ms += Math.Max(1, a.DelayMs);
                    break;
                case ActionType.Text:
                    ms += (double)InputSimulator.MsPerLetter * (a.TextContent?.Length ?? 0);
                    break;
                case ActionType.WaitForPixel:
                    waitsForPixel = true;
                    break;
                case ActionType.RepeatStart:
                    open.Push((ms, Math.Clamp(a.RepeatCount, 1, 100000)));
                    ms = 0;
                    break;
                case ActionType.RepeatEnd when open.Count > 0:
                    var (before, times) = open.Pop();
                    ms = before + ms * times;
                    break;
            }
        }

        // A start without its end repeats nothing
        while (open.Count > 0) ms += open.Pop().Before;
        return (ms, waitsForPixel);
    }

    private static string Duration(double ms)
    {
        if (ms < 1000) return $"{ms:0} ms";
        if (ms < 60_000) return (ms / 1000).ToString("0.##", CultureInfo.InvariantCulture) + " s";
        if (ms < 3_600_000)
        {
            long s = (long)Math.Round(ms / 1000);
            return s % 60 == 0 ? $"{s / 60} min" : $"{s / 60} min {s % 60} s";
        }
        return (ms / 3_600_000).ToString("0.#", CultureInfo.InvariantCulture) + " h";
    }
}
