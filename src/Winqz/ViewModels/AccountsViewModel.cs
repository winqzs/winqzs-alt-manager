using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Services;
using Winqz.Views;

namespace Winqz.ViewModels;

public sealed partial class AccountsViewModel : ObservableObject
{
    private readonly Action<string> _navigate;
    public AppState App { get; }
    public ListCollectionView View { get; }

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private string _statusFilter = "All";
    [ObservableProperty] private AccountItem? _selected;
    [ObservableProperty] private bool _isChecking;
    [ObservableProperty] private string _countText = "";
    [ObservableProperty] private string _groupFilter = "";
    [ObservableProperty] private int _needsSignIn;

    /// <summary>Chips for each group, with a colour dot and how many accounts are in it.</summary>
    public System.Collections.ObjectModel.ObservableCollection<GroupChip> Groups { get; } = new();

    private static readonly string[] GroupColors = ["#D9F99D", "#7AA7FF", "#3DDC84", "#F5A524", "#B69CFF", "#F472B6", "#5EEAD4", "#FF6B6B"];

    public void RefreshGroups()
    {
        Groups.Clear();
        Groups.Add(new GroupChip("", "All", App.Accounts.Count, null, GroupFilter == ""));
        var i = 0;
        foreach (var g in App.Accounts.Where(a => !string.IsNullOrWhiteSpace(a.Group)).GroupBy(a => a.Group.Trim()).OrderBy(g => g.Key))
        {
            var color = GroupColors[i++ % GroupColors.Length];
            Groups.Add(new GroupChip(g.Key, g.Key, g.Count(), color, GroupFilter == g.Key));
        }
    }

    partial void OnGroupFilterChanged(string value)
    {
        View.Refresh();
        RefreshGroups();
    }

    [RelayCommand] private void PickGroup(GroupChip chip) => GroupFilter = chip.Key;

