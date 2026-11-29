using System.Reflection;

namespace Xvoid.Launcher.Core;

public enum ScriptHookState
{
    /// <summary>No shvi folder next to the game.</summary>
    NotInstalled,
    /// <summary>The hook is there but something the trainer needs is not.</summary>
    Incomplete,
    Ready,
}

public sealed record ScriptHookStatus(ScriptHookState State, string Summary)
{
    public bool CanLoad => State != ScriptHookState.NotInstalled;
}

/// <summary>
/// ScriptHook VI (github.com/modpapi/scripthook-vi): a script hook and trainer for GTA VI story mode that runs on the Xbox build
/// under a VIctory-based engine. Its code carries no licence, so the launcher does not ship it: it builds it from its author's
/// repository on the person's PC (<see cref="InstallerScript"/>) and, when asked, tells the engine to load it
/// (<c>VICTORY_LOAD_DLLS</c>, which this repository's NVIDIA engine has).
/// </summary>
public static class ScriptHookVi
{
    public const string Repo = "https://github.com/modpapi/scripthook-vi";

    /// <summary>The commit the installer builds: the one the launcher was written against.</summary>
    public const string Commit = "57b1946d1a72ef055766ac76f2145151ee53feb6";

    /// <summary>The native table id of game_scarlett_master.exe 1.0.2.1, the build the hook's signatures are for.</summary>
    public const string GameBuild = "1794606036";

    public const string EngineVariable = "VICTORY_LOAD_DLLS";

    public static string Folder(string gameFolder) => Path.Combine(gameFolder, "shvi");

    public static string CoreDll(string gameFolder) => Path.Combine(Folder(gameFolder), "shvi_core.dll");

    static string NativeTable(string gameFolder) => Path.Combine(Folder(gameFolder), "natives", GameBuild + ".json");

    static string TrainerPlugin(string gameFolder) => Path.Combine(Folder(gameFolder), "plugins", "trainer.asi");

    /// <summary>Only the NVIDIA engine here has the loader; the AMD one is the Radeon fork's own commit.</summary>
    public static bool EngineCanLoad(EngineKind kind) => kind == EngineKind.Nvidia;

    public static ScriptHookStatus Check(string? gameFolder)
    {
        if (string.IsNullOrEmpty(gameFolder))
            return new(ScriptHookState.NotInstalled, "Choose your game first.");
        if (!File.Exists(CoreDll(gameFolder)))
            return new(ScriptHookState.NotInstalled, "Not installed. \"Build and install\" fetches it from its author and builds it on this PC.");
        var missing = new List<string>();
        if (!File.Exists(TrainerPlugin(gameFolder))) missing.Add("the trainer");
        if (!File.Exists(NativeTable(gameFolder))) missing.Add("the native table");
        return missing.Count == 0
            ? new(ScriptHookState.Ready, MissingExtras(gameFolder))
            : new(ScriptHookState.Incomplete, "Installed, but " + string.Join(" and ", missing) + " is missing. Build and install again.");
    }

    /// <summary>
    /// The DLL the engine should load, or null: the switch is off, this engine cannot, or it is not installed.
    /// </summary>
    public static string? DllToLoad(Settings s, EngineKind kind)
    {
        if (!s.ScriptHook || !EngineCanLoad(kind) || s.GameFolder is not { Length: > 0 } folder) return null;
        var dll = CoreDll(folder);
        return File.Exists(dll) ? dll : null;
    }

    /// <summary>The key that opens the trainer, as installed (the installer's own default; the author's is F4).</summary>
    public static string MenuKey(string gameFolder)
    {
        try
        {
            var marker = Path.Combine(Folder(gameFolder), "xvoid-install.txt");
            if (File.Exists(marker))
                foreach (var line in File.ReadLines(marker))
                    if (line.StartsWith("key ", StringComparison.Ordinal))
                        return line[4..].Split(',')[0].Trim();
        }
        catch (IOException) { }
        return "F4";
    }

    /// <summary>Whether this install has Xvoid's Fun rows (the installer says so in its marker file).</summary>
    public static bool HasFunRows(string gameFolder) => MarkerSays(gameFolder, "fun yes");

