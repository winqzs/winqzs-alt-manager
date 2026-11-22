using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Winqz.Models;

namespace Winqz.Services;

/// <summary>
/// The encrypted accounts file (accounts.vault).
///
/// Layers, outside in:
///  1. Windows DPAPI (current user) â€” the file can't be opened on another PC or by another Windows user.
///  2. AES-256-GCM â€” the whole account list (usernames, notes, cookies) is encrypted and tamper-checked.
///     The key is either a random device key (itself DPAPI-protected in vault.key) or, when a password
///     lock is set, derived from the password with PBKDF2-SHA256 (600,000 rounds).
///  3. Each cookie inside is additionally DPAPI-protected on its own.
/// </summary>
public sealed class Vault
{
    private const int Iterations = 600_000;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("winqz-vault/v1");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private sealed record VaultFile(int V, string Mode, string? Salt, int Iterations, string Data);

    private readonly string _dir;
    private byte[]? _key;
    private byte[]? _salt;

    public Vault(string dir) => _dir = dir;

    private string VaultPath => Path.Combine(_dir, "accounts.vault");
    private string KeyPath => Path.Combine(_dir, "vault.key");
    private string LegacyPath => Path.Combine(_dir, "accounts.json");

    public bool IsPasswordProtected { get; private set; }

    /// <summary>True when a password must be entered before the accounts can be read.</summary>
    public bool NeedsPassword => File.Exists(VaultPath) && ReadFile()?.Mode == "password";

    /// <summary>Opens the vault. Throws <see cref="CryptographicException"/> on a wrong password.</summary>
    public List<Account> Unlock(string? password)
    {
        if (!File.Exists(VaultPath))
        {
            // First run (or upgrade from the old plain accounts.json): create a device-key vault.
            var legacy = LoadLegacy();
            _key = LoadOrCreateDeviceKey();
            IsPasswordProtected = false;
            Save(legacy);
            if (File.Exists(LegacyPath)) File.Delete(LegacyPath);
            return legacy;
        }

        var file = ReadFile() ?? throw new CryptographicException("The accounts file is damaged.");
        if (file.Mode == "password")
        {
            if (string.IsNullOrEmpty(password)) throw new CryptographicException("Password required.");
            _salt = Convert.FromBase64String(file.Salt!);
            _key = DeriveKey(password, _salt, file.Iterations);
            IsPasswordProtected = true;
        }
        else
        {
            _key = LoadOrCreateDeviceKey();
            IsPasswordProtected = false;
        }

        var sealedBytes = ProtectedData.Unprotect(Convert.FromBase64String(file.Data), Entropy, DataProtectionScope.CurrentUser);
        var plain = Decrypt(_key, sealedBytes); // throws on wrong key / tampering
        return JsonSerializer.Deserialize<List<Account>>(plain) ?? new();
    }

    public void Save(IEnumerable<Account> accounts)
    {
        if (_key == null) throw new InvalidOperationException("Vault is locked.");
        var plain = JsonSerializer.SerializeToUtf8Bytes(accounts.ToList(), Json);
        var sealedBytes = Encrypt(_key, plain);
        CryptographicOperations.ZeroMemory(plain);
        var data = Convert.ToBase64String(ProtectedData.Protect(sealedBytes, Entropy, DataProtectionScope.CurrentUser));

        var file = IsPasswordProtected
            ? new VaultFile(1, "password", Convert.ToBase64String(_salt!), Iterations, data)
            : new VaultFile(1, "device", null, 0, data);

        var tmp = VaultPath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(file, Json));
        File.Move(tmp, VaultPath, overwrite: true);
    }

    /// <summary>Sets, changes (non-null) or removes (null) the password lock, re-encrypting everything.</summary>
    public void SetPassword(string? password, IEnumerable<Account> accounts)
    {
        if (string.IsNullOrEmpty(password))
        {
            _key = LoadOrCreateDeviceKey();
            _salt = null;
            IsPasswordProtected = false;
        }
        else
        {
            _salt = RandomNumberGenerator.GetBytes(16);
            _key = DeriveKey(password, _salt, Iterations);
            IsPasswordProtected = true;
        }
        Save(accounts);
    }

    /// <summary>Deletes all saved accounts (used when the password is forgotten).</summary>
    public void Reset()
    {
        if (File.Exists(VaultPath)) File.Delete(VaultPath);
        _key = null;
        IsPasswordProtected = false;
    }

    private VaultFile? ReadFile()
    {
        try { return JsonSerializer.Deserialize<VaultFile>(File.ReadAllText(VaultPath)); }
        catch { return null; }
    }

    private List<Account> LoadLegacy()
    {
        try { return File.Exists(LegacyPath) ? JsonSerializer.Deserialize<List<Account>>(File.ReadAllText(LegacyPath)) ?? new() : new(); }
        catch { return new(); }
    }

    private byte[] LoadOrCreateDeviceKey()
    {
        if (File.Exists(KeyPath))
            return ProtectedData.Unprotect(File.ReadAllBytes(KeyPath), Entropy, DataProtectionScope.CurrentUser);
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllBytes(KeyPath, ProtectedData.Protect(key, Entropy, DataProtectionScope.CurrentUser));
        return key;
    }

    internal static byte[] DeriveKey(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, 32);

    // Layout: nonce(12) | tag(16) | ciphertext
    internal static byte[] Encrypt(byte[] key, byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[plain.Length];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, plain, cipher, tag);
        return [.. nonce, .. tag, .. cipher];
    }

    internal static byte[] Decrypt(byte[] key, byte[] blob)
    {
        if (blob.Length < 28) throw new CryptographicException("The accounts file is damaged.");
        var nonce = blob.AsSpan(0, 12);
        var tag = blob.AsSpan(12, 16);
        var cipher = blob.AsSpan(28);
        var plain = new byte[cipher.Length];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, cipher, tag, plain);
        return plain;
    }
}
