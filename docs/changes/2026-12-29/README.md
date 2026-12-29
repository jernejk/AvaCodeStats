# 29 December 2026 · Windows

## Can I start a heavy run?

In **Settings → Public news**, turn on the Codex comparison and leave live Codex readings enabled. **Limits** and **Burn** show a second budget when there is a dated automatic reset announcement that could apply to your current week. The link opens the original post. The time and UTC offset use your local clock.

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

Both switches start off. **Pause news for 1 hour** hides news and the comparison and pauses public requests. Resume at any time. These controls leave ordinary usage collection and alerts alone. News is limited to enabled providers and filtered on screen by profile.

| Public source | What is used | Cadence and limits |
| --- | --- | --- |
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

The last command creates an isolated synthetic database under `.lane` and renders light and dark WPF screenshots into `.lane/evidence`. It uses fabricated readings, sample announcements and 30,000 token events. It exercises the slider, ordinary navigation and drill-ins, profile changes, report reuse, import invalidation, accessibility names, disabled news and tray isolation. It prints local refresh timings including layout. It skips the normal app startup, provider discovery, personal files and network polling.
