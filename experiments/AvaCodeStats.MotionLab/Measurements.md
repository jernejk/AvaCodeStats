# Phase 2 · What does it cost to prepare and cancel a scene?

**Try Windows Composition first in a visible test. Keep AvaCodeStats unchanged.** The hidden orbit used less process CPU during its hold with Composition, but setup took longer, each cancellation used more CPU on average, and GPU work outside the process is unknown. Keep WPF and the still card as controls.

[Watch the two videos](README.md#watch-the-scenes) · [Run the probes](README.md#measure-the-two-renderers) · [Measurement code](Measurements.cs)

## Grouped launch

Windows, .NET 10.0.12, Release, idle priority, 29 top-level layers, 5.6 seconds per hold. All 12 fresh processes completed both plays on their requested path. Values are **median (minimum–maximum)** across three processes per path. The last column gives the median managed allocation during repeat setup.

| Path | First setup, ms | Repeat setup, ms | First hold CPU, ms | Repeat hold CPU, ms | Repeat MiB |
| --- | ---: | ---: | ---: | ---: | ---: |
| Disabled | 6.6 (6.0–9.8) | 2.9 (2.7–6.0) | 0 (0–16) | 0 (0–0) | 0.003 |
| Still | 266.6 (263.8–267.6) | 28.9 (28.7–30.5) | 125 (109–125) | 125 (109–141) | 0.075 |
| WPF | 310.1 (301.5–314.1) | 47.8 (44.1–49.0) | 547 (500–609) | 313 (172–406) | 10.047 |
| Windows Composition | 372.3 (371.8–374.4) | 54.0 (53.4–54.5) | 156 (125–188) | 188 (188–188) | 0.489 |

The disabled control creates the sample fixture and runs the dispatcher and delays without a window. It shows the cost of the probe itself. The still control creates a hidden WPF window with the same caption. WPF adds animation clocks. Composition uses the same WPF host plus a native desktop target. The clocks run against a hidden window, so the system can skip presentation work.

**How to read a report.** Launch a fresh process with `--experimental measure hidden wpf orbit`. Replace the path, keeping the fixture fixed. The three passes used the orders disabled/still/WPF/Composition, reverse order, then WPF/disabled/Composition/still. Calls were sequential. Each process reused the immutable fixture and rebuilt the window for its second play after a one-second gap.

- Setup is elapsed time from `beforeFirst` to `ready1`, then `beforeSecond` to `ready2`. It includes creating the hidden window and preparing the drawings. Composition also waits for its commit request. Process startup, initial fixture creation and the first visible frame fall outside this interval.
- Hold CPU is the change in [process CPU time](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.totalprocessortime?view=net-10.0) from `readyN` to `stopN`. The wall time for these orbit holds ranged from 5.59 to 5.62 seconds. Cleanup runs from `stopN` to `closedN`. Each sample adds overhead. The disabled control's setup gives a sense of its scale.
- [Managed allocations](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalallocatedbytes?view=net-10.0) are cumulative. Subtract the start sample from the end sample for an interval. This excludes native allocations and says nothing about how much was retained. The probe requests precise counters only at checkpoints.

## What remained after two plays?

The first CPU interval spans two seconds before setup. The second starts 500 ms after the second close and lasts two seconds. Memory and object columns show median change from `beforeFirst` to `afterIdle` with no forced collection.

| Path | CPU before, ms | CPU after, ms | Private MiB Δ | Handles Δ | USER / GDI Δ |
| --- | ---: | ---: | ---: | ---: | ---: |
| Disabled | 15.6 (0.0–31.3) | 0.0 (0.0–0.0) | -0.4 | 2 | 0 / 0 |
| Still | 15.6 (15.6–31.3) | 0.0 (0.0–15.6) | 66.5 | 278 | 18 / 14 |
| WPF | 0.0 (0.0–31.3) | 15.6 (0.0–15.6) | 82.5 | 281 | 19 / 14 |
| Windows Composition | 15.6 (15.6–31.3) | 15.6 (15.6–15.6) | 70.0 | 309 | 20 / 14 |

CPU readings moved in 15.625 ms steps. A zero can hide smaller amounts of work. The first use of a WPF host leaves substantial process state even with a still card. These figures include runtime and framework state in a separate lab process. They cannot predict the incremental cost in an already running WPF tray app or establish a leak. See [GetGuiResources](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getguiresources) for the two GUI counts.

## Cancellation stress

One fresh process per renderer ran `--experimental cancel <renderer> orbit`. Each window closed as soon as its hold started, then the dispatcher yielded. All 100 closes per renderer reached cancellation and disposal. This deliberately stresses repeated setup and teardown.

| Path | CPU for 100 cycles | Managed allocation | Handles at closes 10 / 50 / 100 | USER / GDI at close 100 | Private MiB after idle → after collection |
| --- | ---: | ---: | ---: | ---: | ---: |
| WPF | 5.78 s | 1,193.3 MiB | 483 / 496 / 499 | 22 / 11 | 68.0 → 66.8 |
| Windows Composition | 8.84 s | 43.4 MiB | 547 / 557 / 560 | 26 / 14 | 99.2 → 92.3 |

CPU and allocation totals run from `beforeFirst` to `closed100`. The final collection and finalizer drain happen after the idle measurement. Handle counts rose across the checkpoints. Repeat this in a longer-lived host and track each resource type before accepting cleanup.

## Smaller signals

One fresh process per row. These are exploratory observations, with first and repeat values separated by a slash. The still fallback retains the message in a caption card. It does not draw the chart.

| Scene | Path | Setup, ms | Hold CPU, ms | Repeat setup MiB |
| --- | --- | ---: | ---: | ---: |
| reset | Still | 267.7 / 29.9 | 125 / 109 | 0.074 |
| reset | WPF | 292.0 / 42.9 | 688 / 234 | 4.802 |
| reset | Windows Composition | 357.2 / 51.4 | 172 / 172 | 0.426 |
| refresh | Still | 270.0 / 33.0 | 94 / 156 | 0.074 |
| refresh | WPF | 283.3 / 33.0 | 516 / 172 | 0.136 |
| refresh | Windows Composition | 388.7 / 34.5 | 141 / 156 | 0.109 |

A chart refresh needs just one moving layer. Before paying for a separate compositor, compare the existing static chart with a single WPF strip in an already open chart window.

## Decision gate for a dedicated test desktop

1. Keep the experiment opt-in and use a synthetic profile. Test visible `window` runs separately from the hidden numbers. Compare still, WPF and Composition on the same display at the same brightness, scaling and refresh rate. Record fallback and interruption outcomes separately.
2. Measure process start to usable UI and event to first presented frame separately. Alternate baseline, disabled and enabled runs. Capture at least 30 trials per path for first and subsequent plays. Report medians, tails, missed frames, CPU and GPU work for both the app and Desktop Window Manager. Use [Windows Performance Recorder's GPU and power profiles](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/built-in-recording-profiles) on that machine.
3. On a battery laptop, compare matched idle periods before and after playback, then matched bursts on AC and battery. Repeat to establish the noise floor. Require no persistent rendering or wakeups attributable to the effect, no sustained resource growth and no measurable disabled-path regression beyond baseline variation.
4. Check 100% and 150% displays, switching monitors, disconnection, remote sessions, reduced motion, saver mode, full-screen suppression, cancellation, sleep and resume. Test focus and click-through before enabling any overlay. Exercise burst coalescing and stale-event dropping before connecting a real feed. [Phase 6](Delivery.md) covers isolated hit tests and synthetic queue and placement checks. Real input and display changes still need a dedicated desktop.

The [RingBar gallery](https://github.com/jernejk/duo-ringbar/blob/0d78a3a46a2bd55b04c85dac7e4f3023859f3ade/docs/changes/2026-12-29/README.md#all-animations) and [its PR](https://github.com/jernejk/duo-ringbar/pull/8) provide visual reference recordings. They do not supply a matched idle, CPU, GPU or energy series for these Windows probes. A cross-platform comparison needs equivalent visible scenes and device conditions, with independent measurements such as [Apple's Power Profiler](https://developer.apple.com/documentation/xcode/measuring-your-app-s-power-use-with-power-profiler). The exported 30 fps describes the video alone.
