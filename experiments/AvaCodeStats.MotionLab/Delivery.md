# Phase 6 · What receives input under a celebration?

**Continue in the lab. Keep the tray app unchanged.** On an inactive Windows desktop, an enabled WPF overlay let Windows find the window underneath every sampled caption point. The next decision needs real pointer delivery, visible frame timing and device power measurements.

[![Three points on the same caption switch from the overlay to the underlying window](../../docs/motion/delivery.gif)](../../docs/motion/delivery.mp4?raw=true)

[Watch the 21.8-second replay](../../docs/motion/delivery.mp4?raw=true) · [70 window checks](Delivery.csv) · [Run the lab](README.md#run)

The movie draws the WPF tracks over a synthetic landscape. The dots illustrate the measured lookups. It does not record the desktop or the timing of the test. Jump to 5.6 s for the robot lineup, 11.2 s for a reset during chart refresh, 14.6 s for a boost and 18 s for the same orbit announcement with motion disabled.

## Measured on Windows

Five consecutive Release processes each opened a disposable desktop with one background window. Each process tried seven fixtures twice, with WPF motion and with a still fallback. The tests included Terra, Luna, the shared orbit, a single robot, the lineup, the short reset and the 2× offer. The host reported 240 DPI (250%). Preflight before and after reported AC power, a local session and the display off.

| Observation | Expected target | Passed |
| --- | --- | ---: |
| Three caption points before showing the overlay | Background | 420 / 420 |
| Same points with click-through off | Overlay | 420 / 420 |
| Clear corner with click-through off | Background | 140 / 140 |
| Same caption points with click-through on | Background | 420 / 420 |
| After a live WPF property changed, moving cases only | Background | 210 / 210 |
| Same points after closing | Background | 420 / 420 |
| Keyboard focus and active window at checkpoints | Background | 70 / 70 |
| Closed event, disposed source and missing native handle | All three | 70 / 70 |

Three points × two queries × 70 windows gives 420 lookups per caption check. These are repeated assertions on one machine. Each lookup runs on the owning dispatcher and on a freshly attached observer thread. Both windows belong to the same dispatcher. No mouse input was generated. [GetFocus](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getfocus) and [GetActiveWindow](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getactivewindow) cover its input queue. Cross-process clicks, actual foreground activation and touch remain untested.

### Why the control matters

A clear margin alone would be a poor test. [Layered windows](https://learn.microsoft.com/en-us/windows/win32/winmsg/window-features#layered-windows) already let input through zero-alpha pixels. The probe first confirms that [WindowFromPoint](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-windowfrompoint) finds the opaque caption. It enables `WS_EX_TRANSPARENT` on that layered window and checks the same points again. It checks visibility, enabled state, bounds and [extended styles](https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles) including `WS_EX_NOACTIVATE` and `WS_EX_TOOLWINDOW`. It avoids the same-thread limitation of [HTTRANSPARENT](https://learn.microsoft.com/en-us/windows/win32/inputdev/wm-nchittest).

WPF already draws the scene and its text. One transparent window is enough for this experiment. The lab makes no claim about Windows Composition input handling or which renderer costs less. AppKit exposes [mouse transparency](https://developer.apple.com/documentation/appkit/nswindow/ignoresmouseevents) separately from [key window eligibility](https://developer.apple.com/documentation/appkit/nswindow/canbecomekey). The [RingBar recordings](https://github.com/jernejk/duo-ringbar/blob/c9b36c6e46a5abea53837ef63fbdcd4bd4be2850/docs/changes/2026-12-29/README.md#all-animations) provide a visual reference. They do not establish comparable input or energy results.

## Synthetic checks

- **Placement** covers 14 cards × 6 scale settings × 4 anchors. The primary stays at 100%. The simulated secondary screens range from 100% to 250% and include a portrait display on the left, a display above and a small work area on the right. The selected screen gets one card. A removed anchor falls back to primary. The [work area](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-monitorinfo) stays in signed pixels. Sizes and margins scale once. At 250% the reset needs 1,305 px and the portrait work area has 1,300 px after padding, so the card scales down. These are geometry tests. The real probe used one scale and its own background window as the work area.
- **Queueing** follows the [RingBar queue and gate](https://github.com/jernejk/duo-ringbar/blob/c9b36c6e46a5abea53837ef63fbdcd4bd4be2850/Sources/RingBarCore/Celebrations.swift) for this subset. One play runs at a time. At most three wait, including during 10,000 synthetic offers. A newer pending event with the same key replaces its predecessor. Reset comes before launch, then boost. Ties keep arrival order. Short notices expire after 30 minutes, launches after 12 hours and offers at their end time. On the next advance after 30 seconds a stuck play loses its slot. A stale completion cannot dismiss a replacement.
- **Interruption** uses explicit test inputs. Lock, sleep or full screen cancel the active play and hold pending items. Disabling flushes everything. Reduced motion, saver, remote and high contrast select a still. Returning to normal does not restart motion. These decisions exercise the queue with a virtual clock. Only normal and reduced motion create test windows, followed by a simulated full-screen interruption. High-contrast colors, OS notifications and [live policy changes](https://github.com/jernejk/duo-ringbar/blob/c9b36c6e46a5abea53837ef63fbdcd4bd4be2850/Sources/RingBar/Celebrations.swift) need separate validation.
- **Chart refresh** stays in the chart. It neither queues a celebration nor replaces a pending notice. Pixel checks cover opaque captions, clear corners, changing artwork and invariant stills.

## Repeat safely

Run from this lab directory on Windows with the .NET 10 SDK. Keep the generated executable's per-monitor DPI manifest.

```powershell
dotnet build --configuration Release
dotnet run --configuration Release --no-build -- --experimental verify
dotnet run --configuration Release --no-build -- --experimental overlay isolated
```

The overlay command has no live-desktop mode. It uses [SetThreadDesktop](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setthreaddesktop) before creating windows and refuses to run without a confirmed non-input desktop. It runs at idle priority with a 45-second limit. A failed assertion or failed desktop cleanup returns a failure exit code. Only count successful processes. The CSV expands the final five JSON results using the asserted points and queries per row. A blank animated count means the still had no clocks.

During development one orbit check saw no change at 480 ms. The final check samples a transform or opacity change for up to 15 waits of 100 ms. That establishes clock progress only. The video frame rate describes the export.

**Next gate** · On a reserved test machine, verify input delivery to a different application, foreground retention, [DPI transitions](https://learn.microsoft.com/en-us/windows/win32/hidpi/high-dpi-desktop-application-development-on-windows), unplugging, full screen, accessibility, actual saver and remote sessions. Follow the [matched AC and battery protocol](Validation.md) for startup, idle, first visible frame, frame gaps, GPU work including DWM and energy. No deployment or change to the app's default behavior is warranted by these results.
