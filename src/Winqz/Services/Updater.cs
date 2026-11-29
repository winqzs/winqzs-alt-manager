using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Winqz.Services;

/// <summary>
/// Keeps Winqz up to date from its GitHub releases. A newer release is downloaded, checked against GitHub's
/// SHA-256 checksum, and swapped in for Winqz.exe (a running exe can be renamed, so this works while Winqz is open).
/// The new version starts the next time Winqz opens, or straight away with "Restart".
/// </summary>
public sealed partial class Updater : ObservableObject
{
    private const string Repo = "winqzs/winqzs-alt-manager";
    private static readonly HttpClient Http = CreateClient();

    private readonly AppState _app;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromHours(6) };
    private bool _busy;

    public Version Current { get; } = Trim(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0));
    public string CurrentText => "v" + Current.ToString(3);

    [ObservableProperty] private string _status = "Not checked yet";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isReadyToRestart;
    [ObservableProperty] private string? _readyVersion;

    /// <summary>Asks the app to close (with the usual Roblox warning) and open the new version.</summary>
    public event Action? RestartRequested;

    public Updater(AppState app)
    {
        _app = app;
        _timer.Tick += async (_, _) => await CheckAsync(manual: false);
    }

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Winqz-Updater");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    private static string ExePath => Environment.ProcessPath ?? "";
    private static string Dir => Path.GetDirectoryName(ExePath) ?? "";

    /// <summary>Only the downloaded single-file Winqz.exe updates itself (not a developer build).</summary>
    public static bool CanSelfUpdate =>
        Path.GetFileName(ExePath).Equals("Winqz.exe", StringComparison.OrdinalIgnoreCase)
        && !File.Exists(Path.Combine(Dir, "Winqz.dll"))
        && !Dir.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase);

    public void Start()
    {
        CleanUpOldFiles();
        _timer.Start();
        _ = CheckAsync(manual: false);
    }

    [RelayCommand]
    private Task CheckNow() => CheckAsync(manual: true);

    [RelayCommand]
    private void Restart() => RestartRequested?.Invoke();

    /// <summary>Restarts into the new exe once this one has fully closed.</summary>
    public static void LaunchNewVersion()
    {
        try { Process.Start(new ProcessStartInfo(ExePath) { UseShellExecute = true, WorkingDirectory = Dir }); }
        catch (Exception ex) { AppLog.Write(LogLevel.Error, "Couldn't restart Winqz after updating", ex); }
    }

    private async Task CheckAsync(bool manual)
    {
        if (_busy || IsReadyToRestart) return;
        _busy = true;
        IsBusy = true;
        try
        {
            Status = "Checking for updates…";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{Repo}/releases/latest"));
            var root = doc.RootElement;
            var tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsed))
            {
                Status = $"Couldn't read the latest version ({tag})";
                return;
            }
            var latest = Trim(parsed);
            if (latest <= Current)
            {
                Status = $"Up to date ({CurrentText}) · checked {DateTime.Now:HH:mm}";
                if (manual) _app.Notify("Winqz is up to date", CurrentText, ToastKind.Success);
                return;
            }

            var version = "v" + latest.ToString(3);
            if (!CanSelfUpdate)
            {
                Status = $"{version} is available. Download it from GitHub (this copy can't update itself).";
                if (manual) _app.Notify("Update available", Status);
                return;
            }
            if (!_app.Settings.AutoUpdate && !manual)
            {
                Status = $"{version} is available. Click \"Check now\" to install it.";
                _app.Notify("Winqz update available", $"{version} · Settings → App & data to install");
                return;
            }

            var asset = root.GetProperty("assets").EnumerateArray()
                .FirstOrDefault(a => a.GetProperty("name").GetString() is { } n && n.StartsWith("Winqz-") && n.EndsWith("-win-x64.zip"));
            if (asset.ValueKind != JsonValueKind.Object)
            {
                Status = $"{version} has no Windows download yet";
                return;
            }
            var digest = asset.TryGetProperty("digest", out var d) ? d.GetString() : null;
            if (digest is not { } sha || !sha.StartsWith("sha256:"))
            {
                Status = $"{version} has no checksum on GitHub, so it wasn't installed";
                return;
            }

            await InstallAsync(asset.GetProperty("browser_download_url").GetString()!, sha["sha256:".Length..], latest, version);
        }
        catch (Exception ex)
        {
            Status = "Couldn't check for updates: " + ex.Message;
            AppLog.Write(LogLevel.Warning, "Update check failed", ex);
            if (manual) _app.Notify("Update check failed", ex.Message, ToastKind.Problem);
        }
        finally
        {
            _busy = false;
            IsBusy = false;
        }
    }

    private async Task InstallAsync(string url, string expectedSha, Version latest, string version)
    {
        Status = $"Downloading {version}…";
        var zip = Path.Combine(Path.GetTempPath(), $"Winqz-update-{Guid.NewGuid():N}.zip");
        var staged = ExePath + ".new";
        try
        {
            await using (var src = await Http.GetStreamAsync(url))
            await using (var dst = File.Create(zip))
                await src.CopyToAsync(dst);

            string actual;
            await using (var f = File.OpenRead(zip))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(f));
            if (!actual.Equals(expectedSha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("the download didn't match GitHub's checksum");

            using (var archive = ZipFile.OpenRead(zip))
            {
                var entry = archive.Entries.FirstOrDefault(e => e.FullName.Equals("Winqz.exe", StringComparison.OrdinalIgnoreCase))
                            ?? throw new InvalidDataException("the download has no Winqz.exe");
                entry.ExtractToFile(staged, overwrite: true);
            }

            var info = FileVersionInfo.GetVersionInfo(staged);
            if (info.ProductName != "Winqz Alt Manager" || !Version.TryParse(info.FileVersion, out var fileVersion) || Trim(fileVersion) != latest)
                throw new InvalidDataException("the downloaded Winqz.exe isn't " + version);

            // Swap: the running exe moves aside, the new one takes its name. Undo if anything fails.
            var old = ExePath + ".old";
            File.Move(ExePath, old, overwrite: true);
            try { File.Move(staged, ExePath); }
            catch
            {
                File.Move(old, ExePath, overwrite: true);
                throw;
            }

            ReadyVersion = version;
            IsReadyToRestart = true;
            Status = $"{version} is installed. Restart Winqz to use it.";
            _app.Log($"Updated Winqz to {version}; restart to use it");
            _app.Notify($"Winqz {version} is ready", "Restart Winqz to use it (top bar, or next time you open it).", ToastKind.Success);
        }
        catch (Exception ex)
        {
            Status = $"Couldn't install {version}: {ex.Message}";
            _app.LogError($"Couldn't install Winqz {version}", ex, toast: false);
        }
        finally
        {
            try { File.Delete(zip); } catch { }
            try { if (File.Exists(staged)) File.Delete(staged); } catch { }
        }
    }

    private static void CleanUpOldFiles()
    {
        foreach (var leftover in new[] { ExePath + ".old", ExePath + ".new" })
        {
            try { if (File.Exists(leftover)) File.Delete(leftover); } catch { /* the old process may still be closing */ }
        }
    }
}
