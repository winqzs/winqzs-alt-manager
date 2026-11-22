using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Winqz.Models;

namespace Winqz.Services;

/// <summary>
/// A portable, password-protected copy of every account (.winqz file).
/// Unlike the vault it is NOT tied to this PC, so it can move to a new computer —
/// which is why it always needs its own password (AES-256-GCM, key from PBKDF2-SHA256, 600,000 rounds).
/// </summary>
public static class Backup
{
    private const int Iterations = 600_000;

    private sealed record Entry(long UserId, string Username, string DisplayName, string Group, string Note, string? Color, bool IsMain, string Cookie);
    private sealed record BackupFile(int V, string App, DateTimeOffset Created, int Count, string Salt, int Iterations, string Data);

    /// <returns>How many accounts were written.</returns>
    public static int Export(string path, string password, IEnumerable<Account> accounts)
    {
        var entries = new List<Entry>();
        foreach (var a in accounts)
        {
            string cookie;
            try { cookie = Storage.Unprotect(a.ProtectedCookie); }
            catch { continue; } // skip logins this Windows user can't read
            entries.Add(new Entry(a.UserId, a.Username, a.DisplayName, a.Group, a.Note, a.Color, a.IsMain, cookie));
        }

        var plain = JsonSerializer.SerializeToUtf8Bytes(entries);
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = Vault.DeriveKey(password, salt, Iterations);
        var sealedBytes = Vault.Encrypt(key, plain);
        CryptographicOperations.ZeroMemory(plain);
        CryptographicOperations.ZeroMemory(key);

        var file = new BackupFile(1, "Winqz", DateTimeOffset.Now, entries.Count, Convert.ToBase64String(salt), Iterations, Convert.ToBase64String(sealedBytes));
        File.WriteAllText(path, JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));
        return entries.Count;
    }

    /// <summary>Reads a backup. Throws <see cref="CryptographicException"/> on a wrong password.</summary>
    public static List<Account> Import(string path, string password)
    {
        var file = JsonSerializer.Deserialize<BackupFile>(File.ReadAllText(path))
                   ?? throw new InvalidDataException("That isn't a Winqz backup file.");
        if (file.App != "Winqz") throw new InvalidDataException("That isn't a Winqz backup file.");

        var key = Vault.DeriveKey(password, Convert.FromBase64String(file.Salt), file.Iterations);
        var plain = Vault.Decrypt(key, Convert.FromBase64String(file.Data));
        CryptographicOperations.ZeroMemory(key);
        var entries = JsonSerializer.Deserialize<List<Entry>>(plain) ?? new();
        CryptographicOperations.ZeroMemory(plain);

        return entries.Select(e => new Account
        {
            UserId = e.UserId,
            Username = e.Username,
            DisplayName = e.DisplayName,
            Group = e.Group,
            Note = e.Note,
            Color = e.Color,
            IsMain = e.IsMain,
            ProtectedCookie = Storage.Protect(e.Cookie),
            LoginValid = true,
        }).ToList();
    }
}
