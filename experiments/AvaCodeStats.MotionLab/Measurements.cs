using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Threading;

namespace AvaCodeStats.MotionLab;

// Only this process is sampled. No per-frame callback, system trace or screen capture.
internal static class Measurements
{
    [DllImport("user32.dll")]
    static extern uint GetGuiResources(nint process, uint flags);

    [DllImport("kernel32.dll")]
    static extern bool QueryProcessCycleTime(nint process, out ulong cycles);

    record Sample(string Point, double WallMs, double CpuMs, long PrivateBytes, long AllocatedBytes,
        int Handles, uint User, uint Gdi);

    public static bool CanMeasure(string fixture) => fixture != "still" && Fixtures.Names.Contains(fixture);

    public static async Task RunAsync(string mode, string path, string fixture,
        bool trial = false, bool baseline = false)
    {
        bool lifetime = mode == "lifetime";
        bool cancel = lifetime || mode is "cancel" or "cancel-isolated";
        var display = mode switch
        {
            "window" => Display.Window,
            "isolated" or "cancel-isolated" or "lifetime" => Display.Isolated,
            "hidden" or "cancel" => Display.Hidden,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        var windows = new List<PlaybackSignals>();
        var engines = new List<object>();
        var source = trial ? Program.PowerMode() : null;
        var scene = Fixtures.Create(fixture);
        using var process = Process.GetCurrentProcess();
        var samples = new List<Sample>();
        var actual = new List<string>();
        var clock = Stopwatch.StartNew();
        const int burst = 12;
        int count = lifetime ? 5 * burst : cancel ? (display == Display.Isolated ? burst : 100) : 2;
        var owners = lifetime ? new List<WeakReference>() : null;

        async Task<ulong?> IdleAsync()
        {
            if (display != Display.Isolated)
            {
                await Task.Delay(2000);
                return null;
            }
            // Bracket the delay alone. Reading process memory and handle counts costs CPU.
            bool valid = QueryProcessCycleTime(process.Handle, out var before);
            await Task.Delay(5000);
            return valid && QueryProcessCycleTime(process.Handle, out var after) && after >= before
                ? after - before : null;
        }

        void SampleNow(string point)
        {
            process.Refresh();
            samples.Add(new(point, Math.Round(clock.Elapsed.TotalMilliseconds, 3),
                process.TotalProcessorTime.TotalMilliseconds, process.PrivateMemorySize64,
                GC.GetTotalAllocatedBytes(precise: true), process.HandleCount,
                GetGuiResources(process.Handle, 1), GetGuiResources(process.Handle, 0)));
        }

        // Resolve the process counters before the first idle interval.
        SampleNow("warmup");
        await Task.Delay(250);
        SampleNow("beforeIdle");
        var idleCyclesBefore = await IdleAsync();
        SampleNow("beforeFirst");

        bool interrupted = false;
        for (int i = 1; i <= count; i++)
        {
            await using var counters = trial ? new GpuCounters() : null;
            bool checkpoint = lifetime ? i == 1 || i % burst == 0 :
                display == Display.Isolated || !cancel || i is 1 or 10 or 50 or 100;
            void Ready(string effective)
            {
                actual.Add(effective);
                if (checkpoint) SampleNow($"ready{i}");
            }
            void Stopped(bool closed)
            {
                if (cancel && !closed) throw new InvalidOperationException("Cancellation did not reach the window.");
                interrupted = closed;
                if (checkpoint) SampleNow($"stop{i}");
                if (counters != null)
                {
                    var percent = counters.Finish();
                    engines.Add(new { status = percent == null ? "unavailable" : counters.Status, counters.SampleMs, percent });
                }
            }

            if (path == "disabled")
            {
                Ready("disabled");
                await Task.Delay(scene.Duration);
                Stopped(false);
            }
            else
            {
                PlaybackSignals? signals = null;
                if (display != Display.Hidden) windows.Add(signals = new(counters));
                await Program.PlayAsync(scene, path, display, Ready, Stopped, cancel, signals, baseline, owners);
            }
            if (checkpoint) SampleNow($"closed{i}");
            if (cancel)
            {
                await Dispatcher.Yield(DispatcherPriority.Background);
                if (lifetime && i % burst == 0 && i < count)
                {
                    // Let even the last interrupted animation pass its nominal end.
                    await Task.Delay(6500);
                    SampleNow($"rest{i}");
                }
            }
            else if (interrupted) break;
            else if (i == 1)
            {
                await Task.Delay(1000);
                SampleNow("beforeSecond");
            }
        }
        await Task.Delay(500);
        SampleNow("afterSettle");
        var idleCyclesAfter = await IdleAsync();
        SampleNow("afterIdle");
        ulong? idleCyclesLate = null;
        if (lifetime || mode == "cancel-isolated")
        {
            // Even the final interrupted animation has passed its nominal end by this point.
            await Task.Delay(1000);
            SampleNow("beforeLateIdle");
            idleCyclesLate = await IdleAsync();
            SampleNow("afterLateIdle");
        }
        if (cancel)
        {
            // Keep the STA pumping for native finalizers. Separate this diagnostic from normal idle.
            await Task.Run(() =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }).WaitAsync(TimeSpan.FromSeconds(5));
            await Task.Delay(500);
            SampleNow("afterForcedCollection");
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            mode, path, fixture, trial, baseline, source, endSource = trial ? Program.PowerMode() : null,
            engines, plays = actual.Count, effective = actual.Distinct(),
            complete = actual.Count == count && (cancel || !interrupted) &&
                windows.All(w => w.Shown && w.Closed && w.ContentMs.HasValue && !w.TimedOut),
            windows, idleCyclesBefore, idleCyclesAfter, idleCyclesLate,
            observedWrappers = owners?.Count, survivorsAfterCollection = owners?.Count(o => o.IsAlive),
            samples
        }));
    }
}
