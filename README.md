# Winqz Alt Manager

A Windows app for running several Roblox accounts at once — with a live view of every window, PC usage at a glance, and a launch queue that opens accounts one by one.

Built with C# / WPF on .NET 10.

## Features

- **Home** — every running Roblox window as a live tile, PC usage (CPU, RAM, GPU, network), the launch queue with a countdown to the next account, recently closed windows with one-click relaunch, and an activity log.
- **Launch** — pick accounts, paste a game link / place ID / private server link, set the wait between accounts, and see the launch timeline before you start.
- **Live** — watch any window large (or all of them in a grid) without having Roblox on your desktop. Show/hide the real window, screenshot, rejoin or close it.
- **Accounts** — add accounts by cookie, group and note them, check which logins have expired.
- **Settings** — wait between launches (+ randomize), max windows at once, auto-rejoin after crashes, multi-Roblox, FPS cap, lowest graphics, process priority, pause launching on high CPU, restart windows that use too much RAM, hide Roblox windows, preview refresh rate.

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

- `accounts.json` — usernames, groups, notes, and each login cookie **encrypted with Windows DPAPI** for your Windows user. It can't be decrypted on another PC or by another Windows user.
- `settings.json` — your settings and saved places.

A `.ROBLOSECURITY` cookie gives full access to an account. Never share it or your `accounts.json`.

## Known limits

- Auto-rejoin reacts to Roblox **closing** with an error. A "disconnected" dialog inside a still-open window isn't detected yet.
- Muting instances isn't built yet.
- If another alt manager is running, it may already hold the multi-Roblox lock. Winqz says so in Activity.
