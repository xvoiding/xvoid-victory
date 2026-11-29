using System.Diagnostics;
using System.Text;

namespace Xvoid.Launcher.Core;

/// <summary>
/// One engine process: starts it, keeps its output in a log file and a short in-memory tail, turns what it prints into
/// statistics, and ends the whole process tree when asked.
/// </summary>
public sealed class EngineProcess : IDisposable
{
    readonly Process _process = new();
    readonly object _gate = new();
    readonly Queue<string> _tail = new();
    StreamWriter? _log;
    int _drawsPending;
    bool _allocationFailed, _refused;

    public const int TailLines = 3000;

    public string LogFile { get; }
    public bool Running { get; private set; }
    public int? ExitCode { get; private set; }
    public bool AllocationFailed => _allocationFailed;
    public bool PipelinesRefused => _refused;
    /// <summary>The least free physical RAM, in MB, that the engine or the game's crash report named during this run.</summary>
    public double? MinFreeRamMb { get; private set; }
    /// <summary>The lowest memory budget, in MB, the system gave the card during this run (it falls when other programs use the card).</summary>
    public int? MinCardBudgetMb { get; private set; }

    // DLSS and frame generation, from the engine's once-a-second lines (read on the pool's threads, polled by the page).
    long _dlssTotal, _frameGenShown;
    int _dlssFailedSeconds, _outOfVram, _dlssOverBudgetSeconds;
    /// <summary>Frames upscaled by DLSS over the run, as the engine counts them.</summary>
    public long DlssUpscalesTotal => Interlocked.Read(ref _dlssTotal);
    /// <summary>Seconds in which the engine logged a failed DLSS upscaling.</summary>
    public int DlssFailedSeconds => Volatile.Read(ref _dlssFailedSeconds);
    /// <summary>Seconds in which DLSS upscaled with the card's memory past its budget: it works, but the card has no room to spare.</summary>
    public int DlssOverBudgetSeconds => Volatile.Read(ref _dlssOverBudgetSeconds);
    /// <summary>Warnings that DLSS could not upscale a frame for want of VRAM.</summary>
    public int DlssOutOfVram => Volatile.Read(ref _outOfVram);
    /// <summary>The most frames the engine has counted as shown by frame generation.</summary>
    public long FrameGenShown => Interlocked.Read(ref _frameGenShown);
    public FrameStat? LastFrame { get; private set; }
    public MemoryStat? LastMemory { get; private set; }

    /// <summary>Raised on a thread of the pool for every cleaned log line.</summary>
    public event Action<string>? Line;
    public event Action<FrameStat>? Frame;
    public event Action<MemoryStat>? Memory;
    public event Action<(int Min, int Max)>? Wave;
    public event Action<long>? ViewLimit;
    public event Action<WarmProgress>? Warm;
    public event Action<int>? Exited;

    public EngineProcess(string logFile) => LogFile = logFile;

