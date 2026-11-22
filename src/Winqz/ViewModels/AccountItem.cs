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

    public AccountItem(Account model)
    {
        Model = model;
        _group = model.Group;
        _note = model.Note;
        _status = model.LoginValid ? AccountStatus.Idle : AccountStatus.LoginNeeded;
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

    partial void OnStatusChanged(string value)
    {
        OnPropertyChanged(nameof(CanLaunch));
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
