using System.Security.Cryptography;

namespace Xvoid.Launcher.Core;

/// <summary>
/// The first-start warm-up. The NVIDIA engine's author found that a new victory.exe stays at a flat 14 fps on its first run
/// and is normal from the second, but only with DLSS frame generation ready or on: Streamline's swap chain is what held it
/// (the engine's issues #515, #574); without it a first run plays at full speed. The engine's own launcher plays a new exe
/// 10 seconds into the game's world and starts it again, once. This does the same from the launcher, where the engine
/// cannot restart itself (the launcher reads the engine's output).
/// </summary>
public static class WarmUp
{
    /// <summary>Seconds of play, counted from the first frame of the world, after which the build is marked and started again.</summary>
    public const int Seconds = 10;

    /// <summary>A frame of the game's world, not of its boot and title screens: 100 draws or more, as the engine counts it.</summary>
    public const int WorldDraws = 100;

    /// <summary>The mark for this exact program: the first 16 hex digits of its SHA-256, as the engine names its own marks.</summary>
    public static string MarkFile(AppPaths paths, string exe)
    {
        using var stream = File.OpenRead(exe);
        var hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        return Path.Combine(paths.Warmed, hash[..16]);
    }

    /// <summary>
    /// True when this start should be the warm-up one: the NVIDIA engine with frame generation ready or on in this start's
    /// switches, a program with no mark, and the setting on.
    /// </summary>
    public static bool Due(Settings s, EngineKind kind, LaunchPlan plan, string markFile) =>
        s.WarmUp && kind == EngineKind.Nvidia
        && plan.Environment.TryGetValue("VICTORY_FRAMEGEN", out var fg) && fg == "1"
        && !File.Exists(markFile);

    public static void Mark(string markFile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(markFile)!);
        File.WriteAllText(markFile, "this victory.exe was run once for the warm-up (its first start, then a restart)\r\n");
    }
}
