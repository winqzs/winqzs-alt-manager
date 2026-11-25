using System.Text;

namespace Winqz.Services;

public enum LogLevel { Info, Warning, Error }

/// <summary>
/// Writes everything Winqz logs to log.txt (data folder next to the exe) or a daily file in %AppData%\Winqz\logs (kept 14 days),
/// including full error details, so problems can be looked at after the fact.
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();
    public static string Dir { get; private set; } = "";

    public static void Init(string dataDir)
    {
        _single = Storage.UsesFolderNames(dataDir);
        Dir = _single ? dataDir : Path.Combine(dataDir, "logs");
        Directory.CreateDirectory(Dir);
        try
        {
            if (_single)
            {
                if (File.Exists(TodayFile) && new FileInfo(TodayFile).Length > 5_000_000)
                    File.Move(TodayFile, Path.Combine(Dir, "log.old.txt"), overwrite: true);
                return;
            }
            foreach (var f in new DirectoryInfo(Dir).GetFiles("winqz-*.log").Where(f => f.LastWriteTime < DateTime.Now.AddDays(-14)))
                f.Delete();
        }
        catch { }
    }

    private static bool _single;
    public static string TodayFile => _single ? Path.Combine(Dir, "log.txt") : Path.Combine(Dir, $"winqz-{DateTime.Now:yyyy-MM-dd}.log");

    public static void Write(LogLevel level, string text, Exception? ex = null)
    {
        if (Dir.Length == 0) return;
        var sb = new StringBuilder().Append(DateTime.Now.ToString(_single ? "yyyy-MM-dd HH:mm:ss.fff" : "HH:mm:ss.fff")).Append(' ')
            .Append(level.ToString().ToUpperInvariant().PadRight(7)).Append(' ').Append(text);
        if (ex != null) sb.AppendLine().Append(ex);
        sb.AppendLine();
        lock (Gate)
        {
            try
            {
                var file = TodayFile;
                // New files start with a BOM so Notepad and PowerShell show names and emoji correctly.
                if (!File.Exists(file)) File.WriteAllText(file, "", new UTF8Encoding(true));
                File.AppendAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch { }
        }
    }
}
