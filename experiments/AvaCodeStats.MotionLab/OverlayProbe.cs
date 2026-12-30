using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace AvaCodeStats.MotionLab;

internal static class OverlayProbe
{
    [StructLayout(LayoutKind.Sequential)]
    readonly record struct PointPx(int X, int Y);

    [DllImport("user32.dll")]
    static extern nint WindowFromPoint(PointPx point);
    [DllImport("user32.dll")]
    static extern nint GetActiveWindow();
    [DllImport("user32.dll")]
    static extern nint GetFocus();
    [DllImport("user32.dll")]
    static extern nint SetFocus(nint window);
    [DllImport("user32.dll")]
    static extern int GetWindowLongW(nint window, int field);
    [DllImport("user32.dll", SetLastError = true)]
    static extern int SetWindowLongW(nint window, int field, int value);
    [DllImport("user32.dll")]
    static extern bool IsWindow(nint window);
    [DllImport("user32.dll")]
    static extern bool IsWindowEnabled(nint window);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(nint window);
    const int ExStyle = -20, Topmost = 8, NoActivate = 0x08000000, Tool = 0x80, Pass = 0x20, Layered = 0x80000;

    [StructLayout(LayoutKind.Sequential)]
    struct Bounds { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetWindowRect(nint window, out Bounds bounds);

    static Rect ReadBounds(nint hwnd)
    {
        if (!GetWindowRect(hwnd, out var b)) throw new Win32Exception();
        return new Rect(b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top);
    }

    static void Require(bool passed, string check)
    {
        if (passed) return;
        Console.Error.WriteLine($"Overlay check failed: {check}.");
        throw new InvalidOperationException();
    }

    static Window Host(Rect area, double scale) => new()
    {
        ShowInTaskbar = false, ShowActivated = false, WindowStyle = WindowStyle.None,
        ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.Manual,
        Left = area.X / scale, Top = area.Y / scale,
        Width = area.Width / scale, Height = area.Height / scale
    };

    static void PassThrough(nint window, bool enabled)
    {
        IsolatedDesktop.RequireInactive();
        int style = GetWindowLongW(window, ExStyle) | NoActivate | Tool;
        if ((style & Layered) == 0) throw new InvalidOperationException("Expected a layered window.");
        int requested = enabled ? style | Pass : style & ~Pass;
        if (SetWindowLongW(window, ExStyle, requested) == 0 && Marshal.GetLastPInvokeError() != 0)
            throw new Win32Exception();
        Require(GetWindowLongW(window, ExStyle) == requested, "extended styles");
    }

    static async Task CheckTargets(PointPx[] points, nint target, string check)
    {
        IsolatedDesktop.RequireInactive();
        bool Matches() => points.All(p => WindowFromPoint(p) == target);
        Require(Matches(), check);
        Require(await IsolatedDesktop.ObserveAsync(Matches), check + " from other thread");
    }

    public static async Task RunAsync()
    {
        IsolatedDesktop.RequireInactive();
        var back = Host(new Rect(0, 0, Math.Min(820, SystemParameters.WorkArea.Width),
            Math.Min(552, SystemParameters.WorkArea.Height)), 1);
        back.Background = Brushes.MidnightBlue;
        var reports = new List<object>();
        nint owner = 0;
        try
        {
            IsolatedDesktop.RequireInactive();
            back.Show();
            owner = new WindowInteropHelper(back).Handle;
            IsolatedDesktop.RequireInactive();
            SetFocus(owner);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var area = ReadBounds(owner);
            double scale = GetDpiForWindow(owner) / 96d;
            var display = new OverlayDisplay(area, area, scale);
            CheckFocus(owner);
            foreach (var fixture in Fixtures.Names.Where(id => id is not ("refresh" or "still")))
            foreach (var policy in new[] { Presentation.Normal, Presentation.ReducedMotion })
            {
                var queue = new CelebrationQueue();
                queue.Offer(1, fixture, 0);
                var play = queue.Advance(0, policy) ?? throw new InvalidOperationException();
                Require(play.Still == (policy == Presentation.ReducedMotion), "requested policy");
                var target = await CheckCardAsync(owner, display, queue, play);
                reports.Add(new { fixture, still = play.Still, scale, width = target.Width, height = target.Height });
            }
        }
        finally { back.Close(); }
        Require(!IsWindow(owner), "underlay cleanup");
        Console.WriteLine(JsonSerializer.Serialize(new { reports, queriesPerPoint = 2, captionPoints = 3 }));
    }

