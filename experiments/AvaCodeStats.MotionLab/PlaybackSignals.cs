using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AvaCodeStats.MotionLab;

// Window and animation callbacks only. None of these is a monitor presentation timestamp.
internal sealed class PlaybackSignals(GpuCounters? counters = null)
{
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    static extern bool IsWindow(nint window);

    nint shownHandle;
    readonly long start = Stopwatch.GetTimestamp();
    readonly TaskCompletionSource rendered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly TaskCompletionSource animation = new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool observingClock;

    double ElapsedMs => Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds, 2);
    public bool Shown { get; private set; }
    public bool Closed { get; private set; }
    public bool SourceDisposed { get; private set; }
    public bool WindowGone { get; private set; }
    public bool DpiChanged { get; private set; }
    public double DpiScale { get; private set; }
    public double? ContentMs { get; private set; }
    public double? AnimationMs { get; private set; }
    public bool TimedOut { get; private set; }

    public void Observe(Window window)
    {
        window.SourceInitialized += (_, _) =>
        {
            var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            if (source != null) source.Disposed += (_, _) => SourceDisposed = true;
        };
        window.DpiChanged += (_, _) => DpiChanged = true;
        window.ContentRendered += (_, _) =>
        {
            if (ContentMs != null) return;
            ContentMs = ElapsedMs;
            counters?.Begin();
            rendered.TrySetResult();
        };
        window.Closed += (_, _) => Closed = true;
    }

    public void CheckWindow(Window window)
    {
        shownHandle = new WindowInteropHelper(window).Handle;
        Shown = window.IsVisible && IsWindowVisible(shownHandle);
        DpiScale = VisualTreeHelper.GetDpi(window).DpiScaleX;
    }

    // Source.Disposed precedes resource release. Check our own HWND again on
    // the creating STA as soon as close returns, before starting another play.
    public void CheckClosed()
    {
        WindowGone = shownHandle != 0 && !IsWindow(shownHandle);
        shownHandle = 0;
    }

    // Every WPF timeline covers the full scene. Observe one rather than every property.
    public void ObserveClock(Timeline clock)
    {
        if (observingClock) return;
        observingClock = true;
        clock.Completed += (_, _) => AnimationCompleted();
    }

    public void AnimationCompleted()
    {
        AnimationMs ??= ElapsedMs;
        animation.TrySetResult();
    }

    public Task WaitForContentAsync() => rendered.Task.WaitAsync(TimeSpan.FromSeconds(1));
    internal Task AnimationDone => animation.Task;

    public async Task FinishAsync(bool animated, CancellationToken closed)
    {
        var done = animated ? Task.WhenAll(rendered.Task, animation.Task) : rendered.Task;
        try { await done.WaitAsync(TimeSpan.FromSeconds(1), closed); }
        catch (TimeoutException) { TimedOut = true; }
        catch (OperationCanceledException) when (closed.IsCancellationRequested) { }
    }
}