    /// <summary>Whether this install tells the engine when the player is in a vehicle (the driving keys of the Keys page need it).</summary>
    public static bool HasDriveHook(string gameFolder) => MarkerSays(gameFolder, "drive yes");

    /// <summary>Whether this install has the LEONIDA-X menu (the curated menu, hotkeys, Play as, no-clip).</summary>
    public static bool HasLeonidaMenu(string gameFolder) => MarkerSays(gameFolder, "leonida yes");

    static bool MarkerSays(string gameFolder, string line)
    {
        try
        {
            var marker = Path.Combine(Folder(gameFolder), "xvoid-install.txt");
            return File.Exists(marker) && File.ReadLines(marker).Any(l => l.Trim() == line);
        }
        catch (IOException) { return false; }
    }

    /// <summary>"Installed.", or what building again would add to an install made before it existed.</summary>
    static string MissingExtras(string gameFolder)
    {
        var missing = new List<string>();
        if (!HasFunRows(gameFolder)) missing.Add("the Fun rows (explosive and fire bullets and punches)");
        if (!HasDriveHook(gameFolder)) missing.Add("the switch for the driving keys (mouse and keyboard)");
        if (!HasLeonidaMenu(gameFolder)) missing.Add("the LEONIDA-X menu");
        return missing.Count == 0 ? "Installed." : "Installed. Build and install again to add " + string.Join(" and ", missing) + ".";
    }

    /// <summary>The trainer rows the installer adds (an embedded copy of xvoid_fun.inc).</summary>
    public static string FunSource()
    {
        using var stream = typeof(ScriptHookVi).Assembly.GetManifestResourceStream("xvoid_fun.inc")
            ?? throw new InvalidOperationException("The Fun rows are not in this build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The header that passes "in a vehicle" to the engine (an embedded copy of xvoid_drive.hpp).</summary>
    public static string DriveSource()
    {
        using var stream = typeof(ScriptHookVi).Assembly.GetManifestResourceStream("xvoid_drive.hpp")
            ?? throw new InvalidOperationException("The driving switch is not in this build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The LEONIDA-X menu the installer adds (an embedded copy of xvoid_leonida.inc).</summary>
    public static string LeonidaSource()
    {
        using var stream = typeof(ScriptHookVi).Assembly.GetManifestResourceStream("xvoid_leonida.inc")
            ?? throw new InvalidOperationException("The LEONIDA-X menu is not in this build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>The installer's text (an embedded copy of Install-ScriptHookVI.ps1).</summary>
    public static string InstallerScript()
    {
        using var stream = typeof(ScriptHookVi).Assembly.GetManifestResourceStream("Install-ScriptHookVI.ps1")
            ?? throw new InvalidOperationException("The installer script is not in this build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Writes the installer into <paramref name="folder"/> and returns its path.</summary>
    public static string WriteInstaller(string folder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Install-ScriptHookVI.ps1");
        // A byte order mark: Windows PowerShell 5.1 reads a file without one as the ANSI code page.
        File.WriteAllText(path, InstallerScript(), new System.Text.UTF8Encoding(true));
        // The trainer rows go beside it: the script copies them into the source it fetches.
        File.WriteAllText(Path.Combine(folder, "xvoid_fun.inc"), FunSource(), new System.Text.UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder, "xvoid_drive.hpp"), DriveSource(), new System.Text.UTF8Encoding(false));
        File.WriteAllText(Path.Combine(folder, "xvoid_leonida.inc"), LeonidaSource(), new System.Text.UTF8Encoding(false));
        return path;
    }

    /// <summary>The arguments that run the installer in its own console window.</summary>
    public static string InstallerArguments(string scriptPath, string gameFolder, string workFolder, bool viceCity, bool f8) =>
        $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -GameFolder \"{gameFolder}\" -Work \"{workFolder}\" " +
        $"-Theme {(viceCity ? "ViceCity" : "Stock")} -Key {(f8 ? "F8" : "F4")} -Commit {Commit}";
}
