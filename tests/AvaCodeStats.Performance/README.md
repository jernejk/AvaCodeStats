# Windows performance probe

From this project directory on Windows, run `dotnet run -c Release` with the .NET 10 SDK.
For just the history and dashboard checks, run `dotnet run -c Release -- quick`.
Use the same Windows session, display scale, local day and Release configuration for both revisions.
Let each run finish before starting another.

The probe creates a temporary SQLite database and settings for four simulated accounts with three
quotas each. It uses the real app host, tray icon and WPF controls. A second tray icon appears briefly.
The probe skips Windows startup registration, provider discovery, live polls and account lookups.
It uses an offscreen window, draws to memory and saves no screenshots.

* The full run starts fresh processes against the same database. Times include process launch,
  resources, settings, stored history, theme and the tray icon. The second milestone includes preparation
  of the hidden popup. The first launch can still benefit from the Windows file cache.
* The 65-second idle sample starts after two seconds of settling. It includes one synthetic minute tick.
  CPU is process CPU time in milliseconds. Memory is working set at both ends and private bytes at the end.
* The fixture ends at local midnight. The 90-day filter includes today, so the measured history spans
  89 full days plus the midnight readings. The probe also times raw reads and token aggregation separately.
* The first 90-day switch on each page includes a cache miss. The next three revisit the same window.
  Each chart page starts independently to measure its first load. The dashboard shares history across
  Burn and Pace. Cost and Tokens share daily aggregates.
* Switch time ends after the changed chart model and WPF layout. The gap is the longest observed delay
  between dispatcher continuations, including scheduler delays. Allocation counts include all managed
  threads in the process. Render time includes a forced redraw and software bitmap rasterization.
  None of these measure physical display latency.
* The final checks exercise rapid range changes, profile isolation, new events and cross-page reuse.
  An app error or failed check makes the probe exit with a nonzero status.
