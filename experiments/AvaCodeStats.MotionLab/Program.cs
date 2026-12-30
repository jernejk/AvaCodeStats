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
        else if (args is [_, "overlay", "isolated"]) action = OverlayProbe.RunAsync;
        else if (args is [_, "preflight"]) action = PreflightAsync;
        else if (args is [_, "pixels"] or [_, "pixels", "baseline" or "shared"])
            action = () => WithDisplayAsync(() => PixelChecks.RunAsync(args[^1] == "baseline", args[^1] == "shared"));
        else if (args is [_, "builds", _] or [_, "builds", _, "shared"] && Fixtures.Names.Contains(args[2]))
            action = () => Measurements.BuildsAsync(args[2], args.Length == 4);
        else if (args is [_, "cadence", _] or [_, "cadence", _, "baseline"] && Measurements.CanMeasure(args[2]))
            action = () => WithDisplayAsync(() => NativeFrames.RunAsync(args[2], args.Length == 4));
        else if (args is [_, "sheet"]) action = Checks.SheetAsync;
        else if (args is [_, "frames", "launches" or "everyday" or "orbit", "film" or "pair"] && Console.IsOutputRedirected)
            action = () => Reels.WriteAsync(args[2], args[3] == "pair");
        else if (args is [_, "preview", "wpf" or "composition", var name] && Fixtures.Names.Contains(name))
            action = () => PlayAsync(Fixtures.Create(name), args[2], Display.Window);
        else if (args is [_, "measure", "hidden" or "isolated" or "window", "disabled" or "still" or "wpf" or "composition", var fixture]
                 && Measurements.CanMeasure(fixture))
            action = () => Measurements.RunAsync(args[2], args[3], fixture);
        else if (args is [_, "trial", "isolated" or "window", "disabled" or "still" or "wpf" or "composition", _]
                     or [_, "trial", "isolated" or "window", "composition", _, "baseline"]
                 && Measurements.CanMeasure(args[4]))
            action = () => Measurements.RunAsync(args[2], args[3], args[4], trial: true, baseline: args.Length == 6);
        else if (args is [_, "cancel", "wpf" or "composition", var scene] && Measurements.CanMeasure(scene))
            action = () => Measurements.RunAsync("cancel", args[2], scene);
        else if (args is [_, "cancel", "isolated", "wpf" or "composition" or "still", var close] && Measurements.CanMeasure(close))
            action = () => Measurements.RunAsync("cancel-isolated", args[3], close);
        else if (args is [_, "lifetime", "isolated", "wpf" or "composition" or "still", _]
                     or [_, "lifetime", "isolated", "wpf" or "composition" or "still", _, "extended"]
                 && Measurements.CanMeasure(args[4]))
            action = () => Measurements.RunAsync("lifetime", args[3], args[4], extended: args.Length == 6);
        else
        {
            Console.Error.WriteLine("Use --experimental verify | sheet | preview <wpf|composition> <fixture>");
            Console.Error.WriteLine("Pipe frames <launches|everyday|orbit> <film|pair> to a BGRA encoder.");
            Console.Error.WriteLine("Measure with --experimental measure <hidden|isolated|window> <disabled|still|wpf|composition> <moving fixture>");
            Console.Error.WriteLine("Stress cleanup with --experimental cancel <wpf|composition> <moving fixture>");
            Console.Error.WriteLine("Or --experimental cancel isolated <still|wpf|composition> <moving fixture>");
            Console.Error.WriteLine("Use --experimental pixels [baseline|shared] or cadence <moving fixture> [baseline]");
            Console.Error.WriteLine("Use --experimental builds <fixture> [shared] for detached construction costs.");
            Console.Error.WriteLine("Use --experimental trial <isolated|window> <disabled|still|wpf|composition> <moving fixture> [baseline for composition]");
            Console.Error.WriteLine("Use --experimental preflight to check the session display and power state.");
            Console.Error.WriteLine("Check click-through and focus with --experimental overlay isolated.");
            Console.Error.WriteLine("Use --experimental lifetime isolated <still|wpf|composition> <moving fixture> [extended]");
            Console.Error.WriteLine(string.Join(" ", Fixtures.Names));
            return 2;
        }

        if (args is not [_, "preview", ..] and not [_, "measure" or "trial", "window", ..])
        {
            using var process = Process.GetCurrentProcess();
            process.PriorityClass = ProcessPriorityClass.Idle;
        }
        int timeout = args[1] != "lifetime" ? 45 : args.Length == 6 ? 180 : 90;
        return args is [_, "measure" or "cancel" or "trial" or "lifetime" or "overlay", "isolated", ..]
            or [_, "pixels" or "cadence" or "builds" or "preflight", ..]
            ? IsolatedDesktop.Run(() => Run(action), timeout) : Run(action);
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
            catch (TrialUnavailableException e)
            {
                Console.Error.WriteLine(e.Message);
                result = 3;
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

    internal static string PowerMode()
    {
        if (!GetSystemPowerStatus(out var power)) return "unknown";
        string source = power.Line switch { 0 => "battery", 1 => "AC", _ => "unknown" };
        return power.Saver == 0 ? source : source + " saver";
    }

    static async Task PreflightAsync()
    {
        IsolatedDesktop.RequireInactive();
        using var display = new DisplayPower();
        await display.WaitAsync();
        bool? battery = GetSystemPowerStatus(out var power) && power.Battery != 255 ? (power.Battery & 128) == 0 : null;
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new { battery, conditions = TrialConditions.Read(display) }));
    }

    static async Task WithDisplayAsync(Func<Task> probe)
    {
        IsolatedDesktop.RequireInactive();
        using var display = new DisplayPower();
        await display.WaitAsync();
        display.RequireDisplay();
        await probe();
        display.RequireDisplay();
    }

    // The hidden probe builds the same scene but never shows a window or changes desktop settings.
    internal static async Task PlayAsync(Scene requested, string path, Display display,
        Action<string>? ready = null, Action<bool>? stopped = null, bool cancelAtReady = false,
        PlaybackSignals? signals = null, bool baseline = false, List<WeakReference>? owners = null)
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
            owners?.Add(new(window));
            signals?.Observe(window);
            board = new Board(scene);
            owners?.Add(new(board));
            window.Content = board;
            if (!visible) new WindowInteropHelper(window).EnsureHandle();
            if (native && scene.Layers.Length > 0)
            {
                renderer = new(baseline);
                owners?.Add(new(renderer));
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
