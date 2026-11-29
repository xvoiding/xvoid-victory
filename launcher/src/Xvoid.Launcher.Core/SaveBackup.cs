using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Xvoid.Launcher.Core;

public sealed record BackupResult(string? Folder, bool Skipped, int Files, string? Problem);

/// <summary>
/// Copies the game's saves (and its settings storage) to the launcher's backups folder, before a start and after a run, so a
/// crash or a bad engine build cannot take progress with it. A backup is made only when the saves changed since the last one,
/// and the newest ten automatic ones are kept; a backup made by hand with a label is never removed by the launcher.
/// The engine keeps everything under VICTORY_DATA_DIR: &lt;data&gt;\&lt;profile&gt;\saves and \storage (crash dumps and caches
/// in the same folder are left out). A backup mirrors that layout, so restoring is copying its folders back into the data folder.
/// </summary>
public static partial class SaveBackup
{
    public const int Keep = 10;
    const string FingerprintFile = ".fingerprint";
    static readonly string[] Parts = { "saves", "storage" };

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}_\d{6}$")]
    private static partial Regex AutoName();

    static IEnumerable<(string Full, string Relative)> Files(string dataDir)
    {
        if (!Directory.Exists(dataDir)) yield break;
        foreach (var profile in Directory.EnumerateDirectories(dataDir))
            foreach (var part in Parts)
            {
                var dir = Path.Combine(profile, part);
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    yield return (f, Path.GetRelativePath(dataDir, f));
            }
    }

    static string Fingerprint(IEnumerable<(string Full, string Relative)> files)
    {
        var sb = new StringBuilder();
        foreach (var (full, rel) in files.OrderBy(f => f.Relative, StringComparer.Ordinal))
        {
            using var s = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            sb.Append(rel.Replace('\\', '/')).Append('|').Append(Convert.ToHexString(SHA256.HashData(s))).Append('\n');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>The newest backup folder, or null.</summary>
    public static DirectoryInfo? Latest(string backupsDir) =>
        Directory.Exists(backupsDir)
            ? new DirectoryInfo(backupsDir).GetDirectories().Where(d => File.Exists(Path.Combine(d.FullName, FingerprintFile)))
                .OrderByDescending(d => d.LastWriteTimeUtc).FirstOrDefault()
            : null;

    public static BackupResult Run(string dataDir, string backupsDir, DateTime now, string? label = null)
    {
        try
        {
            var files = Files(dataDir).ToList();
            if (files.Count == 0) return new BackupResult(null, true, 0, null); // nothing saved yet

            var print = Fingerprint(files);
            if (Latest(backupsDir) is { } last && File.ReadAllText(Path.Combine(last.FullName, FingerprintFile)).Trim() == print)
                return new BackupResult(last.FullName, true, files.Count, null);

            Directory.CreateDirectory(backupsDir);
            var name = now.ToString("yyyy-MM-dd_HHmmss");
            if (!string.IsNullOrWhiteSpace(label))
                name += "_" + new string(label.Trim().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray());
            var target = Path.Combine(backupsDir, name);
            for (var i = 2; Directory.Exists(target); i++) target = Path.Combine(backupsDir, name + "-" + i);

            foreach (var (full, rel) in files)
            {
                var to = Path.Combine(target, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                using var from = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var output = new FileStream(to, FileMode.CreateNew, FileAccess.Write);
                from.CopyTo(output);
            }
            File.WriteAllText(Path.Combine(target, FingerprintFile), print);
            File.WriteAllText(Path.Combine(target, "RESTORE.txt"),
                "A backup of the game's saves, made by xvoid Launcher.\r\n" +
                "To restore it, close the game and the launcher, then copy the folders in here (each profile's saves and storage)\r\n" +
                "into %LOCALAPPDATA%\\xvoid-launcher\\data, replacing when asked.\r\n");
            Prune(backupsDir);
            return new BackupResult(target, false, files.Count, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new BackupResult(null, false, 0, e.Message);
        }
    }

    /// <summary>Removes all but the newest <paramref name="keep"/> automatic backups (those without a label).</summary>
    public static void Prune(string backupsDir, int keep = Keep)
    {
        if (!Directory.Exists(backupsDir)) return;
        foreach (var d in new DirectoryInfo(backupsDir).GetDirectories()
                     .Where(d => AutoName().IsMatch(d.Name) && File.Exists(Path.Combine(d.FullName, FingerprintFile)))
                     .OrderByDescending(d => d.Name, StringComparer.Ordinal).Skip(keep))
            try { d.Delete(recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
