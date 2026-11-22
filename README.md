# Winqz Alt Manager

A Windows app for running several Roblox accounts at once — with a live view of every window, PC usage at a glance, and a launch queue that opens accounts one by one.

Built with C# / WPF on .NET 10.

## Features

- **Loading screen** — animated splash while Winqz starts; asks for your password here if you've set one.
- **Home** — live usage cards with graphs (CPU, memory, GPU, network, Roblox windows), every running window as a live tile, the launch queue with a countdown, recently closed windows with "Play again", and an activity log. Pop-up toasts for important events.
- **Play** — *Who's playing?* (click account cards to pick them), *Where to?* (favourites, recent games with icons, or paste a link / place ID / private server), *Ready?* (lowest graphics, hide windows, random wait, auto-rejoin, wait slider, FPS cap, launch order). `Ctrl+Enter` to play.
- **Live** — watch any window large (or all of them in a grid) without having Roblox on your desktop. Show/hide the real window, screenshot, rejoin or close it.
- **Accounts** — **Sign in with Roblox** (the real roblox.com login page opens inside Winqz) or paste a cookie; groups, notes, login checks.
- **Settings** — launching, multi-Roblox, performance, live view, **security (password lock)**, app & data.
- Keyboard: `Ctrl+1`…`Ctrl+5` switch tabs.

## Build and run

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows 10/11.

```powershell
dotnet run --project src/Winqz
```

Or build a release folder:

```powershell
dotnet publish src/Winqz -c Release -o publish
```

## How it works

| Piece | How |
| --- | --- |
| Launching | Gets a one-time sign-in ticket from `auth.roblox.com` with the account's cookie, then opens a `roblox-player:` link for the chosen place. |
| Multi-Roblox | Holds Roblox's `ROBLOX_singletonMutex` / `ROBLOX_singletonEvent` before any window opens. Start Winqz before Roblox. |
| Live view | `PrintWindow` with full-content rendering, a few times per second, only while Home or Live is open. Hidden windows are moved off-screen rather than minimized, because minimized windows stop drawing. |
| FPS cap | `DFIntTaskSchedulerTargetFps` in `ClientAppSettings.json` (Roblox's version folder, and Bloxstrap's if installed). |
| Lowest graphics | Sets `SavedQualityLevel` in `%LocalAppData%\Roblox\GlobalBasicSettings_13.xml`. |
| PC usage | `GetSystemTimes`, `GlobalMemoryStatusEx`, the "GPU Engine" performance counters and network interface stats. |

## Your data

Everything lives in `%AppData%\Winqz`:

- `accounts.vault` — the whole account list (names, groups, notes, logins), encrypted:
  1. **AES-256-GCM** over the entire list (tamper-checked). The key is a random device key, or — with the password lock on — derived from your password with **PBKDF2-SHA256, 600,000 rounds**.
  2. Then **Windows DPAPI** for your Windows user, so a copied file can't be opened on another PC or account.
  3. Each login cookie inside is DPAPI-protected again on its own.
- `vault.key` — the random device key, itself DPAPI-protected (unused while a password lock is set).
- `settings.json` — settings, favourite and recent places (no secrets).

**Sign in with Roblox** uses Roblox's own login page in a throw-away browser profile that is deleted afterwards. Your password goes only to Roblox; Winqz keeps just the login cookie Roblox returns.

A `.ROBLOSECURITY` cookie gives full access to an account. Never share it. If you forget your Winqz password, the accounts can't be recovered — the splash screen offers to reset them.

For testing, set `WINQZ_DATA_DIR` to use a different data folder.

## Known limits

- Auto-rejoin reacts to Roblox **closing** with an error. A "disconnected" dialog inside a still-open window isn't detected yet.
- Muting instances isn't built yet.
- If another alt manager is running, it may already hold the multi-Roblox lock. Winqz says so in Activity.
