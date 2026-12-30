# Phase 5 · Cleanup and display readiness

**Keep the experiment outside the shipping app.** The Composition windows closed cleanly in these tests. Repeated construction caused generation 2 collections. No dedicated Windows laptop was available and the session display was off. Monitor delivery, energy cost, total GPU work and integrated startup remain open.

[Watch the 18.4 s replay](../../docs/motion/lifetime.mp4?raw=true) · [Cleanup samples](Lifetime.csv) · [Build trials](Builds.csv) · [Earlier native pixels](NativePlayback.md)

The film shows WPF illustrations and measured results. It shows an entire orbit for context. The actual cleanup test closed each window at its first WPF content callback.

## Display state

The [Phase 4](NativePlayback.md#visual-timing) blank image recurred on the first orbit pose. Windows then reported the [session display](https://learn.microsoft.com/en-us/windows/win32/power/power-setting-guids) off, on AC, with animation enabled, saver off and a local session. This is consistent with suspended presentation. It cannot establish the cause of the earlier failure. No test woke the display, switched desktops or changed a setting.

A message-only window now [subscribes to power notifications](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerpowersettingnotification) for the duration of the probe. Visual capture checks display state before and after the probe. A nonzero exit invalidates every sample, including rows printed before a transition. The off-state guard ran successfully here. The complete native pixel matrix still needs a repeat on a lit display.

## Six fresh processes, 864 early closes

Each process ran 12 bursts of 12 single-window plays on an isolated, inactive Win32 desktop. A burst finished before the next started. All used the same synthetic orbit announcement, host scale 250%, AC and idle process priority. The order was Composition then still, still then Composition, Composition then still. All six runs used the same close sequence. Instrumentation expanded between pairs.

| Process | Handles at 12 | At 144 | Range at rest | Before collection | After collection | USER at 12 → 144 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Composition 1 | 559 | 560 | 559–568 | 560 | 558 | 28 → 28 |
| Composition 2 | 561 | 560 | 560–564 | 560 | 558 | 28 → 28 |
| Composition 3 | 561 | 560 | 560–564 | 560 | 558 | 28 → 28 |
| Still 1 | 527 | 532 | 526–538 | 532 | 535 | 26 → 28 |
| Still 2 | 527 | 534 | 526–535 | 534 | 537 | 25 → 28 |
| Still 3 | 527 | 532 | 526–535 | 532 | 537 | 25 → 27 |

The first three numeric columns use **6.50–6.54 seconds** after each burst, beyond the orbit’s 5.6-second duration. The last two handle counts follow 21.5 seconds of natural idle and then a separate forced collection with finalization. The ranges are within each process. The two paths load different resources. Compare changes within a run before comparing absolute counts.

- All 864 [WPF source disposal events](https://learn.microsoft.com/en-us/dotnet/api/system.windows.interop.hwndsource.disposed?view=windowsdesktop-10.0) arrived. That event precedes resource release. In pairs 2 and 3, the creating thread also checked [its own HWND](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-iswindow) after each close, before starting the next play. All 576 had gone. Blank cells in pair 1 mean the check had yet to be added.
- None of 2,160 managed windows, boards or renderer wrappers remained alive after collection. That check covers only the tracked objects. [GUI counts](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getguiresources) held at 16 GDI objects at every rest. The still control gained two or three USER objects, and five to seven process handles. Their cause is unresolved.
- Composition settled at 560 process handles in all three runs. No steady increase appeared over this interval. Several minutes of cancellation testing cannot exclude a slower leak. In the five seconds beginning about 6.5 seconds after the final close, process cycles ranged from 1.97 to 9.19 million for Composition and 2.69 to 3.15 million for still. These include runtime and measurement work.
- Before diagnostic collection, all three Composition runs recorded 54 generation 2 collections each. The still controls recorded zero. Pair 3 also measured [cumulative GC pause time](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalpauseduration?view=net-10.0) from just before the first play through the natural rest. Composition paused for 144.14 ms and still for 3.22 ms across 144 closes. These totals do not identify the worst pause or a missed frame.

## Building a scene without a window

The `builds` probe uses fresh compositors at 100% scale. Each process submits 24 detached visual trees, checks their top-level counts, tears them down and waits 500 ms. It measures process-wide managed allocations, collections, pause time and CPU for that interval. There is no presentation, readback, counter discovery or forced collection in this test. The still case builds an empty native tree. A normal still card needs no compositor.

The opt-in `shared` variant reuses unanimated solid brushes by color and one linear easing function within each renderer. It changes neither the trajectory nor the keyframes. No resource crosses a compositor boundary. Ordinary playback stays on the original path until the candidate passes visible and pixel tests.

| Fixture | Allocated MiB | Generation 2 collections | GC pauses, ms | CPU, ms |
| --- | ---: | ---: | ---: | ---: |
| orbit | 9.22 → 8.32 | 9 → 7 | 14.53 → 10.80 | 531 → 391 |
| planet | 4.69 → 4.31 | 4 → 3 | 6.91 → 5.46 | 297 → 328 |
| luna | 4.40 → 4.05 | 3 → 3 | 5.29 → 5.24 | 297 → 266 |
| robot | 3.67 → 3.38 | 3 → 2 | 5.42 → 4.04 | 328 → 328 |
| lineup | 8.64 → 7.73 | 7 → 6 | 10.99 → 9.95 | 547 → 391 |
| reset | 7.64 → 6.96 | 7 → 6 | 12.45 → 10.09 | 438 → 359 |
| boost | 3.76 → 3.38 | 4 → 3 | 6.65 → 5.27 | 156 → 172 |
| refresh | 0.62 → 0.63 | 0 → 0 | 0.00 → 0.00 | 250 → 297 |
| still | 0.39 → 0.39 | 0 → 0 | 0.00 → 0.00 | 203 → 188 |

Values are **original → shared**, using the median of three fresh processes per variant and fixture. The order within each pair alternated. All 54 processes reported the display off and AC power. The 1,296 commits took place separately from the window cleanup runs. [Allocation](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalallocatedbytes?view=net-10.0) is cumulative managed allocation, excluding native memory.

Median allocations fell by about 8–11% for the seven multi-layer scenes. Sharing increased the median for the thin strip and empty control by about 5 KiB and 2 KiB per 24 builds. CPU varied, and its counter has coarse resolution. This small series supports further testing of shared resources on complex scenes. It cannot predict total GPU work, battery life or how a long-lived app's garbage collector will behave.

## Dedicated display protocol

Use a reserved, actively presenting Windows laptop. Build the [experimental lab](README.md#run) in Release. Start with `--experimental preflight`. Check that the intended supply, display, animation and saver state are reported. A battery flag alone cannot identify a test laptop. No script reserves hardware or changes settings.

1. On a lit display, rerun `pixels baseline`, `pixels` and `pixels shared` twice. Require exit code zero and 54 complete rows per run. Compare shared to the ordinary soft-edge results, including Luna's two controls. Keep sharing opt-in until then.
2. Run [Test-DisplayBlock.ps1](Test-DisplayBlock.ps1) offline. [Invoke-DisplayBlock.ps1](Invoke-DisplayBlock.ps1) defaults to a plan. For example, from the lab directory, `pwsh -File ./Invoke-DisplayBlock.ps1 -Fixture orbit -Supply AC -Scale 150 -Block 1` prints the order. Adding **`-DedicatedDisplay` shows normal windows**. Each explicit invocation runs at most one block, prints JSON and starts no system trace.
3. Run blocks 1–32 per fixture, power source and scale on the reserved hardware. Each block compares disabled, still, WPF and Composition. Each path gets a fresh process with a first and repeat play. Each path occurs in each position eight times and follows each other path eight times within blocks. Use the same machine, brightness, refresh rate, load and power policy. Match AC and battery experiments separately.
4. Discard a mismatched block. The runner checks the requested path, power source, screen state, window lifecycle and DPI. It cannot verify physical display identity, occlusion, focus or presentation. The disabled control creates no scene window. Preflight, instrumentation and the .NET host still have costs. Do not use these trials to infer shipping app startup.
5. Correlate `playStarts` and `qpcFrequency` with [same-machine performance counter timestamps](https://learn.microsoft.com/en-us/windows/win32/sysinfo/acquiring-high-resolution-time-stamps) from authorized presentation traces. Validate first presented frame, frame gaps and missed deadlines. [DWM timing](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/nf-dwmapi-dwmgetcompositiontiminginfo) alone cannot identify a specific test window. Check GPU counter status and interval coverage independently. Missing or partial samples must never be treated as zero.
6. On that test machine, pair process results with the [Windows GPU, power and handle profiles](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/built-in-recording-profiles). Measure the app plus DWM, baseline noise, long idle, matched playback bursts and battery drain. Repeat the [mixed-display and accessibility tests](Measurements.md#decision-gate-for-a-dedicated-test-desktop). Compare with [Apple Power Profiler](https://developer.apple.com/documentation/xcode/measuring-your-app-s-power-use-with-power-profiler) only for matched scenarios. The [RingBar gallery](https://github.com/jernejk/duo-ringbar/pull/9) establishes the visual target.

**Release decision remains open.** No active-display block, device energy trace, mixed-monitor trial, or integrated app trial ran here. Require reproducible visible performance and no persistent startup or idle regression outside measured baseline variation before enabling celebrations.