    static void CheckFocus(nint owner) =>
        Require(GetActiveWindow() == owner && GetFocus() == owner, "underlying keyboard focus");

    static async Task<Rect> CheckCardAsync(nint owner, OverlayDisplay display,
        CelebrationQueue queue, CelebrationQueue.Play play)
    {
        var card = new OverlayCard(play.Fixture, play.Still);
        card.SetPose(play.Fixture switch { "reset" => 1.55f, "boost" => 1.1f, _ => 2.2f });
        var target = display.Place(card);
        Require(!target.IsEmpty, "room for overlay");
        var overlay = Host(target, display.Scale);
        overlay.AllowsTransparency = true;
        overlay.Topmost = true;
        overlay.Background = Brushes.Transparent;
        overlay.Content = card;
        var signals = new PlaybackSignals();
        signals.Observe(overlay);
        var label = card.CaptionBounds(target);
        var points = new[] { .23, .5, .77 }.Select(f => new PointPx(
            (int)(label.X + label.Width * f), (int)(label.Y + label.Height / 2))).ToArray();
        try
        {
            var handle = new WindowInteropHelper(overlay).EnsureHandle();
            PassThrough(handle, false);
            await CheckTargets(points, owner, "bare underlay");
            IsolatedDesktop.RequireInactive();
            overlay.Show();
            signals.CheckWindow(overlay);
            await signals.WaitForContentAsync();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            CheckFocus(owner);
            var bounds = ReadBounds(handle);
            Require(signals.Shown && signals.DpiScale == display.Scale && bounds == target &&
                display.Work.Contains(bounds), "visible with correct physical bounds");
            await CheckTargets(points, handle, "opaque control");
            await CheckTargets([new((int)bounds.Left + 2, (int)bounds.Top + 2)], owner, "clear margin");
            PassThrough(handle, true);
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            // A hidden, disabled or moved window could give a false positive.
            void CheckOverlay()
            {
                const int required = Topmost | Pass | Tool | NoActivate | Layered;
                Require((GetWindowLongW(handle, ExStyle) & required) == required, "click-through styles");
                Require(IsWindowVisible(handle) && IsWindowEnabled(handle) && ReadBounds(handle) == target,
                    "visible and enabled over the same points");
            }
            CheckOverlay();
            await CheckTargets(points, owner, "click-through");
            Require(card.Animated != play.Still, "requested motion policy");
            if (card.Animated)
            {
                card.SetPose(null);
                var start = card.Sample();
                // WPF can throttle animation ticks on a non-input desktop.
                // Wait for a change in a live animated property, not a target FPS.
                for (int i = 0; i < 15 && card.Sample().SequenceEqual(start); i++)
                    await Task.Delay(100);
                Require(!card.Sample().SequenceEqual(start), $"moving {play.Fixture}");
                await CheckTargets(points, owner, "animated click-through");
            }
            IsolatedDesktop.RequireInactive();
            CheckOverlay();
            CheckFocus(owner);
            Require(queue.Advance(1, Presentation.FullScreen) == null, "cancel during playback");
        }
        finally
        {
            queue.Complete(play.Token);
            try { card.Clear(); }
            finally { overlay.Close(); }
            signals.CheckClosed();
        }
        Require(!signals.DpiChanged && signals.Closed && signals.SourceDisposed && signals.WindowGone,
            "stable scale and handle cleanup");
        CheckFocus(owner);
        await CheckTargets(points, owner, "restored underlay");
        return target;
    }
}
