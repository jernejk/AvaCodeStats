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

    public static async Task RunAsync(string mode, string path, string fixture)
    {
        bool cancel = mode is "cancel" or "cancel-isolated";
        var display = mode switch
        {
            "window" => Display.Window,
            "isolated" or "cancel-isolated" => Display.Isolated,
            "hidden" or "cancel" => Display.Hidden,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        var windows = new List<PlaybackSignals>();
        var scene = Fixtures.Create(fixture);
        using var process = Process.GetCurrentProcess();
        var samples = new List<Sample>();
        var actual = new List<string>();
        var clock = Stopwatch.StartNew();
        int count = cancel ? (display == Display.Isolated ? 12 : 100) : 2;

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
            bool checkpoint = display == Display.Isolated || !cancel || i is 1 or 10 or 50 or 100;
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
                if (display != Display.Hidden) windows.Add(signals = new());
                await Program.PlayAsync(scene, path, display, Ready, Stopped, cancel, signals);
            }
            if (checkpoint) SampleNow($"closed{i}");
            if (cancel) await Dispatcher.Yield(DispatcherPriority.Background);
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
        if (mode == "cancel-isolated")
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
            mode, path, fixture, plays = actual.Count, effective = actual.Distinct(),
            complete = actual.Count == count && (cancel || !interrupted) &&
                windows.All(w => w.Shown && w.Closed && w.ContentMs.HasValue && !w.TimedOut),
            windows, idleCyclesBefore, idleCyclesAfter, idleCyclesLate,
            samples
        }));
    }
}
