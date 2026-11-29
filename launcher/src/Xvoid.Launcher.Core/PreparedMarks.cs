using System.Security.Cryptography;

namespace Xvoid.Launcher.Core;

/// <summary>
/// What "shaders translated" and "pipelines made" are remembered against. They used to be tied to the engine's release tag,
/// so a rebuild of the very same code under a new tag asked for hours of work again. They are now tied to the program
/// itself: the first 16 hex digits of victory.exe's SHA-256, the same name the warm-up marks use. A new tag with the same
/// program keeps its marks; a program that changed loses them, because the cache it made may not fit the new one.
/// An older mark, written as "NVIDIA v0.1.7", still counts while that tag is the one installed, and is turned into a hash on start.
/// </summary>
public static class PreparedMarks
{
    const string Prefix = "exe:";

    static readonly object Gate = new();
    static readonly Dictionary<string, (long Length, DateTime Written, string Hash)> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The first 16 hex digits of the program's SHA-256, read from the file every time.</summary>
    public static string Hash16(string exe)
    {
        using var stream = File.OpenRead(exe);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant()[..16];
    }

    /// <summary>The same hash, kept until the file's size or time changes; the pages ask for it often.</summary>
    static string CachedHash16(string exe)
    {
        var info = new FileInfo(exe);
        lock (Gate)
        {
            if (Known.TryGetValue(info.FullName, out var k) && k.Length == info.Length && k.Written == info.LastWriteTimeUtc) return k.Hash;
        }
        var hash = Hash16(exe);
        lock (Gate) Known[info.FullName] = (info.Length, info.LastWriteTimeUtc, hash);
        return hash;
    }

    /// <summary>The mark for this program, or null when there is no program.</summary>
    public static string? Stamp(string? exe)
    {
        if (exe is null) return null;
        try { return Prefix + CachedHash16(exe); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>True when the kind's recorded mark is this program's, or the old tag label that is still the installed one.</summary>
    public static bool Is(Dictionary<string, string> marks, EngineKind kind, string? stamp, string label) =>
        marks.TryGetValue(EngineKinds.Folder(kind), out var v) && ((stamp is not null && v == stamp) || v == label);

    /// <summary>Turns a kind's old tag mark that is still current into the program's hash. True when something changed.</summary>
    public static bool Upgrade(Settings s, EngineKind kind, string label, string? stamp)
    {
        if (stamp is null) return false;
        var changed = false;
        foreach (var marks in new[] { s.ShadersPrepared, s.PipelinesPrepared })
        {
            if (marks.TryGetValue(EngineKinds.Folder(kind), out var v) && v == label) { marks[EngineKinds.Folder(kind)] = stamp; changed = true; }
        }
        return changed;
    }
}
