using CommunityToolkit.Mvvm.ComponentModel;

namespace Winqz.Models;

/// <summary>A saved Roblox account. The login cookie is stored encrypted (DPAPI, current Windows user).</summary>
public sealed class Account
{
    public long UserId { get; set; }
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Group { get; set; } = "";
    public string Note { get; set; } = "";
    public string ProtectedCookie { get; set; } = "";
    public DateTimeOffset? LastLaunched { get; set; }
    public DateTimeOffset? LastChecked { get; set; }
    public bool LoginValid { get; set; } = true;
    /// <summary>Colour tag shown as a ring around the avatar (hex, or null for none).</summary>
    public string? Color { get; set; }
    /// <summary>Main accounts are skipped by "Select all".</summary>
    public bool IsMain { get; set; }
}

public sealed class SavedPlace
{
    public string Name { get; set; } = "";
    public string Input { get; set; } = "";
    public string? IconUrl { get; set; }
    /// <summary>User IDs of the accounts last launched into this place (for Quick play).</summary>
    public List<long> PlayedWith { get; set; } = new();
}

/// <summary>Where to send an account: a place, optionally a private server.</summary>
public sealed record PlaceTarget(long PlaceId, string? LinkCode, string Label, string? IconUrl = null, string? JobId = null);

/// <summary>All user settings. Saved by Storage whenever a value changes.</summary>
public sealed partial class AppSettings : ObservableObject
{
    // Launching
    [ObservableProperty] private int _launchDelaySeconds = 45;
    [ObservableProperty] private bool _randomizeDelay = true;
    [ObservableProperty] private int _maxRunning; // 0 = no limit
    [ObservableProperty] private bool _autoRejoin = true;
    [ObservableProperty] private int _maxRejoinAttempts = 3;

    // Multi-Roblox
    [ObservableProperty] private bool _multiRoblox = true;
    [ObservableProperty] private bool _closeRobloxOnExit;

    /// <summary>Download and install new versions from GitHub by itself.</summary>
    [ObservableProperty] private bool _autoUpdate = true;
    [ObservableProperty] private bool _renameWindows = true;

    // Performance
    [ObservableProperty] private int _fpsCap; // 0 = no cap (Roblox's own default)
    [ObservableProperty] private bool _lowGraphics = true;

    /// <summary>Set Roblox's master volume to 0 before launching.</summary>
    [ObservableProperty] private bool _muteRoblox;
    [ObservableProperty] private bool _lowerPriority = true;
    [ObservableProperty] private bool _pauseOnHighCpu;
    [ObservableProperty] private int _cpuPauseThreshold = 85;
    [ObservableProperty] private bool _restartOnHighRam;
    [ObservableProperty] private double _ramLimitGb = 1.5;

    // Live view
    [ObservableProperty] private bool _hideWindows;
    [ObservableProperty] private string _windowLayout = "Off"; // Off, Fit (tile across the screen), Tiny
    [ObservableProperty] private int _captureFps = 10;

    /// <summary>Bumped when a default changes so old settings files can be updated once.</summary>
    public int SettingsVersion { get; set; } = 3;

    public List<SavedPlace> SavedPlaces { get; set; } = new();
    public List<SavedPlace> RecentPlaces { get; set; } = new();

    /// <summary>Roblox's own frame rate setting from before Winqz capped it, so it can be put back.</summary>
    public int? OriginalFrameCap { get; set; }

    /// <summary>Roblox's own volume from before Winqz muted it, so it can be put back.</summary>
    public string? OriginalVolume { get; set; }
}
