# 29 December 2026 · Windows

[Watch the Windows walkthrough (MP4, 1 min 5 sec)](windows-features.mp4?raw=true)

The captioned video uses sample data in light and dark mode. Follow a Codex run from a five-hour limit to a possible early reset, then compare the estimated cost of the work across plans.

| Time | What to look for |
| --- | --- |
| 0:04 | Filter the local **Resets** timeline to find a week that ended two days early. |
| 0:14 | In **News**, compare a matching public post with a manual grant and a grouped model launch. |
| 0:24 | Compare the scheduled and conditional rates in **Limits**. At 0:30 the reserve slider changes. |
| 0:36 | In **Burn**, open one quota and see what happens when the trackers disagree. |
| 0:49 | Inspect uncached tokens, subscription leverage and the estimated savings from cache reads. |

## When did my limits reset?

Open **Resets** with Ctrl+7, the shortcut above the bars in **Limits**, or the tray menu. It works with every public source switched off. Choose the past 7, 30 or 90 days and switch profiles to compare the limits you follow. **Coming up** includes short windows. Choose any limit or log entry to inspect its Burn chart and press Alt+Left to return.

In **Usage by window**, wider blocks lasted longer. The fill shows the last usage reading for the window. An amber mark shows an early reset. Gaps have no recorded window. The screen reader description and tooltip include dates and percentages. Use **Weekly+** or **Early only** to narrow the log without changing the totals above it.

- **Resets recorded** counts individual limits. Two limits resetting at the same time count separately. A reset time comes from the window boundary or the first reading after a change. A sleeping PC may miss changes.
- **Returned early** shows the largest total drop for any one weekly or longer limit over the selected period. For example, a fall from 65% used to 5% used returns 60 percentage points. Multiple resets can total more than one allowance.
- **Average left at reset** uses scheduled weekly and longer windows with a closing reading within 12 hours of the deadline or the last 5% of the window, whichever is longer.

The log compares readings for the same account and limit. It ignores idle rollovers, incompatible plans, backward jumps, missing periods and short-lived corrections. A fall of more than ten percentage points with the same deadline needs a follow-up reading. A Codex or Grok Bot window that advances to zero while offline needs a later reading with usage. The dashboard derives this view on demand without writing reset events or editing history.

## What did the provider announce?

Open **News** with Ctrl+8, the other shortcut in **Limits**, or the tray menu. Enable **Reset announcements** to read recent Codex and Antigravity posts. A matching automatic announcement can appear alongside an independently observed early reset within three hours before or six hours after that reset. This is a timing match. The app cannot tell whether someone spent a credit. Manual grants and unclassified posts never confirm an automatic reset. Select a story to open its source.

**Check now** or F5 on News checks public sources independently of account collection, at most once per minute. Unavailable sources are identified and unexpired items remain visible offline. Hover over the check status for the last successful check per source.

## Can I start a heavy run?

In **News → Public sources**, turn on the Codex comparison and leave live Codex readings enabled. **News**, **Limits** and **Burn** show a second budget when there is a dated automatic reset announcement that could apply to your current week. The link opens the original post. The time and UTC offset use your local clock.

Suppose you have 91% left and your scheduled reset is 164 hours away. An announcement points to a deadline in 28 hours.

| Weekly budget | Rate | Spending over 28 hours |
| --- | ---: | ---: |
| Scheduled | 0.55%/h | 15.5 points |
| If the reset arrives early | 3.25%/h | 91 points |

The second pace is 5.86 times as fast. Expand **Plan for a miss** and use the slider or arrow keys. At the left edge you keep 75.5 points for the remaining 136 hours, about 13.3% per day. At the right edge you would have nothing left if the account misses the reset. A shorter limit can stop work first. Its percentage refers to its own allowance.

Both pace distances start at the real opening of the week. Positive time means you have spent more than an even pace. The observed rate waits for a live reading at least 3% into the real window, just over five hours in a week. The example above is only four hours in. Leaving the app open without another reading cannot satisfy this rule.

The score rates the announcement's wording. [OpenAI describes who can receive resets and how the schedule can change](https://help.openai.com/en/articles/20001498-how-resets-work-in-codex). Mirrors of the same post count once. When reports conflict, use the scheduled budget. Expired announcements, manual grants, unknown kinds, already observed resets, spent weeks, missing live confirmation and readings over an hour old cannot produce a plan. The comparison cannot write a reset, redeem anything or change measured usage, the tray or alerts.

## What else changed?

