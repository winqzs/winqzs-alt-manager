using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Winqz.Models;

namespace Winqz.Services;

/// <summary>Reads and writes app data under %AppData%\Winqz. Cookies are encrypted with Windows DPAPI.</summary>
public sealed class Storage
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("winqz-alt-manager/v1");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public string Dir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Winqz");
    private string AccountsPath => Path.Combine(Dir, "accounts.json");
    private string SettingsPath => Path.Combine(Dir, "settings.json");

    public Storage() => Directory.CreateDirectory(Dir);

    public List<Account> LoadAccounts() => Load<List<Account>>(AccountsPath) ?? new();
    public void SaveAccounts(IEnumerable<Account> accounts) => Save(AccountsPath, accounts.ToList());

    public AppSettings LoadSettings() => Load<AppSettings>(SettingsPath) ?? new();
    public void SaveSettings(AppSettings settings) => Save(SettingsPath, settings);

    public static string Protect(string cookie) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(cookie), Entropy, DataProtectionScope.CurrentUser));

    public static string Unprotect(string protectedCookie) =>
        Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(protectedCookie), Entropy, DataProtectionScope.CurrentUser));

    private static T? Load<T>(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : default; }
        catch { return default; }
    }

    private static void Save<T>(string path, T value)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json));
        File.Move(tmp, path, overwrite: true);
    }
}
