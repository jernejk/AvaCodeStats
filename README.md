# AvaCodeStats

A Windows tray app that tracks AI coding subscriptions, shows whether you are burning them faster than an even pace, and keeps a history of usage, tokens and cost.

[29 December 2026 · Explore Resets and News, plan for an early reset and compare subscription fees](docs/changes/2026-12-29/README.md)

[Watch the new Windows features in 65 seconds (MP4)](docs/changes/2026-12-29/windows-features.mp4?raw=true)

<img src="docs/tour.gif" alt="Showcase: the tray ring, the popup, starred quotas, Burn, one quota in detail, Pace for Work / Personal / All, and the four looks" width="760">

*That is a short cut. The whole showcase (90 seconds, no sound) is below; the GitHub mobile app shows only the GIF. The usage in it is made up.*

https://github.com/user-attachments/assets/dfb476fc-02a5-49bb-9b48-9fe1f58508c7

- **Tray ring**: the arc is how much of the quota is used. The notch is where an even pace would be today. The arc past the notch is overburn (amber or red); a faint stretch before it is budget in hand. It follows the **tray profile** (Work by default) and shows the quota furthest over pace, unless you pick one.
- **Click** the ring for the summary popup: the tray profile's quotas at a glance, with a profile switch. **Double-click** for the dashboard, **right-click** for the menu.
- **Alerts**: a notification once per period when a quota passes the heads-up (75%) and critical (90%) levels, and when it goes far over pace. Set the levels in Settings.
- **Dashboard** (WPF, Fluent theme with Mica; light, dark or system; Default or Avanade brand):
  - **Limits**: every quota as a bar. The fill shows what's left, the hatching shows what's used, and the tick shows where the fill would end at an even pace. Click a quota to open its burn view; Back returns to the same place. The star beside a quota puts it in the Starred profile.
  - **Burn**: every quota in the profile at once, one subscription's quotas, or one quota. Several quotas show how many are over pace, each quota's share used over 24 hours to 90 days (up to the whole quota, 100%), what runs out before its reset, and a table of every quota with its pace and burn in the range (click a row for its detail). One quota shows pace cards, the cumulative burn against the even-pace line with a projection, the daily burn against the daily allowance, and a history of earlier periods.
  - **Pace**: the same choice of quotas, as how far each one is over (+) or under (−) an even pace over time: the share used minus the share of the period gone, from −100% to +100%. Over pace is shaded amber, deepening to red towards +100%, and under pace green. Between readings the line falls as time passes, and it starts again from 0 at each reset. It also shows the quotas furthest over and under pace, the average now and over the range, and a table with a bar either side of even pace.
  - **Weekly+** (on Burn and Pace) leaves out the 5-hour and daily windows, whose sawtooth hides the weekly and monthly trend; **All** shows them too.
  - **Cost / Tokens**: Claude Code, Codex, GitHub Copilot and Antigravity usage from their logs on this PC. It covers the past 24 hours, 7, 30 or 90 days, split by tool and model, plus cache savings and a breakdown by day. Cost is an API list-price estimate. Claude, Codex and Copilot have their own colours in the charts and other tools are a dashed grey, because a line chart can't keep a fourth colour apart from the other three.
  - **Resets** shows the local timeline, upcoming deadlines and recent changes in each limit. Choose 7, 30 or 90 days. Filter the log to early resets or weekly and longer limits. Select a row to open Burn.
  - **News** brings together public reset posts, applicable Codex forecasts, model launches and selected offers. Choose the sources here or in Settings. Both new pages also open from Limits and the tray menu.
  - **Settings** includes the theme, brand, tray profile and quota, alerts, subscriptions, polling interval and public sources.
  - **Keyboard** shortcuts include Tab to reach a quota, Enter to open it and Alt+Left to go back. Ctrl+1 through Ctrl+6 retain their existing pages, Ctrl+7 opens Resets and Ctrl+8 opens News. F5 refreshes public sources on News and usage elsewhere.
- **Profiles**: Starred, Work, Personal, or All. The dashboard and the tray each have their own (switch at the top of the dashboard, in the popup, or in the tray menu).
- **Starred** holds the quotas you want to follow, one by one, from any subscription: say, the weekly ones without their 5-hour windows. Star them on the Limits page or in a quota's burn view. The tray ring, the popup, Limits, Burn and Pace can show just those; Cost and Tokens then show the subscriptions they belong to.

## Screenshots

The usage in these is made up too.

| Limits: every quota, grouped by subscription | Tray popup |
|---|---|
| <img src="docs/screenshots/limits.png" alt="Limits page" width="620"> | <img src="docs/screenshots/popup.png" alt="Tray summary popup" width="250"> |

