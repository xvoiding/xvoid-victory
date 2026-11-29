using System.Text.RegularExpressions;

namespace Xvoid.Launcher.Core;

/// <summary>Frames rendered a second, ms a frame, draws; Shown is what frame generation puts on the screen (null without it).</summary>
public sealed record FrameStat(double Fps, double Ms, int? Draws, double? Shown = null);
public sealed record MemoryStat(double PrivateGb, double? CommitLeftGb, double? RamFreeGb);
public sealed record WarmProgress(int Done, int Total, int Seconds);
/// <summary>The engine's DLSS line: upscalings and failed ones a frame, and the running total done by DLSS.</summary>
public sealed record DlssFrameStat(double Upscalings, double Failed, long TotalByDlss, double OverBudget = 0);
/// <summary>The engine's frame generation line: presents with it on and off, and frames it has shown.</summary>
public sealed record FrameGenStat(int On, int Off, long Shown);

/// <summary>
/// Reads the engine's log lines (tracing's text format on stderr) and the title bar it sets. The engine's logs are for
/// people, so each pattern is loose and a line that does not match is simply not a statistic.
/// </summary>
public static partial class LogParser
{
    [GeneratedRegex("\u001b\\[[0-9;]*m")]
    private static partial Regex Ansi();

    // "5.8 fps, 172.2 ms/frame (89.5 preparing: ..."
    [GeneratedRegex(@"(?<fps>\d+(?:\.\d+)?) fps,\s+(?<ms>\d+(?:\.\d+)?) ms/frame")]
    private static partial Regex Frame();

    [GeneratedRegex(@"(?<n>\d+) draws/frame")]
    private static partial Regex Draws();

    // Title bar: "Americas | VIctory 5 fps 197.9 ms/frame 3668 draws/frame", and from the NVIDIA engine
    // "... | VIctory-NVIDIA 5 fps (frame gen 10 fps) 197.9 ms/frame 3668 draws/frame" with frame generation on.
    [GeneratedRegex(@"(?<fps>\d+(?:\.\d+)?) fps(?: \(frame gen (?<shown>\d+(?:\.\d+)?) fps\))?\s+(?<ms>\d+(?:\.\d+)?) ms/frame\s+(?<draws>\d+) draws/frame")]
    private static partial Regex Title();

    // "memory: 22820 MB private (14949 MB of it in memory; the PC has 406 MB free and 666 MB left to commit)"
    [GeneratedRegex(@"memory:\s+(?<priv>\d+) MB private", RegexOptions.None)]
    private static partial Regex Private();

    [GeneratedRegex(@"has\s+(?<free>\d+) MB free and (?<left>\d+) MB left to commit")]
    private static partial Regex Commit();

    [GeneratedRegex(@"host wave lanes min=(?<min>\d+) max=(?<max>\d+)")]
    private static partial Regex Wave();

    [GeneratedRegex(@"host view heaps hold (?<n>\d+) views")]
    private static partial Regex Views();

    [GeneratedRegex(@"^(?<done>\d+) of (?<total>\d+), (?<s>\d+) s\s*$")]
    private static partial Regex Warm();

    [GeneratedRegex(@"memory allocation of (?<n>\d+) bytes failed")]
    private static partial Regex Oom();

    // "DLSS per frame: 0.00 upscalings by DLSS, 1.25 failed, 0.00 left to the title's FidelityFX (2 by DLSS so far)"
    // and, once the engine counts upscalings recorded with the card's memory past its budget (upstream #788), "; 1.00 of them
    // with the card's memory past its budget" at the end.
    [GeneratedRegex(@"DLSS per frame: (?<up>\d+(?:\.\d+)?) upscalings by DLSS, (?<failed>\d+(?:\.\d+)?) failed, \d+(?:\.\d+)? left to the title's FidelityFX \((?<total>\d+) by DLSS so far\)(?:; (?<over>\d+(?:\.\d+)?) of them with the card's memory past its budget)?")]
    private static partial Regex DlssPerFrame();

    // "DLSS Frame Generation: 8 presents with it on, 0 off, 0 frames shown by it (status 0x0)"
    [GeneratedRegex(@"DLSS Frame Generation: (?<on>\d+) presents with it on, (?<off>\d+) off, (?<shown>\d+) frames shown by it")]
    private static partial Regex FrameGenLine();

    // "host memory pressure: ... physical_free_mib=13 available_commit_mib=51870 ..."
    [GeneratedRegex(@"physical_free_mib=(?<mb>\d+)")]
    private static partial Regex PhysicalFree();

    // The game's own crash report: "parameter `system.memory.free`, value: `1642520`" (KB).
    [GeneratedRegex(@"`system\.memory\.free`, value: `(?<kb>\d+)`")]
    private static partial Regex ReportFree();

