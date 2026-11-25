using System.Text;

namespace Winqz.Services;

public enum LogLevel { Info, Warning, Error }

/// <summary>
/// Writes everything Winqz logs to a daily file in %AppData%\Winqz\logs (kept 14 days),
/// including full error details, so problems can be looked at after the fact.
/// </summary>
public static class AppLog
{
    private static readonly object Gate = new();
    public static string Dir { get; private set; } = "";

    public static void Init(string dataDir)
    {
        Dir = Path.Combine(dataDir, "logs");
        Directory.CreateDirectory(Dir);
        try
        {
            foreach (var f in new DirectoryInfo(Dir).GetFiles("winqz-*.log").Where(f => f.LastWriteTime < DateTime.Now.AddDays(-14)))
                f.Delete();
        }
        catch { }
    }

    public static string TodayFile => Path.Combine(Dir, $"winqz-{DateTime.Now:yyyy-MM-dd}.log");

    public static void Write(LogLevel level, string text, Exception? ex = null)
    {
        if (Dir.Length == 0) return;
        var sb = new StringBuilder().Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append(' ')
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