| Starred: only the quotas you follow | Starred in the tray popup |
|---|---|
| <img src="docs/screenshots/starred.png" alt="Limits page with the Starred profile" width="620"> | <img src="docs/screenshots/popup-starred.png" alt="Tray summary popup with the Starred profile" width="250"> |

| Burn: all quotas, or one subscription's | Burn: one quota against an even pace |
|---|---|
| <img src="docs/screenshots/burn.png" alt="Burn page, all quotas" width="440"> | <img src="docs/screenshots/burn-quota.png" alt="Burn page, one quota" width="440"> |
| **Pace**: over (+) or under (−) an even pace, over time | **Cost**: API-price estimate from local logs |
| <img src="docs/screenshots/pace.png" alt="Pace page, all quotas" width="440"> | <img src="docs/screenshots/cost.png" alt="Cost page" width="440"> |
| **Tokens** | **Settings** |
| <img src="docs/screenshots/tokens.png" alt="Tokens page" width="440"> | <img src="docs/screenshots/settings.png" alt="Settings page" width="440"> |

Click a subscription's header to fold it to its most pressing quota (worst pace, then least left, then soonest reset), as Antigravity is in the popup above.

## What it reads

| Provider | Limits | Tokens / cost |
|---|---|---|
| GitHub Copilot | `api.github.com/copilot_internal/user`, the endpoint the Copilot extensions use for their own quota display. The token comes from the GitHub CLI (`gh auth token --user <login>`), so every `gh` account can be tracked. | `~/.copilot/session-state/*/events.jsonl`: every model call and context compaction of the Copilot CLI, the Copilot app and tools built on them. The logs don't name the GitHub account, so they count under the account the Copilot app on this PC is signed in with (or `copilotLogsAccount`). |
| Claude (Claude Code) | `api.anthropic.com/api/oauth/usage`, the endpoint behind Claude Code's `/usage`, using the sign-in Claude Code keeps in `~/.claude/.credentials.json`. It's read-only: the app never refreshes the token, so Claude Code's own login is untouched. | `~/.claude/projects/**/*.jsonl` |
| Codex | `chatgpt.com/backend-api/wham/usage` (Codex's own usage endpoint) with the ChatGPT sign-in Codex keeps in `~/.codex/auth.json`, read-only; falls back to the rate-limit windows in its session logs | `~/.codex/sessions`, `~/.codex/archived_sessions` |
| Antigravity | The Antigravity CLI: `agy -p "/quota" --output-format json` (answers without starting an agent turn or spending quota). Weekly and 5-hour limits per model group (Gemini, Claude & GPT, Gemini Argon). Read at most every 10 minutes. | Its conversation databases (`conversations/*.db`, SQLite), kept by the agy CLI in `~/.gemini/antigravity-cli` and by T3 Code's Antigravity sessions in `~/.t3/userdata/providers/antigravity/*/antigravity-acp`. Each model call's tokens are in the metadata of the step it produced. A database is read again only after it changes. They count under the first Antigravity subscription. |
| Grok Bot | The weekly-usage cache the Grok Bot desktop app keeps in `%APPDATA%\Grok Bot\sand-client-persistence` (plain JSON; no credentials touched). As fresh as the app's last refresh, so open Grok Bot now and then. | – (no local token log) |

For a Copilot Business or Enterprise seat that reports organization-pooled AI credits, Limits and the tray popup show **Org pool - no personal cap shown**. The account has no fabricated personal balance or percentage and does not drive pace, predictions or alerts. If GitHub reports an individual cap, the regular quota applies instead. The organization’s balance and billed usage are not available from that pooled response.

Snapshots are stored in SQLite every 5 minutes: changes always, unchanged readings at most hourly. Log files are read incrementally (conversation databases when they change) and their token events are copied into the database, so history survives the tools cleaning up their own logs.

Data lives in `%LOCALAPPDATA%\AvaCodeStats` (`settings.json`, `usage.db` and the optional `public-news.json` cache). Set `AVACODESTATS_DATA` to use another folder.

**Resets** works offline from the existing SQLite history. **News → Public sources** has three independent switches, all off by default. Announcements use public posts indexed by tokenusage.dev, forecasts use two Codex trackers and lab news uses official OpenAI and Claude releases and selected dated offers. The dashboard makes anonymous requests for enabled providers. The [source list and privacy details](docs/changes/2026-12-29/README.md#sources-and-privacy) cover caching, expiry, eligibility and offline use.

Enter optional monthly USD fees under **Subscriptions** to compare estimated local API value with prorated fees. **Who does the work** on Limits uses the same 30-day report as Cost. Select **See Cost** to inspect the calculation.

## Settings

Most settings are in the dashboard's **Settings** page. Everything is also in `settings.json` (Settings > Open settings file, then Reload settings), including model prices. If the file has a mistake in it, reloading changes nothing and says which line to look at; before the app saves over such a file, it keeps a copy as `settings.json.broken`.

```jsonc
{
  "pollMinutes": 5,
  "activeProfile": "work",              // dashboard: starred | work | personal | unified
  "trayProfile": "work",                // tray ring and popup
  "themeMode": "system",                // system | light | dark
  "brand": "default",                   // default | avanade
  "warnAtPercent": 75,                  // 0 = off
  "criticalAtPercent": 90,
  "codexLiveUsage": true,
  "resetAnnouncements": false,
  "resetForecasts": false,
  "labNews": false,
  "copilotLogsAccount": "jk-avanade",   // Copilot logs on this PC count under this login; default: the Copilot app's account
  "subscriptions": [
    { "provider": "github-copilot", "account": "jk-avanade", "profile": "work" },
    { "provider": "github-copilot", "account": "jernejk",    "profile": "personal" },
    { "provider": "claude-code",    "account": "default",    "profile": "personal" },   // "path": other Claude home
    { "provider": "codex",          "account": "default",    "profile": "personal" }    // "path": other CODEX_HOME
  ],
  "starred": [ "codex:default:primary_10080", "claude-code:default:weekly_all" ],   // or use the stars on the Limits page
  "trayKeys": { "work": "github-copilot:jk-avanade:chat" },   // or pick from the tray menu
  "pricing": [                                              // USD per million tokens; longest prefix wins
    { "model": "grok-4.7", "input": 2, "output": 6, "cacheRead": 0.5 }
  ],
  "onPaceDays": 0.5,     // within ±0.5 days of allowance = on pace
  "farOverDays": 2.0,    // more than 2 days of allowance over = red + notification
  "notifyWhenFarOverPace": true
}
```

Claude, OpenAI GPT-6 and Google Gemini 4 list prices are built in, including GPT-6's long-context rate (2× input and 1.5× output for a call over 272K input tokens). Add other models, or replace these prices, under `pricing`; versions match with dots or dashes (`claude-opus-5.5` is `claude-opus-5-5`).

Pace is measured in **days of allowance**: one day of allowance is the quota divided by the days in the period. "4.6 days over pace" means you have used what an even pace would only reach 4.6 days from now.

## Adding a subscription type

Newly installed local tools (Claude Code, Codex, Antigravity CLI, Grok Bot) are added to the Personal profile on startup; move or switch them off in Settings.

Implement `IUsageProvider` in `src/AvaCodeStats.Core/Providers/<Name>/`. It returns `UsageSnapshot`s (used, entitlement, period) and can write `TokenEvent`s to the `TokenStore`. Then register it in `ProviderFactory`. Everything else (pace, history, tray, dashboard, profiles) is provider-agnostic.

## Build, run, install

```powershell
dotnet test
dotnet run --project src/AvaCodeStats -- --open limits   # also: burn | pace | cost | tokens | settings | resets | news
./scripts/install.ps1                                    # publishes to %LOCALAPPDATA%\Programs\AvaCodeStats and starts it
dotnet run --project src/AvaCodeStats -- --screenshots artifacts/shots   # pictures of every page and the popup, from your usage
./scripts/showcase.ps1                                                   # remakes the pictures and the video above (needs uv)
```

`--screenshots` renders every page and the popup from your recorded data, off screen, and exits, with Burn and Pace on Weekly+. Account logins show as `work-account` / `personal-account`, nothing is polled and settings are not saved, so it can run next to the tray instance.

The pictures and the video above don't use your data: `showcase.ps1` makes up two months of usage (`demo-data.py`), takes the pictures and films the app on it (`--tour`, which refuses anything else), and cuts the film (`make-video.py`, whose scenes read like a script).

The player under the GIF plays a copy of `docs/tour.mp4` uploaded with the GitHub CLI. After a remake, upload a copy under 10 MB with `gh pr edit <number> --attach showcase.mp4` (`gh pr create`, `gh pr comment` and the `gh issue` commands take `--attach` too), and put the address it adds to the pull request on a line of its own under the GIF. GitHub turns that line into the player.

Then use **Start with Windows** in the tray menu.

The UI is WPF with the .NET Fluent theme; the Avanade brand uses tokens from the Avanade design system. Requires the .NET 10 desktop runtime, and the GitHub CLI for Copilot.
