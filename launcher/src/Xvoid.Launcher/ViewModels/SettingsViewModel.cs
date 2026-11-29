using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using Xvoid.Launcher.Core;

namespace Xvoid.Launcher.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    readonly AppModel _app;
    readonly Action _changed;

    public SettingsViewModel(AppModel app, Action changed)
    {
        _app = app;
        _changed = changed;
        Keys = new KeysViewModel(app, changed);
        BrowseGameCommand = new RelayCommand(BrowseGame);
        RecheckCommand = new RelayCommand(Recheck);
        BackUpNowCommand = new RelayCommand(BackUpNow);
        OpenBackupsCommand = new RelayCommand(() =>
        {
            Directory.CreateDirectory(_app.Paths.Backups);
            Process.Start(new ProcessStartInfo(_app.Paths.Backups) { UseShellExecute = true });
        });
        ResetHostCommand = new RelayCommand(() => { _app.Settings.Host = new HostProfile(); _app.Save(); Raise(nameof(HostText)); });
        InstallScriptHookCommand = new RelayCommand(InstallScriptHook, () => S.GameFolder is not null);
        OpenScriptHookFolderCommand = new RelayCommand(() =>
        {
            if (S.GameFolder is not { } game) return;
            var folder = ScriptHookVi.Folder(game);
            Process.Start(new ProcessStartInfo(Directory.Exists(folder) ? folder : game) { UseShellExecute = true });
        });
        // The toggle also lives on the Play and Engine pages; what depends on it here follows.
        _app.EngineChanged += () =>
        {
            foreach (var n in new[] { nameof(EngineAuto), nameof(EngineNvidia), nameof(EngineAmd), nameof(EngineHint), nameof(IsNvidia), nameof(AmbientLight), nameof(CommandPreview), nameof(ScriptHookNote) }) Raise(n);
        };
        Recheck();
    }

    /// <summary>Settings, Keys: the mouse and keyboard keys.</summary>
    public KeysViewModel Keys { get; }
    public RelayCommand BrowseGameCommand { get; }
    public RelayCommand RecheckCommand { get; }
    public RelayCommand BackUpNowCommand { get; }
    public RelayCommand OpenBackupsCommand { get; }
    public RelayCommand ResetHostCommand { get; }
    public RelayCommand InstallScriptHookCommand { get; }
    public RelayCommand OpenScriptHookFolderCommand { get; }
    public ObservableCollection<CheckItem> Checks { get; } = new();

    Settings S => _app.Settings;

    void Commit([System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        _app.Save();
        Raise(name);
        Raise(nameof(CommandPreview));
        _changed();
    }

    string? _backupResult;
    /// <summary>The newest backup, or what the last press of the button found.</summary>
    public string BackupStatus
    {
        get
        {
            if (_backupResult is not null) return _backupResult;
            return SaveBackup.Latest(_app.Paths.Backups) is { } d
                ? $"Newest backup: {d.Name} ({d.LastWriteTime:g})."
                : "No backup yet. One is made before and after each run when the saves changed.";
        }
    }

    void BackUpNow()
    {
        // A manual backup is labelled, so the launcher never removes it.
        var r = SaveBackup.Run(_app.Paths.Data, _app.Paths.Backups, DateTime.Now, "manual");
        _backupResult = r.Problem is not null ? $"Could not back up: {r.Problem}"
            : r.Files == 0 ? "Nothing to back up yet: no saves were found."
            : r.Skipped ? "Already backed up: the saves have not changed since the newest backup."
            : $"Backed up {r.Files} files to {Path.GetFileName(r.Folder)}.";
        Raise(nameof(BackupStatus));
    }

    public string GamePath => S.GameExe ?? "No folder chosen";
    public string? GameProblem => S.GameExe is null ? null : GameLocator.Validate(S.GameExe);

    void BrowseGame()
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder that holds your game's files" };
        if (dialog.ShowDialog() != true) return;
        var exe = GameLocator.Find(dialog.FolderName);
        if (exe is null) throw new InvalidOperationException("No program was found in that folder. Choose the folder that holds the game's executable.");
        S.GameExe = exe;
        // A different game folder has its own shaders.
        S.ShadersPrepared.Clear();
        S.PipelinesPrepared.Clear();
        _app.Save();
        Raise(nameof(GamePath)); Raise(nameof(GameProblem)); Raise(nameof(CommandPreview));
        _app.NotifyEngineChanged();
        _changed();
    }

    // Presets and options are radio groups; each property is true when it is the current choice.
    public bool PresetAuto { get => S.Preset == Preset.Auto; set { if (value) { S.Preset = Preset.Auto; Commit(); Raise(nameof(PresetSafe)); Raise(nameof(PresetLow)); } } }
    public bool PresetSafe { get => S.Preset == Preset.Safe; set { if (value) { S.Preset = Preset.Safe; Commit(); Raise(nameof(PresetAuto)); Raise(nameof(PresetLow)); } } }
    public bool PresetLow { get => S.Preset == Preset.LowMemory; set { if (value) { S.Preset = Preset.LowMemory; Commit(); Raise(nameof(PresetAuto)); Raise(nameof(PresetSafe)); } } }

    public bool ConsoleX { get => S.Console == "series-x"; set { if (value) { S.Console = "series-x"; Commit(); Raise(nameof(ConsoleS)); } } }
    public bool ConsoleS { get => S.Console == "series-s"; set { if (value) { S.Console = "series-s"; Commit(); Raise(nameof(ConsoleX)); } } }

    public bool Threads0 { get => S.ListThreads == 0; set { if (value) SetThreads(0); } }
    public bool Threads2 { get => S.ListThreads == 2; set { if (value) SetThreads(2); } }
    public bool Threads4 { get => S.ListThreads == 4; set { if (value) SetThreads(4); } }
    public bool Threads6 { get => S.ListThreads == 6; set { if (value) SetThreads(6); } }
    public bool Threads8 { get => S.ListThreads == 8; set { if (value) SetThreads(8); } }
    public bool Threads10 { get => S.ListThreads == 10; set { if (value) SetThreads(10); } }
    public bool Threads12 { get => S.ListThreads == 12; set { if (value) SetThreads(12); } }

    void SetThreads(int n)
    {
        S.ListThreads = n;
        _app.Save();
        foreach (var p in new[] { nameof(Threads0), nameof(Threads2), nameof(Threads4), nameof(Threads6), nameof(Threads8), nameof(Threads10), nameof(Threads12), nameof(CommandPreview) }) Raise(p);
        _changed();
    }

    // Which engine: the same toggle as on the Play page.
    public bool EngineAuto { get => S.Engine == EngineChoice.Auto; set { if (value) _app.Choice = EngineChoice.Auto; } }
    public bool EngineNvidia { get => S.Engine == EngineChoice.Nvidia; set { if (value) _app.Choice = EngineChoice.Nvidia; } }
    public bool EngineAmd { get => S.Engine == EngineChoice.Amd; set { if (value) _app.Choice = EngineChoice.Amd; } }
    public string EngineHint => S.Engine == EngineChoice.Auto
        ? $"Auto picks the {_app.KindName} engine for {_app.System.BestGpu?.Name ?? "this PC"}."
        : $"The {_app.KindName} engine is chosen. Auto would pick it from the graphics card.";

    /// <summary>DLSS, frame generation and the resolution are the NVIDIA engine's settings; the AMD engine ignores them.</summary>
    public bool IsNvidia => _app.Kind == EngineKind.Nvidia;

    public bool ResolutionAuto { get => S.Resolution == Resolution.Auto; set { if (value) SetResolution(Resolution.Auto); } }
    public bool Resolution1440 { get => S.Resolution == Resolution.P1440; set { if (value) SetResolution(Resolution.P1440); } }
    public bool Resolution1080 { get => S.Resolution == Resolution.P1080To1440; set { if (value) SetResolution(Resolution.P1080To1440); } }
    void SetResolution(Resolution r)
    {
        S.Resolution = r;
        _app.Save();
        foreach (var n in new[] { nameof(ResolutionAuto), nameof(Resolution1440), nameof(Resolution1080), nameof(CommandPreview) }) Raise(n);
        _changed();
    }

    public bool DlssOff { get => S.Dlss == DlssMode.Off; set { if (value) SetDlss(DlssMode.Off); } }
    public bool DlssQuality { get => S.Dlss == DlssMode.Quality; set { if (value) SetDlss(DlssMode.Quality); } }
    public bool DlssBalanced { get => S.Dlss == DlssMode.Balanced; set { if (value) SetDlss(DlssMode.Balanced); } }
    public bool DlssPerformance { get => S.Dlss == DlssMode.Performance; set { if (value) SetDlss(DlssMode.Performance); } }
    public bool DlssDlaa { get => S.Dlss == DlssMode.Dlaa; set { if (value) SetDlss(DlssMode.Dlaa); } }
    public bool DlssUltraPerformance { get => S.Dlss == DlssMode.UltraPerformance; set { if (value) SetDlss(DlssMode.UltraPerformance); } }
    void SetDlss(DlssMode m)
    {
        S.Dlss = m;
        _app.Save();
        foreach (var n in new[] { nameof(DlssOff), nameof(DlssQuality), nameof(DlssBalanced), nameof(DlssPerformance), nameof(DlssDlaa), nameof(DlssUltraPerformance), nameof(DlssNote), nameof(TextureNote), nameof(CommandPreview) }) Raise(n);
        _changed();
    }

    public bool FrameGenReady { get => S.FrameGeneration == FrameGeneration.Ready; set { if (value) SetFrameGen(FrameGeneration.Ready); } }
    public bool FrameGenOff { get => S.FrameGeneration == FrameGeneration.Off; set { if (value) SetFrameGen(FrameGeneration.Off); } }
    public bool FrameGen2x { get => S.FrameGeneration == FrameGeneration.On2x; set { if (value) SetFrameGen(FrameGeneration.On2x); } }
    public bool FrameGen3x { get => S.FrameGeneration == FrameGeneration.On3x; set { if (value) SetFrameGen(FrameGeneration.On3x); } }
    public bool FrameGen4x { get => S.FrameGeneration == FrameGeneration.On4x; set { if (value) SetFrameGen(FrameGeneration.On4x); } }
    public bool FrameGen6x { get => S.FrameGeneration == FrameGeneration.On6x; set { if (value) SetFrameGen(FrameGeneration.On6x); } }
    void SetFrameGen(FrameGeneration f)
    {
        S.FrameGeneration = f;
        _app.Save();
        foreach (var n in new[] { nameof(FrameGenReady), nameof(FrameGenOff), nameof(FrameGen2x), nameof(FrameGen3x), nameof(FrameGen4x), nameof(FrameGen6x), nameof(DlssNote), nameof(MfgNote), nameof(TextureNote), nameof(CommandPreview) }) Raise(n);
        _changed();
    }

    /// <summary>The MFG Unlocker: loaded at a start with frame generation on (see <see cref="Settings.MfgUnlocker"/>).</summary>
    public bool MfgUnlocker { get => S.MfgUnlocker; set { S.MfgUnlocker = value; Commit(); Raise(nameof(DlssNote)); Raise(nameof(MfgNote)); } }

    /// <summary>What the unlocker does with the choices made here, on this PC's cards.</summary>
    public string MfgNote
    {
        get
        {
            var older = _app.System.Gpus.Any(g => EngineKinds.IsRtx20Or30(g.Name));
            var times = S.FrameGeneration.Times();
            if (!S.MfgUnlocker)
                return older
                    ? "Off. This card has no DLSS frame generation of its own: without the unlocker the game uses AMD's FSR 3 frame generation, 2x at most."
                    : "Off. NVIDIA gives an RTX 40 card 2x; 3x and up is an RTX 50 card's.";
            if (times is null) return "On, but frame generation is off, so it will not be loaded.";
            return "On: the game loads it at every start (the engine fetches it from its author's GitHub the first time, about 5 MB, checked against the author's hashes) and "
                + "the F1 menu then picks 2X to 6X while you play. It is someone else's mod and NVIDIA does not support it, so how many frames your card really gives is "
                + "up to it: the game's log says if it gave fewer than asked. Switching it on or off needs a restart of the game.";
        }
    }

    public bool TextureAuto { get => S.TextureMemory == TextureMemory.Auto; set { if (value) SetTexture(TextureMemory.Auto); } }
    public bool TextureMore { get => S.TextureMemory == TextureMemory.MoreRoom; set { if (value) SetTexture(TextureMemory.MoreRoom); } }
    public bool TextureEngine { get => S.TextureMemory == TextureMemory.Engine; set { if (value) SetTexture(TextureMemory.Engine); } }
    void SetTexture(TextureMemory m)
    {
        S.TextureMemory = m;
        _app.Save();
        foreach (var n in new[] { nameof(TextureAuto), nameof(TextureMore), nameof(TextureEngine), nameof(TextureNote), nameof(CommandPreview) }) Raise(n);
        _changed();
    }

    /// <summary>What the texture memory setting comes to for the current DLSS and frame generation choices on this card.</summary>
    public string TextureNote
    {
        get
        {
            if (S.Dlss == DlssMode.Off || !_app.Paths.HasStreamline) return "Only matters with DLSS on.";
            var vram = _app.System.BestGpu?.VramGb;
            var fg = S.FrameGeneration.Times();
            var now = TextureRoom.Percent(S.TextureMemory, vram, true, fg, S.CardBudgetMb);
            var engine = TextureRoom.EngineDefault(fg);
            var card = S.CardBudgetMb >= 1500 ? $"your card (the engine saw a {S.CardBudgetMb / 1024.0:0.0} GB budget)"
                : vram is > 0 ? $"{_app.System.BestGpu!.Name}, {vram:0.#} GB" : "this card, which is not known until the game has run once";
            return now is null
                ? $"For {card}: the engine's own amount (nothing is held back beyond its defaults)."
                : $"For {card}: textures may fill {now}% of the card's memory budget" + (engine is { } e && e != now ? $" (the engine's own is {e}%)." : ".");
        }
    }

    /// <summary>What DLSS and frame generation will do on this PC, as it stands now.</summary>
    public string DlssNote
    {
        get
        {
            if (S.Dlss == DlssMode.Off) return "DLSS is off: the game upscales itself.";
            if (!_app.Paths.HasStreamline) return "DLSS needs NVIDIA's files: use \"Get NVIDIA DLSS files\" on the Prepare page. Until then the game upscales itself.";
            // Any card in the PC counts: a laptop's Intel chip must not hide its RTX 40.
            var canFrameGen = _app.System.Gpus.Any(g => EngineKinds.HasDlssFrameGeneration(g.Name)
                || S.MfgUnlocker && EngineKinds.IsRtx20Or30(g.Name));
            var times = S.FrameGeneration.Times();
            if (times is > 0 && !canFrameGen)
                return $"{times}x frame generation needs an RTX 40 series card or newer, or an RTX 20 or 30 with the MFG Unlocker on; this PC has neither, so it will not work.";
            if (times is > 0)
            {
                var more = times > 2
                    ? S.MfgUnlocker
                        ? $" {times}x goes through the MFG Unlocker; the F1 menu changes it while you play."
                        : $" {times}x is what an RTX 50 card gives; any other card is held to 2x unless the MFG Unlocker is on."
                    : " The F1 menu changes it, up to 6x, while you play.";
                return $"DLSS and {times}x frame generation are on." + more + " It multiplies what is shown, not what the game can compute: a low frame rate before it stays choppy.";
            }
            return "DLSS is on. Frame generation is " + (S.FrameGeneration == FrameGeneration.Ready
                ? "ready but off: the F1 menu can switch it on, but being ready costs frame rate (14 fps where 20 played without, on the engine author's test)."
                : "off: turning it on in the game needs a restart, so pick a number here to change it while you play.");
        }
    }

    // ---- Mods: ScriptHook VI (the trainer). Built on this PC from its author's repository; see ScriptHookVi.

    public bool ScriptHook { get => S.ScriptHook; set { S.ScriptHook = value; Commit(); Raise(nameof(ScriptHookNote)); } }
    public bool ScriptHookViceCity { get => S.ScriptHookViceCity; set { S.ScriptHookViceCity = value; Commit(); } }
    public bool ScriptHookF8 { get => S.ScriptHookF8; set { S.ScriptHookF8 = value; Commit(); } }

    string? _installResult;
    public string ScriptHookStatus => _installResult ?? ScriptHookVi.Check(S.GameFolder).Summary;

    /// <summary>What turning it on does right now, given the engine and what is installed.</summary>
    public string ScriptHookNote
    {
        get
        {
            if (!ScriptHookVi.EngineCanLoad(_app.Kind))
                return "The AMD engine cannot load it yet. Switch to the NVIDIA engine to use it.";
            if (!S.ScriptHook) return "Off: the game starts as usual.";
            if (S.GameFolder is not { } game) return "On, but no game is chosen.";
            if (!ScriptHookVi.Check(game).CanLoad) return "On, but it is not installed, so it does nothing yet.";
            var key = ScriptHookVi.MenuKey(game);
            return ScriptHookVi.HasLeonidaMenu(game)
                ? $"On. Press {key} in the game to open the LEONIDA-X menu (story mode, offline). Hotkeys F5-F12 work without it."
                : $"On. Press {key} in the game to open the menu (story mode, offline).";
        }
    }

    async Task InstallScriptHook()
    {
        if (S.GameFolder is not { } game) return;
        _installResult = "Building in its own window. This takes a few minutes the first time; it needs git, CMake and Visual Studio's C++ tools.";
        Raise(nameof(ScriptHookStatus));
        try
        {
            var script = ScriptHookVi.WriteInstaller(Path.Combine(_app.Paths.Root, "scripts"));
            var work = Path.Combine(_app.Paths.Root, "scripthook-vi");
            var args = ScriptHookVi.InstallerArguments(script, game, work, S.ScriptHookViceCity, S.ScriptHookF8);
            using var process = Process.Start(new ProcessStartInfo("powershell.exe", args) { UseShellExecute = true });
            if (process is not null) await process.WaitForExitAsync();
            var ok = process?.ExitCode == 0;
            _installResult = ok ? null : "The installer stopped with an error: its window said which. Fix that and press the button again.";
            if (ok) { S.ScriptHook = true; _app.Save(); }
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException)
        {
            _installResult = "Could not start the installer: " + e.Message;
        }
        foreach (var n in new[] { nameof(ScriptHookStatus), nameof(ScriptHookNote), nameof(ScriptHook) }) Raise(n);
        _changed();
    }

    public bool WarmUp { get => S.WarmUp; set { S.WarmUp = value; Commit(); } }
    public bool MouseKeyboard { get => S.MouseKeyboard; set { S.MouseKeyboard = value; Commit(); } }
    public bool Fullscreen { get => S.Fullscreen; set { S.Fullscreen = value; Commit(); } }
    public string BindingsFile => _app.Paths.Bindings;

    public int TextureBudgetMb { get => S.TextureBudgetMb; set { S.TextureBudgetMb = Math.Clamp(value, 0, 16384); Commit(); } }
    public bool RayTracing { get => S.RayTracing; set { S.RayTracing = value; Commit(); } }
    /// <summary>The ambient light that stands in for the title's ray tracing. Not touched, it is the engine's own default: on for NVIDIA, off for AMD.</summary>
    public bool AmbientLight
    {
        get => S.AmbientLight ?? (_app.Kind == EngineKind.Nvidia);
        set { S.AmbientLight = value; Commit(); }
    }
    public bool RecordPipelines { get => S.RecordPipelines; set { S.RecordPipelines = value; Commit(); } }

    public string HostText => S.Host.IsKnown
        ? $"Learned from a run: waves {S.Host.WaveMin}-{S.Host.WaveMax}, {S.Host.ViewLimit:N0} views."
        : "Not learned yet; it is read from the first run.";

    public string AutoThreadsText => $"Auto uses {Plans.AutoListThreads(_app.System.LogicalProcessors)} of {_app.System.LogicalProcessors} logical processors. " +
        "If the frame rate is low and the F3 panel shows the CPU, not the card, doing the work, try 8, 10 or 12 (12 also widens the other pools, as the engine's own script does from 16 processors) and compare the median frame time in the log.";

    public string CommandPreview
    {
        get
        {
            try
            {
                var kind = _app.Kind;
                return Plans.Play(S, _app.System, _app.Paths, _app.EnginePath ?? "victory.exe", kind).Describe();
            }
            catch (InvalidOperationException) { return "Choose your game to see the command."; }
        }
    }

    void Recheck()
    {
        _app.RefreshChecks();
        Checks.Clear();
        foreach (var c in _app.Checks) Checks.Add(new CheckItem(c, _app, Recheck));
        Raise(nameof(AutoThreadsText));
        Raise(nameof(ScriptHookStatus));
        Raise(nameof(ScriptHookNote));
        InstallScriptHookCommand.NotifyCanExecuteChanged();
        _changed();
    }
}
