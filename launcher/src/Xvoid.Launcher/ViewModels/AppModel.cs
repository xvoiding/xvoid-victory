using Xvoid.Launcher.Core;

namespace Xvoid.Launcher.ViewModels;

/// <summary>What every page shares: the settings, the services, and what was last read from the PC.</summary>
public sealed class AppModel : ObservableObject
{
    public AppPaths Paths { get; } = new();
    public Settings Settings { get; }
    public EngineManager Engines { get; }

    SystemSnapshot _system;
    IReadOnlyList<Check> _checks = Array.Empty<Check>();

    public AppModel()
    {
        Paths.EnsureCreated();
        LogHygiene.CapFile(Path.Combine(Paths.Logs, "launcher-crash.txt"));
        Settings = Settings.Load(Paths.SettingsFile);
        Engines = new EngineManager(Paths);
        UpgradePreparedMarks();
        SeedCardBudget();
        _system = SystemInfo.Read(Paths.Cache);
        RefreshChecks();
    }

    public SystemSnapshot System { get => _system; private set => Set(ref _system, value); }
    public IReadOnlyList<Check> Checks { get => _checks; private set => Set(ref _checks, value); }

    public event Action? EngineChanged;

    /// <summary>The engine the toggle means on this PC.</summary>
    public EngineKind Kind => Settings.Kind(System);
    public string KindName => EngineKinds.Name(Kind);
    public string? EnginePath => Engines.Resolve(Settings, Kind);
    /// <summary>"NVIDIA v0.1.5": what is installed for the engine in use. Shown to the person; the marks follow the program itself.</summary>
    public string EngineLabel => LabelFor(Kind);

    string LabelFor(EngineKind kind) => EngineKinds.Name(kind) + " " + (Settings.EngineSource == EngineSource.Local
        ? "local build"
        : Settings.InstalledTag(kind) ?? "not installed");

    /// <summary>Marks written by an older launcher name a release tag; while that tag is installed they become the program's hash.</summary>
    void UpgradePreparedMarks()
    {
        var changed = false;
        foreach (var kind in new[] { EngineKind.Nvidia, EngineKind.Amd })
            changed |= PreparedMarks.Upgrade(Settings, kind, LabelFor(kind), PreparedMarks.Stamp(Engines.Resolve(Settings, kind)));
        if (changed) Save();
    }

    /// <summary>
    /// The texture memory setting is sized from the card's memory budget, which only a run's log says. A new launcher has not seen
    /// a run end yet, so the newest log already on the disk gives the first one.
    /// </summary>
    void SeedCardBudget()
    {
        if (Settings.CardBudgetMb >= 1500) return;
        if (LogHygiene.LastCardBudgetMb(Paths.Logs) is not { } mb) return;
        Settings.CardBudgetMb = mb;
        Save();
    }

    /// <summary>What a finished prepare is recorded against: the installed program's hash.</summary>
    public string? EngineStamp => PreparedMarks.Stamp(EnginePath);

    public EngineChoice Choice
    {
        get => Settings.Engine;
        set
        {
            if (Settings.Engine == value) return;
            Settings.Engine = value;
            Save();
            Raise(); Raise(nameof(Kind)); Raise(nameof(KindName));
            NotifyEngineChanged();
        }
    }

    public void Save() => Settings.Save(Paths.SettingsFile);

    public void RefreshChecks()
    {
        System = SystemInfo.Read(Paths.Cache);
        var exe = EnginePath;
        var pref = exe is not null && SystemFixes.IsHighPerformance(exe);
        Checks = Core.Checks.Run(System, pref);
    }

    public void NotifyEngineChanged()
    {
        Raise(nameof(Kind));
        Raise(nameof(KindName));
        Raise(nameof(EnginePath));
        Raise(nameof(EngineLabel));
        EngineChanged?.Invoke();
    }

    /// <summary>Why Play cannot start yet, or null.</summary>
    public string? NotReadyReason()
    {
        if (Settings.GameExe is null || GameLocator.Validate(Settings.GameExe) is not null) return "Choose your game's folder in Settings.";
        if (EnginePath is null) return $"The {KindName} engine is not installed. Install it on the Engine page.";
        if (Core.Checks.Blocking(Checks)) return "This PC does not meet the minimum; see Settings.";
        return null;
    }

    /// <summary>The cache holds translated shaders for this engine.</summary>
    public bool ShadersPrepared => PreparedMarks.Is(Settings.ShadersPrepared, Kind, EngineStamp, EngineLabel);
    public bool PipelinesPrepared => PreparedMarks.Is(Settings.PipelinesPrepared, Kind, EngineStamp, EngineLabel);
    public bool PipelineListExists =>
        Directory.Exists(Paths.PipelineFolderFor(Kind)) && Directory.EnumerateFileSystemEntries(Paths.PipelineFolderFor(Kind)).Any();
}
