using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.UI.ViewManagement;

namespace AvaCodeStats.MotionLab;

internal enum Display { Hidden, Isolated, Window }

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is not ["--experimental", ..])
        {
            Console.WriteLine("Experimental motion is disabled. No window or renderer started.");
            return args.Length == 0 ? 0 : 2;
        }

        Func<Task> action;
        if (args is [_, "verify"]) action = Checks.RunAsync;
        else if (args is [_, "sheet"]) action = Checks.SheetAsync;
        else if (args is [_, "frames", "launches" or "everyday" or "orbit", "film" or "pair"] && Console.IsOutputRedirected)
            action = () => Reels.WriteAsync(args[2], args[3] == "pair");
        else if (args is [_, "preview", "wpf" or "composition", var name] && Fixtures.Names.Contains(name))
            action = () => PlayAsync(Fixtures.Create(name), args[2], Display.Window);
        else if (args is [_, "measure", "hidden" or "isolated" or "window", "disabled" or "still" or "wpf" or "composition", var fixture]
                 && Measurements.CanMeasure(fixture))
            action = () => Measurements.RunAsync(args[2], args[3], fixture);
        else if (args is [_, "cancel", "wpf" or "composition", var scene] && Measurements.CanMeasure(scene))
            action = () => Measurements.RunAsync("cancel", args[2], scene);
        else if (args is [_, "cancel", "isolated", "wpf" or "composition" or "still", var close] && Measurements.CanMeasure(close))
            action = () => Measurements.RunAsync("cancel-isolated", args[3], close);
        else
        {
            Console.Error.WriteLine("Use --experimental verify | sheet | preview <wpf|composition> <fixture>");
            Console.Error.WriteLine("Pipe frames <launches|everyday|orbit> <film|pair> to a BGRA encoder.");
            Console.Error.WriteLine("Measure with --experimental measure <hidden|isolated|window> <disabled|still|wpf|composition> <moving fixture>");
            Console.Error.WriteLine("Stress cleanup with --experimental cancel <wpf|composition> <moving fixture>");
            Console.Error.WriteLine("Or --experimental cancel isolated <still|wpf|composition> <moving fixture>");
            Console.Error.WriteLine(string.Join(" ", Fixtures.Names));
            return 2;
        }

        if (args is not [_, "preview", ..] and not [_, "measure", "window", ..])
        {
            using var process = Process.GetCurrentProcess();
            process.PriorityClass = ProcessPriorityClass.Idle;
        }
        return args is [_, "measure" or "cancel", "isolated", ..] ? IsolatedDesktop.Run(() => Run(action)) : Run(action);
    }

    static int Run(Func<Task> action)
    {
        int result = 1;
        var dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                await action();
                result = 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine($"Experimental check failed ({e.GetType().Name}, 0x{e.HResult:X8}).");
                Console.Error.WriteLine(e.StackTrace);
            }
            finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal); }
        }));
        Dispatcher.Run();
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PowerStatus
    {
        public byte Line, Battery, Percent, Saver;
        public uint Left, Total;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetSystemPowerStatus(out PowerStatus status);

    static bool AllowMotion() => !SystemParameters.IsRemoteSession &&
        GetSystemPowerStatus(out var power) && power.Saver == 0 && new UISettings().AnimationsEnabled;

    // The hidden probe builds the same scene but never shows a window or changes desktop settings.
    internal static async Task PlayAsync(Scene requested, string path, Display display,
        Action<string>? ready = null, Action<bool>? stopped = null, bool cancelAtReady = false,
        PlaybackSignals? signals = null)
    {
        if (display == Display.Isolated) IsolatedDesktop.RequireInactive();
        bool visible = display != Display.Hidden;
        bool native = path == "composition";
        var scene = path == "still" || (visible && requested.Layers.Length > 0 && !AllowMotion())
            ? requested.Still() : requested;
        var window = new Window
        {
            Title = "AvaCodeStats   /   Experimental motion   /   " + (native ? "Windows Composition" : "WPF"),
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ShowActivated = false,
            ShowInTaskbar = display == Display.Window,
            Background = new SolidColorBrush(Board.ColorOf(Fixtures.Ink))
        };
        using var closed = new CancellationTokenSource();
        window.Closed += (_, _) => closed.Cancel();
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        CompositionRenderer? renderer = null;
        Board? board = null;
        try
        {
            signals?.Observe(window);
            board = new Board(scene);
            window.Content = board;
            if (!visible) new WindowInteropHelper(window).EnsureHandle();
            if (native && scene.Layers.Length > 0)
            {
                renderer = new();
                try
                {
                    renderer.Attach(new WindowInteropHelper(window).EnsureHandle());
                    renderer.SetDpi(VisualTreeHelper.GetDpi(window).DpiScaleX);
                    window.DpiChanged += (_, e) => renderer?.SetDpi(e.NewDpi.DpiScaleX);
                    await renderer.DrawAsync(scene, signals).WaitAsync(TimeSpan.FromSeconds(3));
                }
                catch (Exception e) when (visible && e is COMException or InvalidCastException or NotSupportedException or TimeoutException)
                {
                    Console.Error.WriteLine($"Composition unavailable (0x{e.HResult:X8}). Showing a still card.");
                    await renderer.DisposeAsync();
                    renderer = null;
                    scene = requested.Still();
                    window.Content = board = new Board(scene);
                }
            }
            else WpfRenderer.Draw(board.Art, scene, signals: signals);
            if (scene.Layers.Length == 0) window.Title = "AvaCodeStats   /   Experimental motion   /   Still";
            if (visible)
            {
                if (display == Display.Isolated) IsolatedDesktop.RequireInactive();
                window.Show();
                signals?.CheckWindow(window);
            }
            ready?.Invoke(scene.Layers.Length == 0 ? "still" : path);
            // Match the requested hold time across measured paths, including the still control.
            var hold = Task.Delay(ready == null ? scene.Duration : requested.Duration, closed.Token);
            if (cancelAtReady)
            {
                if (signals != null) await signals.WaitForContentAsync();
                window.Close();
            }
            try { await hold; }
            catch (OperationCanceledException) when (closed.IsCancellationRequested) { }
            if (signals != null && !cancelAtReady) await signals.FinishAsync(scene.Layers.Length > 0, closed.Token);
            if (display == Display.Isolated) IsolatedDesktop.RequireInactive();
            stopped?.Invoke(closed.IsCancellationRequested);
        }
        finally
        {
            board?.Art.Children.Clear();
            try { if (renderer != null) await renderer.DisposeAsync(); }
            finally { if (!closed.IsCancellationRequested) window.Close(); }
        }
    }
}
