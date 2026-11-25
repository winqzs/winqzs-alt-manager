using System.Text;
using System.Text.RegularExpressions;

namespace Winqz.Services;

/// <summary>What a Roblox client's own log says about it.</summary>
public sealed record LogFacts(long? UserId, long? PlaceId, string? JobId, string? DisconnectReason);

/// <summary>
/// Reads Roblox's log files (%LocalAppData%\Roblox\logs). Each client writes one log that is created when
/// the client starts, so a window is matched to its log by start time. The log tells us which user is
/// signed in, which place and server it joined, and whether it lost connection.
/// </summary>
public static partial class RobloxLogReader
{
    public static string LogDir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "logs");

    /// <summary>The player log created closest to <paramref name="processStart"/> (within 15 s), not already claimed.</summary>
    public static string? FindLog(DateTime processStart, ISet<string> claimed)
    {
        try
        {
            if (!Directory.Exists(LogDir)) return null;
            return new DirectoryInfo(LogDir).EnumerateFiles("*_Player_*_last.log")
                .Where(f => !f.Name.Contains("CrashHandler", StringComparison.OrdinalIgnoreCase) && !claimed.Contains(f.FullName))
                .Select(f => (f, Gap: Math.Abs((f.CreationTime - processStart).TotalSeconds)))
                .Where(x => x.Gap <= 15)
                .OrderBy(x => x.Gap)
                .Select(x => x.f.FullName)
                .FirstOrDefault();
        }
        catch { return null; }
    }

    /// <summary>Reads anything new since <paramref name="offset"/> and returns what it found (only fields seen in the new part).</summary>
    public static LogFacts ReadNew(string path, ref long offset)
    {
        string text;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length <= offset) return new LogFacts(null, null, null, null);
            fs.Seek(offset, SeekOrigin.Begin);
            var buffer = new byte[fs.Length - offset];
            var read = fs.Read(buffer, 0, buffer.Length);
            offset += read;
            text = Encoding.UTF8.GetString(buffer, 0, read);
        }
        catch { return new LogFacts(null, null, null, null); }

        long? userId = null, placeId = null;
        string? jobId = null, disconnect = null;

        foreach (Match m in UserIdRx().Matches(text)) userId = long.Parse(m.Groups[1].Value);
        foreach (Match m in JoinRx().Matches(text)) { jobId = m.Groups[1].Value; placeId = long.Parse(m.Groups[2].Value); }
        if (placeId == null) foreach (Match m in PlaceIdRx().Matches(text)) placeId = long.Parse(m.Groups[1].Value);
        // Only the newest event counts: a disconnect followed by a join means the client just changed server.
        // 285 is Roblox leaving on purpose (changing server or going back to its home page), not a lost connection.
        var lastJoin = JoinRx().Matches(text).LastOrDefault()?.Index ?? -1;
        var dc = DisconnectRx().Matches(text).LastOrDefault(m => m.Index > lastJoin && !m.Groups[1].Value.Trim().StartsWith("285"));
        if (dc != null) disconnect = dc.Groups[1].Value.Trim();

        return new LogFacts(userId, placeId, jobId, disconnect);
    }

    [GeneratedRegex(@"userid:(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex UserIdRx();

    [GeneratedRegex(@"Joining game '([0-9a-fA-F-]{36})' place (\d+)")]
    private static partial Regex JoinRx();

    [GeneratedRegex(@"placeid:(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex PlaceIdRx();

    [GeneratedRegex(@"(?:Lost connection with reason\s*:?|Sending disconnect with reason\s*:?|Disconnection Notification\.?\s*Reason:?)\s*([^\r\n]*)", RegexOptions.IgnoreCase)]
    private static partial Regex DisconnectRx();
}
