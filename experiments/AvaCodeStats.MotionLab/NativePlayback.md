# Phase 4 · Windows Composition under a magnifier

**Keep soft borders in the experimental lab. Keep the tray app unchanged.** Soft borders brought the thin chart strip and small notices closer to WPF. These runs do not establish the cost of presenting the animations on a monitor. The lab remains a separate executable, disabled by default.

[Watch the 17.6-second comparison](../../docs/motion/coverage.mp4?raw=true) · [All 54 sample pairs](Coverage.csv) · [Reproduce the probes](README.md#inspect-frames-and-resource-lifetime) · [Phase 3](IsolatedPlayback.md)

The film overlays measured results on a WPF replay. It magnifies the chart strip at 0.60 seconds, shows both small notices at 6.60 seconds and starts the orbit at 10 seconds. Each orbital checkpoint gets a one-second pause. The replay's frame rate describes the file alone.

## Pixel checks

At 150% scale the original chart strip landed on three solid rows. WPF covered two solid rows and half of each neighbor. On the same track, setting [Visual.BorderMode](https://learn.microsoft.com/en-us/uwp/api/windows.ui.composition.visual.bordermode?view=winrt-26100) to `Soft` on the shape visual reproduced those two partial edges. No position or keyframe changed.

| Canvas scale | Original overlap | Soft overlap | Original alpha by row | Soft and WPF alpha by row |
| ---: | ---: | ---: | --- | --- |
| 100% | 99.64% | 99.90% | 255 · 255 | 255 · 255 |
| 125% | 79.91% | 99.96% | 255 · 255 | 64 · 255 · 255 · 64 |
| 150% | 71.38% | 99.94% | 255 · 255 · 255 | 128 · 255 · 255 · 128 |
| 175% | 87.33% | 99.93% | 255 · 255 · 255 · 255 | 191 · 255 · 255 · 191 |
| 200% | 99.78% | 99.95% | 255 · 255 · 255 · 255 | 255 · 255 · 255 · 255 |
| 250% | 81.80% | 99.96% | 255 · 255 · 255 · 255 · 255 | 128 · 255 · 255 · 255 · 255 · 128 |

Alpha ranges from 0 to 255. The profiles show nonzero rows at x = 475 DIPs. Each overlap covers the **whole moving layer**, with the shared WPF background, caption and chart omitted. Including them would hide a small moving element's error.

| Scene | Key at 30 Hz | Lowest original overlap | Lowest soft overlap | Largest soft color error |
| --- | ---: | ---: | ---: | ---: |
| Orbit · eclipse | 64 | 96.30% | 99.18% | 1.42 |
| Orbit · transit | 89 | 96.29% | 98.79% | 2.50 |
| Terra | 51 | 94.07% | 98.72% | 2.24 |
| Luna | 42 | 94.48% | 98.75% | 2.26 |
| Robot | 69 | 98.73% | 99.76% | 0.57 |
| Lineup | 77 | 98.14% | 99.66% | 0.86 |
| Five-hour reset | 48 | 80.68% | 95.19% | 8.75 |
| 2× boost | 33 | 79.59% | 93.91% | 11.74 |
| Chart refresh | 18 | 71.38% | 99.90% | 0.56 |

Each column reports its own extreme over six scales. All 54 matched pairs improved on both metrics. Thirteen original samples had less than 90% overlap. All 54 revised samples met the lab thresholds of at least 90% overlap and at most 20 color error. These thresholds catch large changes and carry no claim about human perception.

For each frame the lab pauses native [animation controllers](https://learn.microsoft.com/en-us/uwp/api/windows.ui.composition.animationcontroller.progress?view=winrt-26100) at a shared key and reads the resulting BGRA surface via [CreateFromVisual](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.graphicscaptureitem.createfromvisual?view=winrt-26100). It renders the same pose in WPF. Let A and B be the two alpha bytes in each pixel. Overlap is `100 × sum(min(A,B)) / sum(max(A,B))`. Color error is `255 × sum(abs(channel difference)) / (3 × sum(max(A,B)))` over premultiplied B, G and R. Equal images yield 100% overlap and zero error.

**Luna disappears behind Terra.** Removing Luna from the native scene changed zero pixels at key 64 across all six scales. At key 89 it changed 656, 1,023, 1,455, 1,975, 2,565 and 3,987 pixels in ascending scale order. We count a change when the sum of absolute B, G and R differences exceeds 12. These sampled poses support the [RingBar orbit correction](https://github.com/jernejk/duo-ringbar/pull/9). Simulated canvas scale says nothing about the timing of a physical monitor switch.

## Visual timing

Eight separate runs let the animation clock advance without reading the pixel buffers. Each used a detached 900 × 520 visual. The intervals come from consecutive [SystemRelativeTime timestamps](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.direct3d11captureframe.systemrelativetime?view=winrt-26100) until animation batch completion.

| Visual | Runs | Samples per run | First callback, ms | Median gap, ms | 95th percentile, ms | Longest gap, ms |
| --- | ---: | --- | ---: | ---: | ---: | ---: |
| Orbit, original | 3 | 260 / 261 / 277 | 230–237 | 16.7 | 33.3 | 33.3 |
| Orbit, soft | 3 | 271 / 287 / 258 | 231–255 | 16.7 | 33.3 | 33.3 |
| Reset, soft | 1 | 90 | 239 | 16.7 | 33.3 | 216.6 |
| Refresh, soft | 1 | 108 | 211 | 16.7 | 33.3 | 33.3 |

Orbit samples span about 5.48 seconds of a 5.6-second scene. First callback time includes scene construction, device and capture setup on an already running dispatcher. There is no tray startup measurement. Capture may skip unchanged intervals, especially during a notice's static tail. These samples cannot establish presented frame times or count dropped frames.

**Repeatability limit.** The tables use completed trials. A later attempt to record continuous native output stopped after one frame. A separate timing retry also stalled, and a subsequent pixel run returned an empty first image. The cause is unknown. The lab rejects stalled and empty runs. The positive series predates the final rejection checks. We verified the blank-image failure path and synthetic checks after that change, but could not repeat a complete native series. No attempt was made to activate a desktop or change display power settings.

## Process cost during the second play

These eight fresh processes ran on AC at idle priority. Each opened two orbit windows in succession on an inactive Win32 desktop. The WPF host reported 250% scaling. No capture or video encoding ran during these trials. Every window reached its content callback and closed with the requested renderer. The two Composition variants ran in alternating order across three pairs.

| Path | Repeats | CPU during 5.6 s hold, ms | Busiest process 3D engine, % |
| --- | ---: | --- | --- |
| Composition, original | 3 | 328 / 234 / 250 | 0.020 / 0.027 / 0.102 |
| Composition, soft | 3 | 359 / 234 / 203 | 0.025 / 0.136 / 0.088 |
| Still control | 1 | 234 | 0.138 |
| WPF | 1 | 2,500 | 21.852 |

CPU is the change in process CPU time from ready to stop, rounded to milliseconds. It includes instrumentation. A small sample with overlapping ranges cannot rule out a cost increase.

GPU counters use a [PDH wildcard](https://learn.microsoft.com/en-us/windows/win32/api/pdh/nf-pdh-pdhexpandwildcardpathw) restricted to this process. Discovery starts on a worker after WPF content renders. The first play can lose time to discovery, so the table uses the second play only. Its counter interval was 5.47–5.61 seconds. Each number is the highest interval average among the process's sampled 3D engines. It omits other processes, including Desktop Window Manager, and may miss engines that start later. An unavailable counter is recorded as missing. The English counter path depends on the host's available counter names.

No total GPU, energy or renderer efficiency ranking follows from these readings. In particular, the still control has a larger observed 3D value than several Composition runs. Windows can do work elsewhere or skip inactive presentation.

## Cleanup over five bursts

Each process opened 60 windows in five groups of 12. Every window closed at the first WPF content callback. Process handle counts below follow a 6.5-second rest after each of the first four groups and about 11.5 seconds after the last. The last column follows a separate forced collection.

| Path | 12 | 24 | 36 | 48 | 60 | After collection |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Composition, soft | 559 | 559 | 570 | 569 | 577 | 572 |
| Still control | 524 | 524 | 525 | 529 | 538 | 538 |

No tracked managed object survived collection. That covers 180 windows, boards and renderer wrappers for Composition and 120 windows and boards for still. GDI objects stayed at 14. USER objects rose from 26 to 28 for Composition and 24 to 25 for still between the first and last rest. The last five seconds used 2.49 million and 6.38 million process cycles respectively. One run per path cannot establish steady idle or explain the rising handle counts. Native lifetime remains open.

## Decision and next test

The separate lab can keep the rendering fix. **Do not enable celebrations in the app.** No trial ran the shipping executable, used an account or measured a battery. The [macOS gallery](https://github.com/jernejk/duo-ringbar/blob/c9b36c6e46a5abea53837ef63fbdcd4bd4be2850/docs/changes/2026-12-29/README.md#all-animations) is a visual reference. The available evidence lacks matched device-level traces for a Windows versus macOS energy comparison.

1. On a reserved test laptop, repeat both pixel runs and exercise the capture failure case. Repeat the cleanup test across several fresh processes and much longer bursts. Require a stable handle plateau or account for the remaining growth before considering integration.
2. With an active display, interleave at least 30 first and repeat plays per renderer, fixture and power source. Compare the still and disabled controls. Measure event to first presented frame, frame intervals, wakeups, app plus compositor GPU and energy on AC and battery. Use [Windows GPU and power profiles](https://learn.microsoft.com/en-us/windows-hardware/test/wpt/built-in-recording-profiles) and equivalent [Apple power measurements](https://developer.apple.com/documentation/xcode/measuring-your-app-s-power-use-with-power-profiler) on comparable hardware.
3. Follow the [dedicated desktop checks](Measurements.md#decision-gate-for-a-dedicated-test-desktop) for mixed DPI, display changes, remote sessions, reduced motion, saver, full screen, input, focus and queue behavior. Keep the disabled path free of new startup and idle work. Require startup and idle deltas within matched baseline variation before shipping.
