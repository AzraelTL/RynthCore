using System.Globalization;
using System.Text;

namespace RynthCore;

/// <summary>
/// Text logs with a fixed size cap and per-day roll retention, kept in <c>Documents\RynthLogs\</c>
/// (they used to sit on the desktop: anything still there is moved over on first use). The active
/// file is <c>{fileStem}.log</c>. When it reaches <see cref="MaxActiveFileBytes"/> it is renamed in
/// the same folder with a time-stamped name, then a new active file is created. For each <paramref name="fileStem"/> and each calendar day, at most
/// <see cref="MaxRolledFilesPerLocalDay"/> archived files are kept (oldest for that day deleted first).
/// </summary>
public static class DesktopRollingLog
{
    // 10 MB active segment, up to 10 rolled segments per local calendar day.
    public const long MaxActiveFileBytes = 10L * 1024 * 1024;
    public const int MaxRolledFilesPerLocalDay = 10;

    private static readonly string DesktopDir =
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

    /// <summary>Where every log lives now: Documents\RynthLogs (the desktop only when Windows reports
    /// no Documents folder).</summary>
    private static readonly string ArchiveDir = Path.Combine(DocumentsOrDesktop(), "RynthLogs");

    private static bool _movedFromDesktop;

    private static string DocumentsOrDesktop()
    {
        string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return string.IsNullOrWhiteSpace(docs) ? DesktopDir : docs;
    }

    /// <summary>Pre-defined stems for the three Rynth products (one file each on the desktop).</summary>
    public const string StemEngine = "RynthCore";
    public const string StemLauncher = "RynthCore-Launcher";
    public const string StemInjector = "RynthCore-Injector";

    private static readonly object Gate = new();

    /// <param name="fileStem">File name without extension, e.g. <see cref="StemEngine"/>.</param>
    public static void AppendLine(string fileStem, string line)
    {
        string stem = SanitizeStem(fileStem);
        string text = line ?? string.Empty;
        if (text.Length > 0 && text[^1] is not '\n' and not '\r')
            text += Environment.NewLine;

        lock (Gate)
        {
            try
            {
                string active = Path.Combine(ArchiveDir, stem + ".log");
                Directory.CreateDirectory(ArchiveDir);
                if (!_movedFromDesktop)
                {
                    _movedFromDesktop = true;
                    MoveFromDesktop();
                }

                if (File.Exists(active) && new FileInfo(active).Length + Encoding.UTF8.GetByteCount(text) > MaxActiveFileBytes)
                    RotateToArchive(stem, active);

                using var stream = new FileStream(active, FileMode.Append, FileAccess.Write, FileShare.Read);
                var bytes = Encoding.UTF8.GetBytes(text);
                stream.Write(bytes, 0, bytes.Length);
            }
            catch
            {
                // Intentionally silent: logging must not crash host.
            }
        }
    }

    // One time per run: logs left on the desktop by earlier versions go to Documents\RynthLogs, and the
    // desktop's RynthLogs folder is removed once it is empty. Best effort; a file in use stays put.
    private static void MoveFromDesktop()
    {
        try
        {
            if (string.IsNullOrWhiteSpace(DesktopDir)) return;
            string oldDir = Path.Combine(DesktopDir, "RynthLogs");
            if (string.Equals(Path.GetFullPath(oldDir), Path.GetFullPath(ArchiveDir), StringComparison.OrdinalIgnoreCase)) return;

            foreach (string stem in new[] { StemEngine, StemLauncher, StemInjector })
                MoveOne(Path.Combine(DesktopDir, stem + ".log"), stem);

            if (!Directory.Exists(oldDir)) return;
            foreach (string f in Directory.GetFiles(oldDir, "*.log", SearchOption.TopDirectoryOnly))
                MoveOne(f, Path.GetFileNameWithoutExtension(f));
            if (!Directory.EnumerateFileSystemEntries(oldDir).Any()) Directory.Delete(oldDir);
        }
        catch
        {
            // ignore: the old files simply stay where they are
        }
    }

    private static void MoveOne(string from, string stem)
    {
        try
        {
            if (!File.Exists(from)) return;
            string to = Path.Combine(ArchiveDir, Path.GetFileName(from));
            if (File.Exists(to))
                to = Path.Combine(ArchiveDir, stem + "-desktop-" + DateTime.Now.ToString("yyyyMMdd-HHmmssfff", CultureInfo.InvariantCulture) + ".log");
            File.Move(from, to, overwrite: false);
        }
        catch
        {
            // in use or not allowed: leave it
        }
    }

    // Moves current active file to RynthLogs; trims same-day archives for this stem, then the move.
    private static void RotateToArchive(string stem, string activePath)
    {
        string ymd = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string prefix = stem + "-roll-" + ymd + "-";

        PruneOldestRolledForPrefix(prefix);

        string destName = prefix + DateTime.Now.ToString("HHmmssfff", CultureInfo.InvariantCulture) + ".log";
        string destPath = Path.Combine(ArchiveDir, destName);
        if (File.Exists(destPath)) File.Delete(destPath);
        try
        {
            File.Move(activePath, destPath, overwrite: false);
        }
        catch
        {
            try
            {
                if (File.Exists(destPath)) File.Delete(destPath);
            }
            catch
            {
                // ignore
            }

            if (File.Exists(activePath)) File.Delete(activePath);
        }
    }

    // Ensures that after a new file with this prefix is created, at most MaxRolledFilesPerLocalDay rolled files for this prefix+day exist.
    private static void PruneOldestRolledForPrefix(string prefix)
    {
        if (!Directory.Exists(ArchiveDir)) return;

        var todaysRolled = new DirectoryInfo(ArchiveDir)
            .GetFiles(prefix + "*.log", SearchOption.TopDirectoryOnly)
            .OrderBy(f => f.CreationTimeUtc)
            .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Delete oldest rolled segments until a new one would not exceed the daily cap.
        while (todaysRolled.Count >= MaxRolledFilesPerLocalDay)
        {
            try
            {
                todaysRolled[0].Delete();
                todaysRolled.RemoveAt(0);
            }
            catch
            {
                break;
            }
        }
    }

    private static string SanitizeStem(string? stem)
    {
        if (string.IsNullOrWhiteSpace(stem)) return "RynthLog";
        var invalid = Path.GetInvalidFileNameChars();
        var b = new StringBuilder(stem.Length);
        foreach (var ch in stem.Trim())
        {
            if (!invalid.Contains(ch) && ch != Path.DirectorySeparatorChar && ch != Path.AltDirectorySeparatorChar)
                b.Append(ch);
        }

        string t = b.ToString();
        return t.Length == 0 ? "RynthLog" : t;
    }
}
