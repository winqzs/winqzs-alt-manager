using CommunityToolkit.Mvvm.ComponentModel;
using Winqz.Models;
using Winqz.Services;

namespace Winqz.ViewModels;

public static class AccountStatus
{
    public const string Idle = "Idle";
    public const string Playing = "Playing";
    public const string Queued = "Queued";
    public const string Starting = "Starting";
    public const string LoginNeeded = "Login needed";
}

/// <summary>An account as shown in lists; edits write through to the saved model.</summary>
public sealed partial class AccountItem : ObservableObject
{
    public Account Model { get; }

    [ObservableProperty] private string _group;
    [ObservableProperty] private string _note;
    [ObservableProperty] private string? _avatarUrl;
    [ObservableProperty] private string _status = AccountStatus.Idle;
    [ObservableProperty] private string _statusDetail = "";
    [ObservableProperty] private bool _isPicked;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string? _color;
    [ObservableProperty] private bool _isMain;

    // Live presence from Roblox (refreshed every minute).
    [ObservableProperty] private int _presenceType = -1;
    [ObservableProperty] private string _presenceText = "Checking…";
    [ObservableProperty] private long? _presencePlaceId;
    [ObservableProperty] private string? _presenceJobId;
    [ObservableProperty] private string _checkedText = "not checked yet";

    public bool IsInGame => PresenceType == 2;
    public bool HasJob => !string.IsNullOrEmpty(PresenceJobId);
    public string JobShort => PresenceJobId is { Length: > 14 } j ? j[..8] + "…" + j[^4..] : PresenceJobId ?? "";
    public string Handle => "@" + Model.Username;

    partial void OnPresenceTypeChanged(int value) => OnPropertyChanged(nameof(IsInGame));
    partial void OnPresenceJobIdChanged(string? value)
    {
        OnPropertyChanged(nameof(HasJob));
        OnPropertyChanged(nameof(JobShort));
    }

    public void SetPresence(RobloxPresence? p)
    {
        if (p == null) { PresenceType = -1; PresenceText = Model.LoginValid ? "Unknown" : "Signed out"; return; }
        PresenceType = p.Type;
        PresencePlaceId = p.PlaceId;
        PresenceJobId = p.JobId;
        PresenceText = p.Type switch
        {
            2 => "In game" + (string.IsNullOrEmpty(p.Location) ? "" : " · " + p.Location),
            1 => "Online",
            3 => "In Studio",
            _ => "Offline",
        };
        Model.LastChecked = DateTimeOffset.Now;
        RefreshChecked();
    }

    public void RefreshChecked() => CheckedText = Model.LastChecked is { } t ? "checked " + Ago(t) : "not checked yet";

    /// <summary>Colour tags you can give an account (null = none).</summary>
    public static IReadOnlyList<string?> Palette { get; } = [null, "#3DDC84", "#7AA7FF", "#B69CFF", "#F472B6", "#F5A524", "#FF6B6B", "#EDEDED"];

    public AccountItem(Account model)
    {
        Model = model;
        _group = model.Group;
        _note = model.Note;
        _color = model.Color;
        _isMain = model.IsMain;
        _status = model.LoginValid ? AccountStatus.Idle : AccountStatus.LoginNeeded;
        RefreshChecked();
    }

    /// <summary>Ring drawn around the avatar; transparent when no colour is set.</summary>
    public System.Windows.Media.Brush RingBrush => string.IsNullOrEmpty(Color)
        ? System.Windows.Media.Brushes.Transparent
        : (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(Color)!;

    public bool HasColor => !string.IsNullOrEmpty(Color);

    partial void OnColorChanged(string? value)
    {
        Model.Color = value;
        OnPropertyChanged(nameof(RingBrush));
        OnPropertyChanged(nameof(HasColor));
        AppState.Current.SaveAccounts();
    }

    partial void OnIsMainChanged(bool value)
    {
        Model.IsMain = value;
        AppState.Current.SaveAccounts();
    }

    public string Username => Model.Username;
    public string DisplayName => Model.DisplayName;
    public long UserId => Model.UserId;
    public string Initials => Model.Username.Length >= 2 ? Model.Username[..2].ToUpperInvariant() : Model.Username.ToUpperInvariant();
    public string GroupOrDash => string.IsNullOrWhiteSpace(Group) ? "No group" : Group;
    public bool CanLaunch => Status is AccountStatus.Idle;
    public string LastLaunchedText => Model.LastLaunched is { } t ? Ago(t) : "never";

    partial void OnGroupChanged(string value)
    {
        Model.Group = value.Trim();
        OnPropertyChanged(nameof(GroupOrDash));
        AppState.Current.SaveAccounts();
    }

    partial void OnNoteChanged(string value)
    {
        Model.Note = value;
        AppState.Current.SaveAccounts();
    }

    /// <summary>Short status for account cards.</summary>
    public string CardStatus => Status switch
    {
        AccountStatus.Playing => "Already playing",
        AccountStatus.Queued => "In launch queue",
        AccountStatus.Starting => "Opening Roblox…",
        AccountStatus.LoginNeeded => "Login expired",
        _ => "Ready",
    };

    partial void OnStatusChanged(string value)
    {
        OnPropertyChanged(nameof(CanLaunch));
        OnPropertyChanged(nameof(CardStatus));
        if (value != AccountStatus.Idle) IsPicked = false;
    }

    public void RefreshLastLaunched() => OnPropertyChanged(nameof(LastLaunchedText));

    public static string Ago(DateTimeOffset t)
    {
        var d = DateTimeOffset.Now - t;
        if (d.TotalSeconds < 60) return "now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes}m ago";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours}h ago";
        return $"{(int)d.TotalDays}d ago";
    }
}