    public static string Clean(string line) => Ansi().Replace(line, "").TrimEnd();

    public static FrameStat? ParseFrame(string line)
    {
        var m = Frame().Match(line);
        if (!m.Success) return null;
        var d = Draws().Match(line);
        return new FrameStat(Num(m, "fps"), Num(m, "ms"), d.Success ? int.Parse(d.Groups["n"].Value) : null);
    }

    /// <summary>A line that only carries the draw count (the frame line wraps in a console).</summary>
    public static int? ParseDrawsOnly(string line) => Draws().Match(line) is { Success: true } m ? int.Parse(m.Groups["n"].Value) : null;

    public static FrameStat? ParseTitle(string? title)
    {
        if (string.IsNullOrEmpty(title)) return null;
        var m = Title().Match(title);
        return m.Success
            ? new FrameStat(Num(m, "fps"), Num(m, "ms"), int.Parse(m.Groups["draws"].Value), m.Groups["shown"].Success ? Num(m, "shown") : null)
            : null;
    }

    public static MemoryStat? ParseMemory(string line)
    {
        var p = Private().Match(line);
        if (!p.Success) return null;
        var c = Commit().Match(line);
        return new MemoryStat(int.Parse(p.Groups["priv"].Value) / 1024.0,
            c.Success ? int.Parse(c.Groups["left"].Value) / 1024.0 : null,
            c.Success ? int.Parse(c.Groups["free"].Value) / 1024.0 : null);
    }

    public static (int Min, int Max)? ParseWave(string line) =>
        Wave().Match(line) is { Success: true } m ? (int.Parse(m.Groups["min"].Value), int.Parse(m.Groups["max"].Value)) : null;

    public static long? ParseViewLimit(string line) =>
        Views().Match(line) is { Success: true } m ? long.Parse(m.Groups["n"].Value) : null;

    public static WarmProgress? ParseWarm(string line) =>
        Warm().Match(line) is { Success: true } m
            ? new WarmProgress(int.Parse(m.Groups["done"].Value), int.Parse(m.Groups["total"].Value), int.Parse(m.Groups["s"].Value))
            : null;

    /// <summary>Free physical RAM in MB, from the engine's memory-pressure line or the game's crash report; null for any other line.</summary>
    public static double? ParseFreeRamMb(string line)
    {
        if (PhysicalFree().Match(line) is { Success: true } a) return double.Parse(a.Groups["mb"].Value);
        if (ReportFree().Match(line) is { Success: true } b) return double.Parse(b.Groups["kb"].Value) / 1024.0;
        return null;
    }

    // "video memory as the system counts it, ...: the card's own: budget 7188 MB, in use 77 MB, ..." and
    // "the texture queue's room: ... (80.0 % of a budget of 6693 MB; ...".
    [GeneratedRegex(@"(?:the card's own: budget|% of a budget of) (?<mb>\d{3,6}) MB")]
    private static partial Regex CardBudget();

    /// <summary>The memory budget, in MB, that the system gives the card, as the engine logs it (it moves with what else uses the card).</summary>
    public static int? ParseCardBudgetMb(string line)
    {
        if (!line.Contains("budget", StringComparison.Ordinal)) return null;
        var m = CardBudget().Match(line);
        return m.Success && int.Parse(m.Groups["mb"].Value) is >= 1500 and var mb ? mb : null;
    }

    public static DlssFrameStat? ParseDlssFrame(string line)
    {
        if (!line.Contains("DLSS per frame", StringComparison.Ordinal)) return null;
        var m = DlssPerFrame().Match(line);
        return m.Success ? new DlssFrameStat(Num(m, "up"), Num(m, "failed"), long.Parse(m.Groups["total"].Value), m.Groups["over"].Success ? Num(m, "over") : 0) : null;
    }

    public static FrameGenStat? ParseFrameGen(string line)
    {
        if (!line.Contains("DLSS Frame Generation:", StringComparison.Ordinal)) return null;
        var m = FrameGenLine().Match(line);
        return m.Success ? new FrameGenStat(int.Parse(m.Groups["on"].Value), int.Parse(m.Groups["off"].Value), long.Parse(m.Groups["shown"].Value)) : null;
    }

    /// <summary>The engine's warning that DLSS could not upscale a frame for want of video memory.</summary>
    public static bool IsDlssOutOfVram(string line) =>
        line.Contains("out of VRAM", StringComparison.Ordinal) && line.Contains("DLSS", StringComparison.Ordinal);

    public static bool IsAllocationFailure(string line) => Oom().IsMatch(line);

    public static bool IsPipelineRefused(string line) => line.Contains("host pipeline refused", StringComparison.Ordinal);

    static double Num(Match m, string group) => double.Parse(m.Groups[group].Value, System.Globalization.CultureInfo.InvariantCulture);
}
