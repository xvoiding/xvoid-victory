using System.Windows.Threading;
using Xvoid.Launcher.Core;

namespace Xvoid.Launcher.ViewModels;

public enum PlayState { Idle, Running, Exited }

public sealed class PlayViewModel : ObservableObject
{
    readonly AppModel _app;
    readonly LogsViewModel _logs;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    // While idle, the free RAM is looked at every few seconds so the warning is current when Play is pressed.
    readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(5) };
    EngineProcess? _process;

    PlayState _state;
    string _fps = "-", _ms = "-", _draws = "-", _memory = "-", _commit = "-", _ramFree = "-";
    string? _notice, _advice, _ramWarning, _saveNote;
    DlssReport? _dlss;
    DateTime _startedAt;
    bool _dlssAsked;
    int? _frameGenX;
    // The first-start warm-up (WarmUp): the mark to write once the build has played for WarmUp.Seconds, when counting began,
    // and whether the next exit is ours (a restart) and not the person's.
    string? _warmMark;
    DateTime? _warmBegan;
    bool _warmRestart;

    public PlayViewModel(AppModel app, LogsViewModel logs)
    {
        _app = app;
        _logs = logs;
        PlayCommand = new RelayCommand(Start, () => State != PlayState.Running && _app.NotReadyReason() is null);
        StopCommand = new RelayCommand(() => { CancelWarmUp(); _process?.Stop(); }, () => State == PlayState.Running);
        _timer.Tick += (_, _) => Poll();
        _idle.Tick += (_, _) => { if (State != PlayState.Running) RefreshRam(); };
        _app.EngineChanged += Refresh;
        Refresh();
        RefreshRam();
        _idle.Start();
    }

    public RelayCommand PlayCommand { get; }
    public RelayCommand StopCommand { get; }

    public PlayState State { get => _state; private set { if (Set(ref _state, value)) { Raise(nameof(StateText)); Raise(nameof(IsRunning)); Raise(nameof(CanChoose)); Raise(nameof(IsWarmingUp)); PlayCommand.NotifyCanExecuteChanged(); StopCommand.NotifyCanExecuteChanged(); } } }
    public bool IsRunning => State == PlayState.Running;

    // The engine toggle. Locked while the game runs: the running program is one of the two.
    public bool CanChoose => State != PlayState.Running;
    public bool ChoiceAuto { get => _app.Choice == EngineChoice.Auto; set { if (value) _app.Choice = EngineChoice.Auto; } }
    public bool ChoiceNvidia { get => _app.Choice == EngineChoice.Nvidia; set { if (value) _app.Choice = EngineChoice.Nvidia; } }
    public bool ChoiceAmd { get => _app.Choice == EngineChoice.Amd; set { if (value) _app.Choice = EngineChoice.Amd; } }
    public string ChoiceHint => _app.Choice == EngineChoice.Auto
        ? $"Auto: the {_app.KindName} engine, from {_app.System.BestGpu?.Name ?? "this PC's graphics card"}."
        : $"The {_app.KindName} engine.";

    /// <summary>True while this start is the one-time warm-up, which closes and starts again by itself.</summary>
    public bool IsWarmingUp => State == PlayState.Running && _warmMark is not null;
    public string WarmUpText => $"First start of this engine build: a one-time warm-up. The game closes and starts again by itself about {WarmUp.Seconds} seconds after it loads into the world (press A at the title screen). With frame generation on, the first run otherwise stays slow.";
    public string StateText => State switch { PlayState.Running => "Running", PlayState.Exited => "Stopped", _ => "Ready" };
    public string Fps { get => _fps; private set => Set(ref _fps, value); }
    public string FrameTime { get => _ms; private set => Set(ref _ms, value); }
    public string Draws { get => _draws; private set => Set(ref _draws, value); }
    public string Memory { get => _memory; private set => Set(ref _memory, value); }
    public string CommitLeft { get => _commit; private set => Set(ref _commit, value); }
    /// <summary>Physical RAM Windows has free right now, in GB.</summary>
    public string RamFree { get => _ramFree; private set => Set(ref _ramFree, value); }
    /// <summary>Set when little RAM is free before a start: the game can run out of memory while it loads.</summary>
    public string? RamWarning { get => _ramWarning; private set { if (Set(ref _ramWarning, value)) Raise(nameof(HasRamWarning)); } }
    public bool HasRamWarning => RamWarning is not null;
    /// <summary>Set only when a save backup failed.</summary>
    public string? SaveNote { get => _saveNote; private set { if (Set(ref _saveNote, value)) Raise(nameof(HasSaveNote)); } }
    public bool HasSaveNote => SaveNote is not null;
    /// <summary>Whether DLSS and frame generation are really doing anything, from the engine's own counts.</summary>
    public DlssReport? Dlss { get => _dlss; private set { if (!Equals(_dlss, value)) { _dlss = value; Raise(); Raise(nameof(DlssText)); Raise(nameof(HasDlssProblem)); Raise(nameof(HasDlssOk)); } } }
    public string? DlssText => _dlss?.Text;
    public bool HasDlssProblem => _dlss is { Problem: true };
    public bool HasDlssOk => _dlss is { Problem: false };
    /// <summary>What stands in the way of Play, or a hint about preparing first.</summary>
    public string? Notice { get => _notice; private set { if (Set(ref _notice, value)) Raise(nameof(HasNotice)); } }
    public bool HasNotice => Notice is not null;
    /// <summary>Why the last run ended, in words.</summary>
    public string? Advice { get => _advice; private set { if (Set(ref _advice, value)) Raise(nameof(HasAdvice)); } }
    public bool HasAdvice => Advice is not null;
    public string GameName => _app.Settings.GameExe is { } g ? Path.GetFileNameWithoutExtension(g) : "No game chosen";
    public string EngineLabel => _app.EngineLabel;

    public void Refresh()
    {
        Raise(nameof(GameName));
        Raise(nameof(EngineLabel));
        foreach (var n in new[] { nameof(ChoiceAuto), nameof(ChoiceNvidia), nameof(ChoiceAmd), nameof(ChoiceHint) }) Raise(n);
        var reason = _app.NotReadyReason();
        Notice = reason ?? (!_app.ShadersPrepared ? "Shaders are not prepared. The first start will stutter while they are made; Prepare does it ahead of time." : null);
        PlayCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Reads free RAM; when it is low, names the programs holding the most. Not while the game runs (it holds the RAM then).</summary>
    void RefreshRam()
    {
        var m = SystemInfo.ReadMemory();
        RamFree = m.Ram > 0 ? $"{m.RamFree:0.0}" : "-";
        if (RamCheck.Level(m.Ram, m.RamFree) == RamLevel.Fine) { RamWarning = null; return; }
        var framegen = _app.Kind == EngineKind.Nvidia && _app.Settings.FrameGeneration != FrameGeneration.Off;
        RamWarning = RamCheck.Evaluate(m.Ram, m.RamFree, RamCheck.ReadHogs(), framegen)?.Text;
    }

    /// <summary>A copy of the saves when they changed since the last one. Never stops a start: a failure is only noted.</summary>
    void BackUpSaves()
    {
        var r = SaveBackup.Run(_app.Paths.Data, _app.Paths.Backups, DateTime.Now);
        if (r.Problem is not null) SaveNote = $"Saves could not be backed up: {r.Problem}";
    }

    void Start()
    {
        BackUpSaves();
        RefreshRam();
        var enginePath = _app.EnginePath!;
        var kind = _app.Kind;
        // Mouse and keyboard: the engine's default keys are put in the launcher's folder the first time.
        if (_app.Settings.MouseKeyboard && kind == EngineKind.Nvidia) Plans.EnsureBindings(_app.Paths, _app.Settings.ControlScheme);
        var plan = Plans.Play(_app.Settings, _app.System, _app.Paths, enginePath, kind);
        // A build that has never been run plays once for a few seconds and starts again (see WarmUp).
        _warmMark = null; _warmBegan = null; _warmRestart = false;
        try
        {
            var mark = WarmUp.MarkFile(_app.Paths, enginePath);
            if (WarmUp.Due(_app.Settings, kind, plan, mark)) _warmMark = mark;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* no warm-up if the program cannot be read; it will not start either */ }
        EngineProcess.PruneLogs(_app.Paths.Logs);
        var log = Path.Combine(_app.Paths.Logs, $"run-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        var p = new EngineProcess(log);
        _logs.Attach(p);
        p.Wave += w => LearnHost(w.Min, w.Max, null);
        p.ViewLimit += v => LearnHost(null, null, v);
        p.Exited += code => Ui.Post(() => OnExited(p, code));
        Advice = null;
        Fps = FrameTime = Draws = Memory = CommitLeft = "-";
        try { p.Start(plan); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            p.Dispose();
            throw new InvalidOperationException($"The engine could not be started: {e.Message}");
        }
        _process = p;
        _startedAt = DateTime.UtcNow;
        _dlssAsked = kind == EngineKind.Nvidia && plan.Environment.ContainsKey("VICTORY_DLSS");
        _frameGenX = plan.Environment.TryGetValue("VICTORY_FRAMEGEN_X", out var x) && int.TryParse(x, out var n) ? n : null;
        Dlss = null;
        State = PlayState.Running;
        RamWarning = null;
        Raise(nameof(IsWarmingUp));
        _timer.Start();
    }

    void CancelWarmUp()
    {
        _warmMark = null; _warmBegan = null; _warmRestart = false;
        Raise(nameof(IsWarmingUp));
    }

    void LearnHost(int? min, int? max, long? views)
    {
        var h = _app.Settings.Host;
        var before = (h.WaveMin, h.WaveMax, h.ViewLimit);
        if (min is { } a && max is { } b) { h.WaveMin = a; h.WaveMax = b; }
        if (views is { } v) h.ViewLimit = v;
        if (before != (h.WaveMin, h.WaveMax, h.ViewLimit)) Ui.Post(_app.Save);
    }

    void Poll()
    {
        var p = _process;
        if (p is null) return;
        var f = p.ReadTitle() ?? p.LastFrame;
        // Counted from the first frame of the world (the title screens draw few), as the engine counts it.
        if (f is not null && _warmMark is not null && !_warmRestart && (_warmBegan is not null || f.Draws >= WarmUp.WorldDraws))
        {
            _warmBegan ??= DateTime.UtcNow;
            if ((DateTime.UtcNow - _warmBegan.Value).TotalSeconds >= WarmUp.Seconds)
            {
                // Played long enough: mark this program as warmed up, close it, and let OnExited start it again.
                try { WarmUp.Mark(_warmMark); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                _warmRestart = true;
                p.Stop();
            }
        }
        if (f is not null)
        {
            Fps = (f.Fps >= 10 ? $"{f.Fps:0}" : $"{f.Fps:0.0}") + (f.Shown is { } shown ? $" \u2192 {shown:0}" : "");
            FrameTime = $"{f.Ms:0}";
            Draws = f.Draws is { } d ? $"{d:N0}" : "-";
        }
        Dlss = DlssHealth.Describe(_dlssAsked, _frameGenX, DateTime.UtcNow - _startedAt, p.DlssUpscalesTotal, p.DlssFailedSeconds, p.DlssOutOfVram, p.FrameGenShown, p.DlssOverBudgetSeconds);
        if (p.PrivateGb() is { } priv) Memory = $"{priv:0.0}";
        // Read by the launcher itself: the engine's own "memory:" line is not printed by every build.
        var now = SystemInfo.ReadMemory();
        if (now.Ram > 0) { RamFree = $"{now.RamFree:0.0}"; CommitLeft = $"{now.CommitFree:0.0}"; }
        else if (p.LastMemory?.CommitLeftGb is { } left) CommitLeft = $"{left:0.0}";
    }

    void OnExited(EngineProcess p, int code)
    {
        if (!ReferenceEquals(p, _process)) return;
        _timer.Stop();
        if (_warmRestart)
        {
            // Our own stop at the end of the warm-up: no advice about a crash, and the game starts again.
            CancelWarmUp();
            p.Dispose();
            _process = null;
            try { Start(); }
            catch (InvalidOperationException e) { State = PlayState.Exited; Advice = e.Message; Refresh(); }
            return;
        }
        State = PlayState.Exited;
        BackUpSaves();
        LearnCardBudget(p);
        Advice = ExitAdvice.Explain(code, p.AllocationFailed, p.PipelinesRefused, p.MinFreeRamMb);
        Refresh();
        p.Dispose();
        _process = null;
    }

    /// <summary>Keeps the card's memory budget the engine saw, which sizes the texture room (Settings > Texture memory) from the next start.</summary>
    void LearnCardBudget(EngineProcess p)
    {
        if (p.MinCardBudgetMb is not { } budget || budget == _app.Settings.CardBudgetMb) return;
        _app.Settings.CardBudgetMb = budget;
        _app.Save();
    }

    public void StopIfRunning() { CancelWarmUp(); _process?.Stop(); }
}
