# AvaCodeStats Motion Lab

**Experimental · disabled by default.** This standalone .NET 10 harness lives outside the AvaCodeStats solution. Running the tray app never starts it. The lab has no project reference to the app, providers or data stores. It uses synthetic artwork, labels and usage values throughout.

## Check what receives input

[![Three test points on the floating orbit caption, before and after click-through](../../docs/motion/delivery.gif)](../../docs/motion/delivery.mp4?raw=true)

**[Watch all five chapters · 21.8 seconds](../../docs/motion/delivery.mp4?raw=true)** · [Phase 6 method and limits](Delivery.md) · [Window checks](Delivery.csv)

The dots mark three points on the caption. With click-through enabled, Windows found the window underneath at every point. The film replays the result over a synthetic desktop, then shows the robot lineup, a reset during chart refresh, a 2× notice and a still launch. The lab accepts only `--experimental overlay isolated` for this probe. It never switches desktops.

## Inspect cleanup and scene construction

[![The same orbit announcement with motion and with a still fallback](../../docs/motion/lifetime.gif)](../../docs/motion/lifetime.mp4?raw=true)

**[Watch the comparison · 18.4 seconds](../../docs/motion/lifetime.mp4?raw=true)** · [Phase 5 results and hardware protocol](Validation.md) · [Cleanup data](Lifetime.csv) · [Scene builds](Builds.csv)

The silent video combines off-screen WPF replays with measured Windows data. It shows the fallback, six processes closing windows in bursts and the cost of building the robot lineup. The display stayed off during the measurements.

## Inspect native edges

[![Measured edge coverage at three scales, beside the WPF chart replay](../../docs/motion/coverage.gif)](../../docs/motion/coverage.mp4?raw=true)

**[Watch the comparison · 17.6 seconds](../../docs/motion/coverage.mp4?raw=true)** · [Phase 4 results and limitations](NativePlayback.md) · [All 54 comparisons](Coverage.csv)

The film pairs WPF replays with measurements from the native visual tree. It shows the chart strip at 150%, 125% and 250% scale, both small notices and two pauses to inspect Luna. The figures come from isolated trials. The video does not show monitor output.

## Watch the scenes

[![Luna crosses in front of Terra, then behind it. The right panel follows Terra.](../../docs/motion/orbit.gif)](../../docs/motion/orbit.mp4?raw=true)

**[Luna and Terra · 11.2 seconds · 60 fps MP4](../../docs/motion/orbit.mp4?raw=true)**

Watch the close-up at 2.13 seconds for the eclipse and 2.97 seconds for the transit. At 5.6 seconds Luna gets a solo launch. The close-up isolates the same WPF globe drawings in their original order.

[![Shared orbit and robot lineup](../../docs/motion/launches.gif)](../../docs/motion/launches.mp4?raw=true)

**[Launches · 22.4 seconds · MP4](../../docs/motion/launches.mp4?raw=true)**

Terra arrives alone, four models share an orbit, a single robot waves and the whole crew lands.

[![Five-hour reset and temporary boost](../../docs/motion/everyday.gif)](../../docs/motion/everyday.mp4?raw=true)

**[Everyday changes · 12.8 seconds · MP4](../../docs/motion/everyday.mp4?raw=true)**

The reset scatters a few particles. The 2× offer pulses once. Watch the thin line above the chart during refresh, then compare the still announcement.

These are silent, off-screen WPF renders of the synthetic tracks. The videos add chapter titles, close-ups and a progress bar. The GIFs loop. The live lab plays one scene at a time.

## Run

Use Windows 10 build 19041 or newer, the .NET 10 SDK and an interactive Windows session. Run each command from this directory. The first build restores the Windows SDK targeting package.

```powershell
dotnet run --configuration Release
```

With no opt-in, the process prints a disabled message and exits. The flag applies to one invocation only.

```powershell
dotnet run --configuration Release --no-build -- --experimental verify
```

Verification checks the pixel comparison and rejection of empty captures, checks the timing and ranges of all motion tracks, produces repeatable off-screen WPF frames, checks the still fallback, and submits every scene to a Windows Composition desktop target on an unshown window. It checks the layer count after each commit and shuts down its dispatcher queue. The process runs at idle priority. It requires a functioning compositor and fails if the native renderer is unavailable.

