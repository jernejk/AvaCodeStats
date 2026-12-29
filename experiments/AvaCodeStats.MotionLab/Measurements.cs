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

    record Sample(string Point, double WallMs, double CpuMs, long PrivateBytes, long AllocatedBytes,
        int Handles, uint User, uint Gdi);

    public static bool CanMeasure(string fixture) => fixture != "still" && Fixtures.Names.Contains(fixture);

    public static async Task RunAsync(string mode, string path, string fixture)
    {
        bool cancel = mode == "cancel";
        var scene = Fixtures.Create(fixture);
        using var process = Process.GetCurrentProcess();
        var samples = new List<Sample>();
        var actual = new List<string>();
        var clock = Stopwatch.StartNew();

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
        await Task.Delay(2000);
        SampleNow("beforeFirst");

        bool interrupted = false;
        for (int i = 1; i <= (cancel ? 100 : 2); i++)
        {
            bool checkpoint = !cancel || i is 1 or 10 or 50 or 100;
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
                await Program.PlayAsync(scene, path, visible: mode == "window", Ready, Stopped, cancel);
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
        await Task.Delay(2000);
        SampleNow("afterIdle");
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
            complete = cancel ? actual.Count == 100 : !interrupted && actual.Count == 2,
            samples
        }));
    }
}
