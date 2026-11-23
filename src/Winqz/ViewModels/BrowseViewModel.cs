using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Services;

namespace Winqz.ViewModels;

/// <summary>Browse tab: roblox.com signed in as the chosen account. The view owns the browser control.</summary>
public sealed partial class BrowseViewModel : ObservableObject
{
    public AppState App { get; }

    [ObservableProperty] private AccountItem? _selected;
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string _searchMode = "People";
    [ObservableProperty] private bool _isPickerOpen;
    [ObservableProperty] private string _status = "";

    /// <summary>Last page shown, so coming back to the tab resumes where you were.</summary>
    public string CurrentUrl { get; set; } = "https://www.roblox.com/home";

    // The view listens to these and drives the browser.
    public event Action<string>? NavigateRequested;
    public event Action? BackRequested;
    public event Action? ForwardRequested;
    public event Action? ReloadRequested;
    public event Action<AccountItem>? AccountChanged;

    public BrowseViewModel(AppState app)
    {
        App = app;
        _selected = app.Accounts.FirstOrDefault(a => a.Model.LoginValid) ?? app.Accounts.FirstOrDefault();
    }

    public void Open(AccountItem account, string? url)
    {
        if (url != null) CurrentUrl = url;
        Selected = account;
    }

    partial void OnSelectedChanged(AccountItem? value)
    {
        IsPickerOpen = false;
        if (value != null) AccountChanged?.Invoke(value);
    }

    /// <summary>The selected account's login cookie, or null if it can't be read.</summary>
    public string? CookieFor(AccountItem a)
    {
        try { return Storage.Unprotect(a.Model.ProtectedCookie); }
        catch { return null; }
    }

    private void Go(string url) { CurrentUrl = url; NavigateRequested?.Invoke(url); }

    [RelayCommand] private void TogglePicker() => IsPickerOpen = !IsPickerOpen;
    [RelayCommand] private void Pick(AccountItem a) => Selected = a;
    [RelayCommand] private void Back() => BackRequested?.Invoke();
    [RelayCommand] private void Forward() => ForwardRequested?.Invoke();
    [RelayCommand] private void Reload() => ReloadRequested?.Invoke();

    [RelayCommand]
    private void QuickLink(string where) => Go(where switch
    {
        "Profile" when Selected != null => $"https://www.roblox.com/users/{Selected.UserId}/profile",
        "Friends" => "https://www.roblox.com/users/friends",
        "Trade" => "https://www.roblox.com/trades",
        "Inventory" when Selected != null => $"https://www.roblox.com/users/{Selected.UserId}/inventory",
        "Messages" => "https://www.roblox.com/my/messages",
        "Avatar" => "https://www.roblox.com/my/avatar",
        "Settings" => "https://www.roblox.com/my/account",
        "Charts" => "https://www.roblox.com/charts",
        _ => "https://www.roblox.com/home",
    });

    [RelayCommand]
    private void Search()
    {
        var q = Uri.EscapeDataString(SearchText.Trim());
        if (q.Length == 0) return;
        Go(SearchMode == "Games"
            ? $"https://www.roblox.com/discover/?Keyword={q}"
            : $"https://www.roblox.com/search/users?keyword={q}");
    }
}
