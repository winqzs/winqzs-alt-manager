using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Winqz.Models;

namespace Winqz.Services;

/// <summary>App data folder (%AppData%\Winqz), settings file, and per-cookie DPAPI helpers. Accounts live in <see cref="Vault"/>.</summary>
public sealed class Storage
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("winqz-alt-manager/v1");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Dir { get; } = FindDir();
    private string SettingsPath => Path.Combine(Dir, UsesFolderNames(Dir) ? "WinqzSettings.json" : "settings.json");
    private string RecentPath => Path.Combine(Dir, "RecentGames.json");

    // WINQZ_DATA_DIR lets developers point the app at a test folder instead of the real one.
    // Otherwise data sits next to Winqz.exe when that folder is set up for it, else in %AppData%\Winqz.
    private static string FindDir()
    {
        if (Environment.GetEnvironmentVariable("WINQZ_DATA_DIR") is { Length: > 0 } custom) return custom;
        var exeDir = Path.GetDirectoryName(Environment.ProcessPath);
        if (exeDir != null && UsesFolderNames(exeDir)) return exeDir;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Winqz");
    }

    /// <summary>True when a folder holds Winqz's own data files (any one is enough, so a lost file never silently switches folder).</summary>
    public static bool UsesFolderNames(string dir) =>
        new[] { "AccountData.json", "AccountData.json.backup", "WinqzSettings.json" }.Any(f => File.Exists(Path.Combine(dir, f)));

    public Storage() => Directory.CreateDirectory(Dir);

    public AppSettings LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new();
            var text = File.ReadAllText(SettingsPath);
            var s = JsonSerializer.Deserialize<AppSettings>(text, Json) ?? new();
            if (UsesFolderNames(Dir) && File.Exists(RecentPath))
            {
                try { s.RecentPlaces = JsonSerializer.Deserialize<List<SavedPlace>>(File.ReadAllText(RecentPath), Json) ?? new(); }
                catch { /* only the recent list is lost */ }
            }
            if (s.SettingsVersion < 3 && text.Contains("\"SettingsVersion\""))
            {
                // v3: launching is never held back by a window limit or CPU unless you turn that on.
                s.MaxRunning = 0;
                s.PauseOnHighCpu = false;
                s.SettingsVersion = 3;
            }
            if (!text.Contains("\"SettingsVersion\""))
            {
                // v2: no FPS cap by default, smoother previews.
                s.FpsCap = 0;
                s.CaptureFps = Math.Max(s.CaptureFps, 10);
                s.MaxRunning = 0;
                s.PauseOnHighCpu = false;
                s.SettingsVersion = 3;
            }
            return s;
        }
        catch { return new(); }
    }

    public void SaveSettings(AppSettings settings)
    {
        if (!UsesFolderNames(Dir))
        {
            WriteFile(SettingsPath, JsonSerializer.Serialize(settings, Json));
            return;
        }
        WriteFile(RecentPath, JsonSerializer.Serialize(settings.RecentPlaces, Json));
        var node = JsonSerializer.SerializeToNode(settings, Json)!.AsObject();
        node.Remove(nameof(AppSettings.RecentPlaces));
        WriteFile(SettingsPath, node.ToJsonString(Json));
    }

    private static void WriteFile(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text);
        File.Move(tmp, path, overwrite: true);
    }

    public static string Protect(string cookie) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(cookie), Entropy, DataProtectionScope.CurrentUser));

    public static string Unprotect(string protectedCookie) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedCookie), Entropy, DataProtectionScope.CurrentUser));
}
