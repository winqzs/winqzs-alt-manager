using System.Diagnostics;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Win32;

namespace Winqz.Services;

/// <summary>
/// Finds the standard Roblox build so it can be started directly. Accounts in Roblox test groups download other builds in
/// the background and repoint the roblox-player: link at them; the next launch through that link then runs the installer.
/// </summary>
public static class RobloxInstall
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly string Versions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");
    private static string? _current;
    private static DateTime _checkedAt;

    /// <summary>The up-to-date standard player, or null when the link has to be used (not installed yet, or Bloxstrap handles it).</summary>
    public static async Task<string?> FindPlayerAsync()
    {
        if (!LinkIsPlainRoblox()) return null;
        if (_current == null || DateTime.Now - _checkedAt > TimeSpan.FromMinutes(5))
        {
            try
            {
                using var doc = JsonDocument.Parse(await Http.GetStringAsync("https://clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer"));
                _current = doc.RootElement.GetProperty("clientVersionUpload").GetString();
                _checkedAt = DateTime.Now;
            }
            catch (Exception ex) { AppLog.Write(LogLevel.Warning, "Couldn't check the current Roblox version", ex); }
        }
        if (string.IsNullOrEmpty(_current) || _current != Path.GetFileName(_current)) return null;
        var dir = Path.Combine(Versions, _current);
        var complete = new[] { "RobloxPlayerBeta.exe", "RobloxPlayerBeta.dll", "AppSettings.xml" }.All(f => File.Exists(Path.Combine(dir, f)));
        return complete ? Path.Combine(dir, "RobloxPlayerBeta.exe") : null;
    }

    public static bool InstallerRunning()
    {
        var found = Process.GetProcessesByName("RobloxPlayerInstaller");
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    private static bool LinkIsPlainRoblox()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Classes\roblox-player\shell\open\command");
            return key?.GetValue(null) is not string cmd || cmd.Contains(Versions, StringComparison.OrdinalIgnoreCase);
        }
        catch { return true; }
    }
}