# Phase 3 · Playback on an inactive Windows desktop

**Advance Windows Composition to a physical display trial. Keep the app unchanged.** For this grouped launch, the lab used substantially less process CPU with Composition. The WPF host also reported its first content earlier. Neither observation includes the GPU or the Desktop Window Manager's separate work. An inactive desktop may skip presentation entirely.

[Watch Luna and Terra](README.md#watch-the-scenes) · [Run the probes](README.md#measure-the-two-renderers) · [Earlier hidden measurements](Measurements.md)

## What changed in the sky

In [RingBar PR #9](https://github.com/jernejk/duo-ringbar/pull/9), Luna shares Terra's tilted plane and makes a smaller orbit around it. The Windows version follows the [revised projection](https://github.com/jernejk/duo-ringbar/blob/c9b36c6e46a5abea53837ef63fbdcd4bd4be2850/Sources/RingBarCelebrations/Launch.swift) with downward-positive screen coordinates and the lab's own drawings. A discrete opacity step swaps depth layers. The continuous position, scale and rotation tracks still use 30 samples per second.

The [orbit checks](OrbitChecks.cs) cover 337 samples per lineup in four orders, including the two-body pair. Each had 10 fully overlapping near-side samples and 21 fully hidden far-side samples after the opening. Luna arrives after Terra even when listed first. Its settled diameter stays within 27–32% of Terra's. Two WPF image comparisons remove Luna from the drawing. The image stays identical during an eclipse and changes during a transit. The checks also cover Luna alone and without Terra in a group.

The tracking film samples the WPF artwork offline at 60 fps. Its close-up uses the same ordered globe drawings as the wide shot. It cannot establish native pixel alignment or desktop frame rate. The macOS gallery provides a visual target, with no matching process, display or energy trace for these runs.

## What ran

Windows, .NET 10.0.12, Release, idle priority. A fresh process per trial created a temporary [Win32 desktop](https://learn.microsoft.com/en-us/windows/win32/winstation/desktops). A dedicated UI thread checked its assignment and the [input flag](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getuserobjectinformationw) before showing windows. The program never switches desktops, takes screen captures or enumerates other applications. It joins the thread and closes the desktop handle before a successful exit.

Three passes ran sequentially in these orders.

1. Disabled, still, WPF, Composition
2. Composition, WPF, still, disabled
3. WPF, disabled, Composition, still

Each process waited five seconds before two 5.6-second `orbit` plays separated by one second. Each play rebuilt the host and renderer. The disabled control used the dispatcher and waits alone. The still control showed the announcement without moving layers. All 18 windows reported 250% scaling. Every requested path matched the effective path. The program confirmed both the [visible window style](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-iswindowvisible) and closure. None timed out.

## First use and repeat use

Values are medians (min–max) of three processes per path. Content time starts at the play request, after runtime startup and fixture creation. It ends at the first WPF [ContentRendered](https://learn.microsoft.com/en-us/dotnet/api/system.windows.window.contentrendered?view=windowsdesktop-10.0) callback. For Composition this describes the WPF host. The moving visuals have their own native timeline.

| Path | First content, ms | Repeat content, ms | CPU during first hold, ms | CPU during repeat hold, ms |
| --- | ---: | ---: | ---: | ---: |
| Disabled | — | — | 16 (0–31) | 16 (16–31) |
| Still caption | 324 (318–324) | 69 (67–69) | 172 (156–172) | 203 (125–234) |
| WPF | 535 (527–552) | 220 (217–224) | 3734 (3297–3828) | 2375 (2047–2781) |
| Windows Composition | 426 (426–458) | 97 (94–97) | 219 (172–234) | 281 (203–297) |

Hold CPU is the change in this process's CPU time from `readyN` after `Show` to `stopN` before teardown. It includes the host's initial render when that callback follows `Show`. Both paths signalled animation completion on all six plays. WPF observes one full-duration clock, while Windows Composition uses a [scoped batch](https://learn.microsoft.com/en-us/uwp/api/windows.ui.composition.compositionscopedbatch?view=winrt-26100) for all scene animations. These signals have different meanings. Neither proves that a frame reached a display.

Counting setup and teardown too, median first-play CPU was **4,078 ms for WPF, 672 ms for Composition and 500 ms for the still card**. A large part of Composition's work can occur outside this process. This result supports testing it first on real hardware. It cannot establish lower system power.

## Idle after ordinary playback

Each five-second delay is bracketed by [process cycle counts](https://learn.microsoft.com/en-us/windows/win32/api/realtimeapiset/nf-realtimeapiset-queryprocesscycletime) without polling. The second delay starts 500 ms after the second close. The initial interval also includes runtime warm-up, even on the disabled path. Compare like intervals across paths. Cycle counts are machine-dependent and cannot be converted into energy. Private bytes and handles show changes since `beforeFirst` without forcing collection.

| Path | Initial million cycles | Final million cycles | Private MiB Δ | Handles Δ |
| --- | ---: | ---: | ---: | ---: |
| Disabled | 38.0 (36.6–41.7) | 4.9 (2.4–5.4) | -0.6 (−0.7 to −0.6) | 4 (4–4) |
| Still caption | 43.6 (42.6–43.8) | 4.1 (4.0–7.9) | 90.6 (90.4–91.9) | 263 (263–264) |
| WPF | 42.7 (36.0–44.3) | 4.8 (4.6–4.9) | 138.0 (136.6–139.8) | 278 (278–278) |
| Windows Composition | 43.0 (23.5–45.5) | 4.7 (3.5–7.2) | 97.1 (96.5–97.2) | 298 (297–303) |

Final cycle counts overlap the control range. Five seconds and three trials cannot resolve a small persistent idle penalty. The fresh WPF host itself leaves substantial state. These process deltas do not measure an incremental cost in the running app.

## What happens after 12 rapid closes?

In the first two stress runs, each window closed after the first content callback. Process CPU in the five seconds starting 500 ms after the last close reached 641 ms for WPF and 484 ms for Composition. To test whether that work persisted, the follow-up added a still control and another five-second interval starting about 6.5 seconds after the last close. That is beyond the nominal end of even the last interrupted animation.

| Path | Early CPU, ms | Later CPU, ms | Early → later million cycles | Handles at closes 1 / 4 / 8 / 12 | After forced collection |
| --- | ---: | ---: | ---: | ---: | ---: |
| Still | 125 | 0 | 360 → 8 | 517 / 520 / 520 / 529 | 529 |
| WPF | 750 | 0 | 2,119 → 5 | 530 / 538 / 542 / 544 | 545 |
| Windows Composition | 172 | 47 | 412 → 18 | 551 / 563 / 564 / 567 | 563 |

One follow-up process per path. All **60** early closes across both sets reached cleanup. The later interval was quieter on all three paths. The CPU time counter moved in 15.625 ms steps and includes checkpoint costs. The cycle counter brackets just the wait. Zero recorded milliseconds does not mean zero work. Handles rose during the burst and the cause is unresolved. The forced collection ran after the idle samples, for diagnosis only.

## Before enabling anything

The production solution still excludes the lab. No process here started the tray app. These numbers cannot predict its startup cost or battery life.

On a dedicated test laptop, run the same synthetic sequence on the active display. Use at least 30 first and repeat trials per renderer. Measure event to first **presented** frame, delivered cadence and missed frames. Pair the app's work with DWM, GPU and [power traces](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/built-in-recording-profiles). Repeat on AC and battery, compare long idle and cancellation periods and check whether handles plateau. Verify native pixel ordering, mixed DPI, display changes, remote sessions, animation preferences, saver mode, full-screen suppression and focus before attempting any click-through overlay. A disabled build must match baseline within measured noise.

Do not infer a win over macOS or extrapolate these orbit numbers to a tiny notice or chart transition. Compare like-for-like active displays and independent device measurements. The earlier [validation plan](Measurements.md#decision-gate-for-a-dedicated-test-desktop) remains applicable.
