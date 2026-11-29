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
}