- Open **Burn** from the rail or with Ctrl+2 to see all quotas in the profile. **Weekly+** still applies if you chose it. Open a specific row to inspect that quota and use Alt+Left to go back. The dashboard shows static loading and completion messages.
- **From the labs** in Limits groups major launches and links to the source. The first successful check for each lab is quiet. A later launch can get a small **New** label. News has no sound, pop-up, motion or tray alert. A temporary increase is descriptive. The app displays the percentage the provider reports.
- **Tokens** counts all processed tokens. The smaller uncached total includes fresh input, cache writes and output. Cached reads complete the total. The ring's centre gives the cache hit rate among inputs. The adjacent amounts and shares are available as text.
- **Cost** applies the same three categories to priced calls. **Without cache hits** charges reads at the input price while retaining the other charges, including fast and long-context rates. The difference is the estimated cache saving. Unpriced models are identified separately.
- Enter a monthly price in USD for each paid plan in Settings, or set its `monthlyUsd` in the settings file. Leave it blank to exclude a plan. **Who does the work → See Cost** opens the matching 30-day estimate. Each fee is monthly price × selected days ÷ 30.44. Combined leverage divides the sum of priced local usage on selected paid plans by the sum of their fees, including fees for plans without logs. A 24-hour view counts one day. Other machines and cloud activity may be missing. This is an API list-price estimate.
- **Grok Bot** shows the weekly total. The existing local reading has no supported source breakdown. Check Grok Bot itself for that detail. The app does not infer a split from other tools. [Grok documents the shared weekly pool](https://docs.x.ai/x-subscription/pricing).
- The Antigravity scanner reads closed conversation databases without creating SQLite sidecars. When both live sidecars are present, it reads the database and its write-ahead log together. A partial pair is retried on a later scan.

## Sources and privacy

All three switches in **News** and **Settings** start off. **Pause news for 1 hour** hides public posts, lab stories and the comparison and pauses public requests. Resume at any time. These controls leave ordinary usage collection, local history and alerts alone. News is limited to enabled providers and filtered on screen by profile.

| Public source | What is used | Cadence and limits |
| --- | --- | --- |
| [Codex](https://tokenusage.dev/api/resets) and [Antigravity](https://tokenusage.dev/api/antigravity-resets) via tokenusage.dev | Public post ID, HTTPS link, timestamp and type. A correction replaces the previous classification. | Every 15 minutes while enabled, up to 256 KiB each. Up to 200 posts under 90 days old are cached. |
| [Codex Reset forecast](https://codex-reset.com/api/forecast) and [Codex Resets status](https://codex-resets.com/api/v1/status) | A dated commitment or scheduled regular reset from the expected author, with a matching post ID and HTTPS link | Every 15 minutes while enabled, up to 256 KiB each. A signal can survive an outage for at most 45 minutes from the source timestamp. The deadline must be within 72 hours of the post. |
| [OpenAI news RSS](https://openai.com/news/rss.xml) and [Claude release notes](https://platform.claude.com/docs/en/release-notes/overview.md) | Selected launch titles and a small list of exceptional features. Routine product changes, benchmarks and permanent efficiency claims are excluded. | Every 6 hours per lab, with failed requests retried after 15 minutes. Up to 2 MiB each. Models stay for 14 days, features for 7. |
| [Claude holiday offer](https://support.claude.com/en/articles/19096155-holiday-2026-usage-promotion) and [Grok Bot offer](https://x.com/bot/status/2135511441415491678) | Dated notices from the [RingBar reference](https://github.com/jernejk/duo-ringbar/pull/8). Check eligibility at the source. | Bundled links only. Claude ends at 00:00 UTC on 4 January 2027. The Grok post specifies a date only, so the notice disappears at 00:00 UTC on 5 January. |

Public requests use a separate client with fixed HTTPS addresses, no redirects, cookies, sign-in or account parameters, and a 12-second timeout. Sites see standard network information including your IP. Following a link opens your default browser. Public headlines, dates, links, last checks and deduplication data are kept in `public-news.json` in the app data folder. The cache has a 256 KiB limit. No provider credentials, usage readings, monthly fees or account names are sent to the feeds or saved in this cache. No public post is evidence that an account reset occurred.

## Reproduce the Windows demo

Run these commands from the repository root with the .NET 10 SDK on Windows.

```powershell
dotnet build AvaCodeStats.slnx -c Release
dotnet test AvaCodeStats.slnx -c Release
dotnet run --project tests/AvaCodeStats.Demo -c Release -- .lane
```

The last command creates an isolated synthetic database under `.lane` and renders light, dark and narrow WPF screenshots into `.lane/evidence`. It uses fabricated readings, sample announcements and 30,000 token events. It exercises the reset timeline and log, announcement matching, pause and resume, the slider, ordinary navigation and drill-ins, profile changes, report reuse, import invalidation, accessibility names, disabled news and tray isolation. It prints local refresh timings including layout. It skips normal app startup, provider discovery, personal files and network polling.

To record the walkthrough, use the same demo with FFmpeg on your path and a new output filename. Only the off-screen sample window is rendered. The MP4 contains no audio.

```powershell
dotnet run --project tests/AvaCodeStats.Demo -c Release -- .lane --video .lane/evidence/windows-features.mp4
```
