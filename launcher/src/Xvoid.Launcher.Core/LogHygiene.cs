using System.Text;

namespace Xvoid.Launcher.Core;

/// <summary>Keeps the launcher's own files from growing without end (launcher-crash.txt reached 3.3 GB in an error storm).</summary>
public static class LogHygiene
{
    public const long CrashFileMax = 5L * 1024 * 1024;
    public const long CrashFileKeep = 1L * 1024 * 1024;

    /// <summary>
    /// When the file is over <paramref name="maxBytes"/>, keeps only its last <paramref name="keepBytes"/>, from the start of a
    /// line, under a one-line note. Reads only the end, so a multi-gigabyte file is cheap. True when it was cut.
    /// </summary>
    public static bool CapFile(string path, long maxBytes = CrashFileMax, long keepBytes = CrashFileKeep)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= maxBytes) return false;

            var length = info.Length;
            var tail = new byte[keepBytes];
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                stream.Seek(length - keepBytes, SeekOrigin.Begin);
                stream.ReadExactly(tail);
            }
            var start = Array.IndexOf(tail, (byte)'\n') + 1; // from the next whole line
            var note = Encoding.UTF8.GetBytes($"[{length - (tail.Length - start):N0} earlier bytes removed to keep this file small]\n");

            var temp = path + ".tmp";
            using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write))
            {
                output.Write(note);
                output.Write(tail, start, tail.Length - start);
            }
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// The lowest card memory budget, in MB, that the engine logged near the start and near the end of its newest run log in
    /// <paramref name="logsDir"/> (a log can be 60 MB, so only its two ends are read). Null when there is none.
    /// </summary>
    public static int? LastCardBudgetMb(string logsDir, int headBytes = 400_000, int tailBytes = 1_500_000)
    {
        try
        {
            var newest = new DirectoryInfo(logsDir).GetFiles("run-*.log").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
            if (newest is null) return null;
            int? low = null;
            using var fs = new FileStream(newest.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            foreach (var (from, count) in new[] { (0L, (long)headBytes), (Math.Max(headBytes, fs.Length - tailBytes), (long)tailBytes) })
            {
                if (from >= fs.Length) continue;
                fs.Seek(from, SeekOrigin.Begin);
                var buf = new byte[Math.Min(count, fs.Length - from)];
                var read = fs.Read(buf, 0, buf.Length);
                foreach (var line in System.Text.Encoding.UTF8.GetString(buf, 0, read).Split('\n'))
                    if (LogParser.ParseCardBudgetMb(line) is { } mb && (low is null || mb < low)) low = mb;
            }
            return low;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
