# Winqz Alt Manager

A Windows app for running several Roblox accounts at once — with a live view of every window, PC usage at a glance, and a launch queue that opens accounts one by one.

Built with C# / WPF on .NET 10.

## Features

- **Loading screen** — animated splash while Winqz starts; asks for your password here if you've set one.
- **Home** — usage strip (room left, CPU, memory, GPU, network), every running Roblox window as a live tile (click the picture to bring that window to the front), quick play for favourite games, the launch queue, recently closed windows with "Play again", and an activity log.
  - Each window shows **who is signed in and which game**, read from Roblox's own log files — even for windows opened by another alt manager.
  - The **"…" menu** on each window: show, hide, make tiny, fit all windows on screen, free up memory, low priority, copy join link / job ID, open game page, close, force close.
- **Play** — *Who's playing?* (click account cards), *Where to?* (favourites, recent games with icons, or paste a link / place ID / private server), and **More options**: an FPS cap just for this launch, **Same server** (the first account joins, everyone else joins its exact server), seconds between launches, window layout (Off / Fit / Tiny) and the normal FPS cap (no cap by default). `Ctrl+Enter` to play.
- **Browse** — roblox.com signed in as whichever account you pick, with quick links (profile, friends, inventory, trades, avatar, charts) and people/games search. Uses a private browser profile deleted when Winqz closes.
- **Accounts** — **Sign in with Roblox** (the real login page inside Winqz) or paste a cookie; a table with live presence (online / in game / offline), groups, notes, colour tags, main account, login checks, copy name / ID / job ID, browse as this account.
- **Monitor** — totals and a per-window table (CPU, memory, uptime, rejoins, disconnects).
- **Debug** — every log entry with filters and search, full error details, windows that crashed or disconnected, system info. Also written to daily log files (kept 14 days).
- **Settings** — launching, multi-Roblox, performance presets, live view (5–30 fps previews), security (password lock, encrypted backup files), app & data.
- Smooth hover and press animations throughout. Keyboard: `Ctrl+1`…`Ctrl+7` switch tabs.

## Build and run

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows 10/11.

```powershell
dotnet run --project src/Winqz
```

Or build a release folder:

```powershell
dotnet publish src/Winqz -c Release -o publish
```

## Updates

From v0.6.0, the downloaded `Winqz.exe` updates itself. It checks this repo's latest release when it opens and every 6 hours, downloads the new zip and only installs it if it matches GitHub's SHA-256 checksum and contains the expected version. The new version starts the next time Winqz opens, or right away with **Restart** in the top bar, which still asks before closing open Roblox windows. Turn off **Install updates automatically** in Settings → App & data to install updates yourself with **Check now**. Copies built from source don't update themselves.

## How it works

| Piece | How |
| --- | --- |
| Launching | Gets a one-time sign-in ticket from `auth.roblox.com` with the account's cookie, then starts the current standard Roblox build directly with it (or the exact server for Same server). The `roblox-player:` link is used only if that build is not installed, its version cannot be checked, or Bloxstrap handles the link. Windows open one at a time. |
| Finding windows | New Roblox processes are matched to the launch waiting for them, then checked against Roblox's log (`%LocalAppData%\Roblox\logs`): if the signed-in user is different, Winqz fixes the match and keeps waiting for the right window. |
| Multi-Roblox | Holds Roblox's `ROBLOX_singletonMutex` / `ROBLOX_singletonEvent` before any window opens. Start Winqz before Roblox. Closing Winqz also closes the open Roblox windows, so it warns you first. |
| Live view | `PrintWindow` with full-content rendering, shrunk to tile size, only while Home is open. Hidden windows are moved off-screen rather than minimized, because minimized windows stop drawing. |
| Memory | Private working set per window (the number Task Manager shows); bars are a share of your PC's RAM. "Free up memory" asks Windows to page out unused memory. |
| Disconnects | Spotted in the Roblox log (server changes are ignored, and Winqz waits 20 s for a rejoin); with auto-rejoin on, the window is closed and the account goes back to the front of the queue. |
| FPS cap | Roblox's own `FramerateCap` in `GlobalBasicSettings_13.xml` (your value is restored with no cap), plus `DFIntTaskSchedulerTargetFps` in `ClientAppSettings.json` (Roblox's version folder, and Bloxstrap's if installed); removed when set to no cap. |
| Lowest graphics | Sets `SavedQualityLevel` in `%LocalAppData%\Roblox\GlobalBasicSettings_13.xml`. |
| PC usage | `GetSystemTimes`, `GlobalMemoryStatusEx`, the "GPU Engine" performance counters and network interface stats. |

## Your data

Winqz saves to `%AppData%\Winqz` unless its own folder is set up for data. If `AccountData.json`, `AccountData.json.backup` or `WinqzSettings.json` is next to `Winqz.exe`, everything is saved there instead:

| Next to `Winqz.exe` | In `%AppData%\Winqz` |
| --- | --- |
| `AccountData.json` | `accounts.vault` |
| `AccountData.json.backup` (previous version, used if the main file is missing or unreadable) | none |
| `vault.key` | `vault.key` |
| `WinqzSettings.json` and `RecentGames.json` | `settings.json` |
| `log.txt` | `logs\` |

- **Starting fresh:** put a file named `WinqzSettings.json` containing `{}` next to `Winqz.exe` before opening it.
- **Moving existing accounts:** close Winqz, then copy `accounts.vault`, `vault.key` and `settings.json` next to `Winqz.exe` and rename them as above.

Never share a folder that holds these files. What they contain:

- `accounts.vault` — the whole account list (names, groups, notes, logins), encrypted:
  1. **AES-256-GCM** over the entire list (tamper-checked). The key is a random device key, or — with the password lock on — derived from your password with **PBKDF2-SHA256, 600,000 rounds**.
  2. Then **Windows DPAPI** for your Windows user, so a copied file can't be opened on another PC or account.
  3. Each login cookie inside is DPAPI-protected again on its own.
- `vault.key` — the random device key, itself DPAPI-protected (unused while a password lock is set).
- `settings.json` — settings, favourite and recent places (no secrets).
- `logs\` — daily app logs (no cookies).

Backup files (`.winqz`) are encrypted with their own password (AES-GCM, PBKDF2) so they can be moved to another PC.

**Sign in with Roblox** uses Roblox's own login page in a throw-away browser profile that is deleted afterwards. Your password goes only to Roblox; Winqz keeps just the login cookie Roblox returns.

A `.ROBLOSECURITY` cookie gives full access to an account. Never share it. If you forget your Winqz password, the accounts can't be recovered — the splash screen offers to reset them.

For testing, set `WINQZ_DATA_DIR` to use a different data folder.

## Known limits

- Disconnect detection matches the usual wording in Roblox's logs; unusual disconnect messages may be missed.
- Muting instances and Anti-AFK aren't built yet.
- If another alt manager is running, it may already hold the multi-Roblox lock. Winqz says so in Activity.
