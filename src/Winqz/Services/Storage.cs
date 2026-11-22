using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Winqz.Models;

namespace Winqz.Services;

/// <summary>App data folder (%AppData%\Winqz), settings file, and per-cookie DPAPI helpers. Accounts live in <see cref="Vault"/>.</summary>
public sealed class Storage
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("winqz-alt-manager/v1");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    // WINQZ_DATA_DIR lets developers point the app at a test folder instead of the real one.
    public string Dir { get; } = Environment.GetEnvironmentVariable("WINQZ_DATA_DIR") is { Length: > 0 } custom
        ? custom
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Winqz");
    private string SettingsPath => Path.Combine(Dir, "settings.json");

    public Storage() => Directory.CreateDirectory(Dir);

    public AppSettings LoadSettings()
    {
        try { return File.Exists(SettingsPath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Json) ?? new() : new(); }
        catch { return new(); }
    }

    public void SaveSettings(AppSettings settings)
    {
        var tmp = SettingsPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Json));
        File.Move(tmp, SettingsPath, overwrite: true);
    }

    public static string Protect(string cookie) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(cookie), Entropy, DataProtectionScope.CurrentUser));

    public static string Unprotect(string protectedCookie) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedCookie), Entropy, DataProtectionScope.CurrentUser));
}
