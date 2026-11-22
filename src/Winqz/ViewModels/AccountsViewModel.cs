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

    public AccountsViewModel(AppState app, Action<string> navigate)
    {
        App = app;
        _navigate = navigate;
        View = new ListCollectionView(app.Accounts) { Filter = Matches };
        View.LiveFilteringProperties.Add(nameof(AccountItem.Status));
        View.IsLiveFiltering = true;
        app.Accounts.CollectionChanged += (_, _) => UpdateCount();
        UpdateCount();
        Selected = app.Accounts.FirstOrDefault();
    }

    private void UpdateCount()
    {
        var bad = App.Accounts.Count(a => !a.Model.LoginValid);
        CountText = $"{App.Accounts.Count} saved" + (bad > 0 ? $" · {bad} need a new login" : "") + " · logins encrypted on this PC";
    }

    private bool Matches(object o)
    {
        if (o is not AccountItem a) return false;
        if (StatusFilter != "All" && a.Status != StatusFilter) return false;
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
        if (inst != null) (Application.Current.MainWindow?.DataContext as MainViewModel)?.OpenInLive(inst);
    }

    [RelayCommand]
    private void Relogin()
    {
        Add();
    }
}
