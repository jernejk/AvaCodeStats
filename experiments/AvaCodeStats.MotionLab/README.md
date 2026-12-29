# AvaCodeStats Motion Lab

**Experimental · disabled by default.** This standalone .NET 10 harness lives outside the AvaCodeStats solution. Running the tray app never starts it. The lab has no project reference to the app, providers or data stores. It uses synthetic artwork, labels and usage values throughout.

## Run

Use Windows 10 build 19041 or newer, the .NET 10 SDK and an interactive Windows session. Run each command from this directory. The first build restores the Windows SDK targeting package.

```powershell
dotnet run --configuration Release
```

With no opt-in, the process prints a disabled message and exits. The flag applies to one invocation only.

```powershell
dotnet run --configuration Release --no-build -- --experimental verify
```

Verification checks the timing and ranges of all motion tracks, produces repeatable off-screen WPF frames, checks the still fallback, and submits every scene to a Windows Composition desktop target on an unshown window. It checks the layer count after each commit and shuts down its dispatcher queue. The process runs at idle priority. It requires a functioning compositor and fails if the native renderer is unavailable.

To inspect the artwork without displaying a window, `--experimental sheet` emits a PNG data URL containing eight WPF samples on standard output.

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
| `planet` / `orbit` | 5.6 s | Single planet or a shared system with a moon and depth changes |
| `robot` / `lineup` | 5.6 s | Single robot or four staggered arrivals with waving and blinking |
| `reset` / `boost` | 3.4 s | Five-hour reset with particles or a temporary 2× offer |
| `refresh` | 2.2 s | One pass out and back along the two-DIP strip above a static chart |
| `still` | 3.8 s | Launch caption with no animated layers |

## Scope of the comparison

The two renderers share the 900 × 520 DIP stage, static WPF text, chart and background. The moving shapes come from the same deterministic tracks sampled at 30 points per second with linear interpolation. WPF uses drawing groups and animation clocks. Windows Composition uses shape visuals and compositor keyframes. Playback has no application frame timer. The sample rate describes keyframe spacing. Actual frame delivery needs a separate measurement.

The checks validate WPF pixels and native scene submission. They cannot establish native pixel parity, delivered frame rate, GPU usage, startup impact in an integrated app or battery cost. Measure those separately with the same fixture, display scaling and power conditions. The harness has no launch feed, event queue, notification hooks, click-through overlay, display fan-out or installer.

The scene timing and fixture categories follow the [RingBar reference gallery](https://github.com/jernejk/duo-ringbar/blob/0d78a3a46a2bd55b04c85dac7e4f3023859f3ade/docs/changes/2026-12-29/README.md#all-animations). See also Microsoft's [WPF visual layer guide](https://learn.microsoft.com/en-us/windows/uwp/composition/using-the-visual-layer-with-wpf) and [dispatcher queue lifetime requirements](https://learn.microsoft.com/en-us/windows/win32/api/dispatcherqueue/nf-dispatcherqueue-createdispatcherqueuecontroller).