    public AccountsViewModel(AppState app, Action<string> navigate)
    {
        App = app;
        _navigate = navigate;
        View = new ListCollectionView(app.Accounts) { Filter = Matches };
        View.LiveFilteringProperties.Add(nameof(AccountItem.Status));
        View.IsLiveFiltering = true;
        app.Accounts.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null) foreach (AccountItem a in e.NewItems) a.PropertyChanged += OnAccountChanged;
            UpdateCount();
        };
        foreach (var a in app.Accounts) a.PropertyChanged += OnAccountChanged;
        UpdateCount();
        Selected = app.Accounts.FirstOrDefault();
    }

    private void OnAccountChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AccountItem.Group)) RefreshGroups();
    }

    private void UpdateCount()
    {
        NeedsSignIn = App.Accounts.Count(a => !a.Model.LoginValid);
        CountText = $"{App.Accounts.Count} total";
        RefreshGroups();
    }

    private bool Matches(object o)
    {
        if (o is not AccountItem a) return false;
        if (StatusFilter != "All" && a.Status != StatusFilter) return false;
        if (GroupFilter != "" && a.Group.Trim() != GroupFilter) return false;
        return string.IsNullOrWhiteSpace(Filter)
               || a.Username.Contains(Filter, StringComparison.OrdinalIgnoreCase)
               || a.DisplayName.Contains(Filter, StringComparison.OrdinalIgnoreCase)
               || a.Group.Contains(Filter, StringComparison.OrdinalIgnoreCase)
               || a.Note.Contains(Filter, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnSelectedChanged(AccountItem? oldValue, AccountItem? newValue)
    {
        if (oldValue != null) oldValue.IsSelected = false;
        if (newValue != null) newValue.IsSelected = true;
    }

    partial void OnFilterChanged(string value) => View.Refresh();
    partial void OnStatusFilterChanged(string value) => View.Refresh();

    [RelayCommand] private void Select(AccountItem a) => Selected = a;

    public IReadOnlyList<string?> Palette => AccountItem.Palette;

    [RelayCommand]
    private void SetColor(string? color)
    {
        if (Selected != null) Selected.Color = string.IsNullOrEmpty(color) ? null : color;
    }

    /// <summary>Opens the real Roblox login page; falls back to pasting a cookie if asked.</summary>
    [RelayCommand]
    private void Add()
    {
        var login = new LoginWindow { Owner = Application.Current.MainWindow };
        var ok = login.ShowDialog() == true;
        if (!ok && login.WantsCookie)
        {
            PasteCookie();
            return;
        }
        if (ok)
        {
            Selected = App.Accounts.LastOrDefault();
            UpdateCount();
        }
    }

    [RelayCommand]
    private void PasteCookie()
    {
        var dlg = new AddAccountWindow { Owner = Application.Current.MainWindow };
        if (dlg.ShowDialog() == true)
        {
            Selected = App.Accounts.LastOrDefault();
            UpdateCount();
        }
    }

    [RelayCommand]
    private void Remove(AccountItem? a)
    {
        if (a == null) return;
        var ok = MessageBox.Show(Application.Current.MainWindow!,
            $"Remove {a.Username}? Its saved login is deleted from this PC.", "Remove account",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (ok != MessageBoxResult.OK) return;
        App.RemoveAccount(a);
        Selected = App.Accounts.FirstOrDefault();
        UpdateCount();
    }

    [RelayCommand]
    private async Task CheckAll()
    {
        IsChecking = true;
        try { await App.CheckAllLoginsAsync(); }
        finally { IsChecking = false; UpdateCount(); }
    }

    [RelayCommand]
    private async Task CheckOne(AccountItem? a)
    {
        if (a == null) return;
        IsChecking = true;
        try { await App.CheckLoginAsync(a); }
        finally { IsChecking = false; UpdateCount(); }
    }

    [RelayCommand]
    private void Launch(AccountItem? a)
    {
        if (a == null) return;
        foreach (var x in App.Accounts) x.IsPicked = x == a && x.CanLaunch;
        _navigate(Pages.Launch);
    }

    [RelayCommand]
    private void Watch(AccountItem? a)
    {
        var inst = App.Tracker.Running.FirstOrDefault(r => r.Account == a);
        if (inst != null) WindowCapture.BringToFront(inst.Hwnd);
    }

    [RelayCommand]
    private void Relogin()
    {
        Add();
    }

    [ObservableProperty] private string _detailTab = "Overview";

    /// <summary>Row play button: send this account to the last game played, or open Play if there is none.</summary>
    [RelayCommand]
    private async Task QuickPlay(AccountItem? a)
    {
        if (a == null || !a.CanLaunch) return;
        var last = App.Settings.RecentPlaces.FirstOrDefault();
        if (last == null) { Launch(a); return; }
        var target = await App.ResolveTargetAsync(last.Input);
        if (target == null) { Launch(a); return; }
        App.Queue.Enqueue(a, target);
        App.Notify($"Launching {a.Username}", target.Label, ToastKind.Success);
    }

    [RelayCommand] private void CopyName(AccountItem? a) => Copy(a?.Username, "Username copied");
    [RelayCommand] private void CopyId(AccountItem? a) => Copy(a?.UserId.ToString(), "User ID copied");
    [RelayCommand] private void CopyJob(AccountItem? a) => Copy(a?.PresenceJobId, "Server (job) ID copied");

    private void Copy(string? text, string toast)
    {
        if (string.IsNullOrEmpty(text)) return;
        Clipboard.SetText(text);
        App.Notify(toast, text, ToastKind.Success);
    }

    [RelayCommand]
    private void OpenGamePage(AccountItem? a)
    {
        if (a?.PresencePlaceId is not { } id) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"https://www.roblox.com/games/{id}") { UseShellExecute = true });
    }

    [RelayCommand]
    private void BrowseAs(AccountItem? a)
    {
        if (a != null) (Application.Current.MainWindow?.DataContext as MainViewModel)?.BrowseAs(a);
    }

    [RelayCommand]
    private async Task RefreshPresence() => await App.RefreshPresenceAsync();

    /// <summary>Copies the raw login cookie after a clear warning — it gives full access to the account.</summary>
    [RelayCommand]
    private void CopyCookie(AccountItem? a)
    {
        if (a == null) return;
        var ok = MessageBox.Show(Application.Current.MainWindow!,
            $"Copy {a.Username}'s login cookie?\n\nAnyone who gets it can use this account without the password. Only paste it somewhere you trust, and never send it to anyone.",
            "Copy login cookie", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (ok != MessageBoxResult.OK) return;
        try
        {
            Clipboard.SetText(Storage.Unprotect(a.Model.ProtectedCookie));
            App.Notify("Cookie copied", "Clear your clipboard when you're done.", ToastKind.Success);
        }
        catch (Exception ex) { App.LogError("Couldn't read the saved login", ex); }
    }
}