    public void Start(LaunchPlan plan)
    {
        var info = new ProcessStartInfo(plan.EnginePath)
        {
            WorkingDirectory = plan.WorkingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in plan.Arguments) info.ArgumentList.Add(a);
        // The engine reads only VICTORY_* from its environment; leftovers from the launcher's own would change what runs.
        foreach (var key in info.Environment.Keys.Where(k => k.StartsWith("VICTORY_", StringComparison.OrdinalIgnoreCase)).ToList())
            info.Environment.Remove(key);
        foreach (var (k, v) in plan.Environment) info.Environment[k] = v;

        Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
        _log = new StreamWriter(LogFile, false, new UTF8Encoding(false)) { AutoFlush = true };
        _log.WriteLine("# " + plan.Describe().Replace("\n", "\n# "));

        _process.StartInfo = info;
        _process.EnableRaisingEvents = true;
        _process.OutputDataReceived += (_, e) => OnData(e.Data);
        _process.ErrorDataReceived += (_, e) => OnData(e.Data);
        _process.Exited += (_, _) => OnExited();
        _process.Start();
        Running = true;
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    /// <summary>The title bar the engine sets is the cheapest reliable frame counter.</summary>
    public FrameStat? ReadTitle()
    {
        try
        {
            if (!Running) return null;
            _process.Refresh();
            return LogParser.ParseTitle(_process.MainWindowTitle);
        }
        catch (InvalidOperationException) { return null; }
    }

    public double? PrivateGb()
    {
        try
        {
            if (!Running) return null;
            _process.Refresh();
            return _process.PrivateMemorySize64 / (1024.0 * 1024 * 1024);
        }
        catch (InvalidOperationException) { return null; }
    }

    public string[] Tail()
    {
        lock (_gate) return _tail.ToArray();
    }

    void OnData(string? raw)
    {
        if (raw is null) return;
        var line = LogParser.Clean(raw);
        if (line.Length == 0) return;
        lock (_gate)
        {
            _tail.Enqueue(line);
            while (_tail.Count > TailLines) _tail.Dequeue();
            try { _log?.WriteLine(line); } catch (ObjectDisposedException) { }
        }

        if (LogParser.IsAllocationFailure(line)) _allocationFailed = true;
        if (LogParser.IsPipelineRefused(line)) _refused = true;
        if (line.Contains("DLSS", StringComparison.Ordinal))
        {
            if (LogParser.ParseDlssFrame(line) is { } d)
            {
                Interlocked.Exchange(ref _dlssTotal, Math.Max(DlssUpscalesTotal, d.TotalByDlss));
                if (d.Failed > 0) Interlocked.Increment(ref _dlssFailedSeconds);
                if (d.OverBudget > 0) Interlocked.Increment(ref _dlssOverBudgetSeconds);
            }
            else if (LogParser.ParseFrameGen(line) is { } g) Interlocked.Exchange(ref _frameGenShown, Math.Max(FrameGenShown, g.Shown));
            else if (LogParser.IsDlssOutOfVram(line)) Interlocked.Increment(ref _outOfVram);
        }
        if (LogParser.ParseFreeRamMb(line) is { } free && (MinFreeRamMb is null || free < MinFreeRamMb)) MinFreeRamMb = free;
        if (LogParser.ParseCardBudgetMb(line) is { } budget && (MinCardBudgetMb is null || budget < MinCardBudgetMb)) MinCardBudgetMb = budget;

        if (LogParser.ParseFrame(line) is { } f)
        {
            LastFrame = f;
            _drawsPending = f.Draws is null ? 1 : 0;
            Frame?.Invoke(f);
        }
        else if (_drawsPending > 0 && LogParser.ParseDrawsOnly(line) is { } d && LastFrame is { } last)
        {
            _drawsPending = 0;
            LastFrame = last with { Draws = d };
            Frame?.Invoke(LastFrame);
        }
        if (LogParser.ParseMemory(line) is { } m) { LastMemory = m; Memory?.Invoke(m); }
        if (LogParser.ParseWave(line) is { } w) Wave?.Invoke(w);
        if (LogParser.ParseViewLimit(line) is { } v) ViewLimit?.Invoke(v);
        if (LogParser.ParseWarm(line) is { } p) Warm?.Invoke(p);
        Line?.Invoke(line);
    }

    void OnExited()
    {
        // Let the reader threads drain what is left before reporting.
        try { _process.WaitForExit(); } catch (InvalidOperationException) { }
        Running = false;
        var code = _process.ExitCode;
        ExitCode = code;
        lock (_gate)
        {
            try { _log?.WriteLine($"# exit code {code}"); _log?.Dispose(); } catch (ObjectDisposedException) { }
            _log = null;
        }
        Exited?.Invoke(code);
    }

    public void Stop()
    {
        try { if (Running) _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    public void Dispose()
    {
        Stop();
        _process.Dispose();
    }

    /// <summary>Deletes the oldest run logs, keeping the newest <paramref name="keep"/>.</summary>
    public static void PruneLogs(string folder, int keep = 12)
    {
        if (!Directory.Exists(folder)) return;
        foreach (var f in new DirectoryInfo(folder).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc).Skip(keep))
            try { f.Delete(); } catch (IOException) { }
    }
}