To inspect the artwork without displaying a window, `--experimental sheet` emits a PNG data URL containing nine WPF samples on standard output.

## Preview a single scene

Use a dedicated test desktop for visible playback. Replace the renderer and fixture in either example to compare the same scene.

```powershell
dotnet run --configuration Release --no-build -- --experimental preview wpf orbit
```

```powershell
dotnet run --configuration Release --no-build -- --experimental preview composition orbit
```

Each preview opens one normal window, plays once and closes automatically. Close it early with the title bar or Escape when focused. The preview uses a still card when Windows animations are off, the session is remote, or battery saver is on. The title bar identifies a still fallback.

| Fixture | Duration | Sample |
| --- | ---: | --- |
| `planet` / `luna` / `orbit` | 5.6 s | Solo Terra, solo Luna or a shared tilted orbit with transits and eclipses |
| `robot` / `lineup` | 5.6 s | Single robot or four staggered arrivals with waving and blinking |
| `reset` / `boost` | 3.4 s | Five-hour reset with particles or a temporary 2× offer |
| `refresh` | 2.2 s | One pass out and back along the two-DIP strip above a static chart |
| `still` | 3.8 s | Launch caption with no animated layers |

## Inspect frames and resource lifetime

Build once as above. These commands run at idle priority on a separate, inactive Win32 desktop. They never switch the input desktop. `pixels` and `cadence` require a hardware D3D11 device and working visual capture. They target only the lab's own detached visual tree. No screen, window or cursor is captured.

```powershell
dotnet run --configuration Release --no-build -- --experimental preflight
dotnet run --configuration Release --no-build -- --experimental pixels baseline
dotnet run --configuration Release --no-build -- --experimental pixels
dotnet run --configuration Release --no-build -- --experimental cadence orbit
dotnet run --configuration Release --no-build -- --experimental trial isolated composition orbit
dotnet run --configuration Release --no-build -- --experimental lifetime isolated composition orbit
```

