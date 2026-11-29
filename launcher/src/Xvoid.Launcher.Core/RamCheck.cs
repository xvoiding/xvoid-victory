using System.Diagnostics;

namespace Xvoid.Launcher.Core;

public sealed record MemoryHog(string Name, double Gb);
public enum RamLevel { Fine, Low, Critical }
public sealed record RamNotice(RamLevel Level, string Text);

/// <summary>
/// Free RAM before Play. Two runs on an RTX 4060 laptop with 32 GB ended with an access violation about a minute into
/// loading; both logged the PC down to 13 and 45 MB of free physical memory (another program held most of the RAM), and the
/// one clean run kept 2.6 GB free. The limits are a judgment from those logs, scaled down for PCs with less RAM, and the check
/// only warns: it never stops a start.
/// </summary>
public static class RamCheck
{
    public static double LowGb(double ramGb) => Math.Min(6, ramGb * 0.25);
    public static double CriticalGb(double ramGb) => Math.Min(3, ramGb * 0.12);

    /// <summary>Fine when the amount is unknown (a failed read is not a warning).</summary>
    public static RamLevel Level(double ramGb, double freeGb)
    {
        if (ramGb <= 0) return RamLevel.Fine;
        if (freeGb < CriticalGb(ramGb)) return RamLevel.Critical;
        if (freeGb < LowGb(ramGb)) return RamLevel.Low;
        return RamLevel.Fine;
    }

    static readonly HashSet<string> Ignored = new(StringComparer.OrdinalIgnoreCase)
    {
        "Idle", "System", "Registry", "Memory Compression", "victory", "xvoid-launcher", "Xvoid.Launcher",
    };

    static readonly Dictionary<string, string> Friendly = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome"] = "Chrome", ["msedge"] = "Edge", ["firefox"] = "Firefox", ["brave"] = "Brave", ["opera"] = "Opera",
        ["ollama"] = "Ollama", ["ollama_llama_server"] = "Ollama", ["Code"] = "VS Code", ["vmmem"] = "WSL / virtual machine",
        ["vmmemWSL"] = "WSL", ["Discord"] = "Discord", ["Spotify"] = "Spotify",
    };

    /// <summary>Programs added up by name, biggest first; the ones under <paramref name="minGb"/> and the system's own are left out.</summary>
    public static IReadOnlyList<MemoryHog> Group(IEnumerable<(string Name, long Bytes)> processes, int top = 4, double minGb = 1.0) =>
        processes
            .Where(p => !Ignored.Contains(p.Name))
            .GroupBy(p => Friendly.TryGetValue(p.Name, out var f) ? f : p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new MemoryHog(g.Key, g.Sum(p => p.Bytes) / (1024.0 * 1024 * 1024)))
            .Where(h => h.Gb >= minGb)
            .OrderByDescending(h => h.Gb)
            .Take(top)
            .ToList();

    /// <summary>The programs holding the most RAM right now. A process that cannot be read is skipped.</summary>
    public static IReadOnlyList<MemoryHog> ReadHogs(int top = 4)
    {
        var list = new List<(string, long)>();
        try
        {
            foreach (var p in Process.GetProcesses())
            {
                try { list.Add((p.ProcessName, p.WorkingSet64)); }
                catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
                finally { p.Dispose(); }
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or PlatformNotSupportedException) { }
        return Group(list, top);
    }

    public static RamNotice? Evaluate(double ramGb, double freeGb, IReadOnlyList<MemoryHog> hogs, bool frameGeneration)
    {
        var level = Level(ramGb, freeGb);
        if (level == RamLevel.Fine) return null;
        var who = hogs.Count == 0 ? "" : " Using the most: " + string.Join(", ", hogs.Select(h => $"{h.Name} {h.Gb:0.0} GB")) + ".";
        var text = level == RamLevel.Critical
            ? $"Only {freeGb:0.0} GB of RAM is free. A run that starts like this is likely to crash while it loads. Close other big programs first" +
              (frameGeneration ? "; if you cannot, turn frame generation off in Settings." : ".") + who
            : $"Only {freeGb:0.0} GB of RAM is free. The game can run out of memory while it loads; close other big programs first." + who;
        return new RamNotice(level, text);
    }
}