- `preflight` reads session display power, power source, saver, remote session status and animation preferences without changing them. Check `conditions.Ready` before scheduling a display trial. This cannot tell whether a desktop has been reserved for testing. Both `pixels` and `cadence` reject an off, dim, unknown or changing display. Discard all output after a nonzero exit.
- `pixels` prints one JSON object per pose and scale. Require exit code zero and 54 rows. A blank image, invalid orbit control or failed capture invalidates the run. The soft edge candidate also checks coverage and color error. See [how to read the samples](NativePlayback.md#pixel-checks).
- `cadence` accepts any moving fixture. It reports visual capture timestamps as gaps, with no bitmap readback. Both detached probes deliberately draw the requested fixture even when a visible preview would use the still fallback.
- `trial` adds process GPU counters and power source to a two-play measurement. Use `composition`, `still`, `wpf` or the windowless `disabled` control with the same fixture. Reject interrupted runs, wrong renderers and partial counters. Check the sample interval before using a value. Only on a dedicated test desktop, substitute `window` for `isolated` to show the windows on the active display.
- Append `baseline` to `pixels`, `cadence <fixture>` or `trial <mode> composition <fixture>` for the original inherited borders. Omit it for soft borders.
- `lifetime` supports only `isolated`. It closes five groups of 12 windows in one process and tracks weak references after a diagnostic collection. Use `still` as a control. The timeout is 90 seconds. Append `extended` for 12 groups of 12, a 21.5-second final rest before diagnostic collection and a 180-second timeout.
- `builds <fixture>` commits 24 detached trees using fresh compositors at 100% scale. Append `shared` to test reusing unanimated solid brushes and linear easing within each renderer. `pixels shared` checks this candidate when a display is on. Ordinary playback uses the original resources.
- [Invoke-DisplayBlock.ps1](Invoke-DisplayBlock.ps1) prints a plan by default. The [display protocol](Validation.md#dedicated-display-protocol) explains how to run one matched block on a reserved machine. Run [Test-DisplayBlock.ps1](Test-DisplayBlock.ps1) to check the ordering and validation logic offline.

## Measure the two renderers

Read [Phase 3 isolated playback](IsolatedPlayback.md) and the earlier [Phase 2 hidden measurements](Measurements.md). Run from a Release build. Each invocation prints one JSON report with counters for its own process.

```powershell
dotnet run --configuration Release --no-build -- --experimental measure hidden wpf orbit
```

Replace `wpf` with `composition`, `still` or `disabled`. Keep the same moving fixture for all four runs. The disabled control waits without creating a window. The still control uses the same caption. Each process waits for two plays with a one-second gap, sampling before and after. Hidden runs never show a window and exercise the requested renderer even on a remote session. An unavailable native renderer fails the hidden run.

For a bounded cleanup test, use `--experimental cancel composition orbit` or `--experimental cancel wpf orbit`. Each creates and closes 100 hidden windows in sequence. The final forced collection is diagnostic only.

To exercise a shown window without displaying it on your input desktop, run the isolated probe.

```powershell
dotnet run --configuration Release --no-build -- --experimental measure isolated composition orbit
```

This creates a separate Win32 desktop for one UI thread and checks that it is inactive before showing either window. It never switches desktops. A failure to establish isolation stops the command. Only accept reports with a successful process exit, `complete` set to true and a single `effective` path matching your request. A visible window style and animation callbacks cannot establish monitor presentation.

For an early-close test, use `--experimental cancel isolated composition orbit`. Replace `composition` with `wpf` or `still` for comparison. Each closes 12 windows after their first WPF content callback and adds a second idle interval past the scene's nominal end. Isolated window measurements respect the animation policy. Isolated commands time out after 45 seconds, except for the longer lifetime tests.

On a **dedicated test desktop only**, substitute `window` for `hidden` to show two normal previews. Check `effective` for a still fallback and `complete` for early closure. Discard interrupted or mixed runs. Only the explicit `preview`, `measure window` and `trial window` commands use normal priority.

## Export the gallery

The lab writes raw BGRA bytes to redirected standard output with `--experimental frames <launches|everyday|orbit> <film|pair>`. It never captures the desktop. Use a binary-safe consumer. The lab has no dependency on an encoder.

| Layout | Dimensions | Frames per second | Launches | Everyday |
| --- | --- | ---: | ---: | ---: |
| `film` | 1280 × 720 | 30 | 672 frames | 384 frames |
| `pair` | 896 × 288 | 10 | 56 frames | 34 frames |

The separate `orbit` reel uses the same dimensions with 672 frames at 60 fps for `film` and 112 frames at 20 fps for `pair`.

For the repository videos, the encoder converted BGRA to BT.709 limited-range YUV 4:2:0 and encoded H.264 at CRF 17 with a 60-frame keyframe interval. Each GIF uses a 192-color palette with no dithering.

## Scope of the comparison

The two renderers share the 900 × 520 DIP stage, static WPF text, chart and background. The moving shapes come from the same deterministic tracks sampled at 30 points per second with linear interpolation. A change of depth layer uses a single step to prevent a half-transparent handover. WPF uses drawing groups and animation clocks. Windows Composition uses shape visuals and compositor keyframes. Playback has no application frame timer. The sample rate describes keyframe spacing. Actual frame delivery needs a separate measurement.

The pixel probe compares selected poses. The cadence and GPU probes cover visual capture intervals and some process-local work. They cannot establish delivered frame rate, total GPU use, startup impact in an integrated app or battery cost. Measure those separately with the same fixture, display scaling and power conditions. The queue and click-through checks use synthetic inputs in the lab. There is no live feed, session listener, multi-display fan-out or installer.

The scene timing and fixture categories follow the [RingBar reference gallery](https://github.com/jernejk/duo-ringbar/blob/c9b36c6e46a5abea53837ef63fbdcd4bd4be2850/docs/changes/2026-12-29/README.md#all-animations). The orbital geometry follows [RingBar's Luna correction](https://github.com/jernejk/duo-ringbar/pull/9). See also Microsoft's [WPF visual layer guide](https://learn.microsoft.com/en-us/windows/uwp/composition/using-the-visual-layer-with-wpf) and [dispatcher queue lifetime requirements](https://learn.microsoft.com/en-us/windows/win32/api/dispatcherqueue/nf-dispatcherqueue-createdispatcherqueuecontroller).
