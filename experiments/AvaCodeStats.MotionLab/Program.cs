using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Windows.UI.ViewManagement;

namespace AvaCodeStats.MotionLab;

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
        else if (args is [_, "frames", "launches" or "everyday", "film" or "pair"] && Console.IsOutputRedirected)
            action = () => Reels.WriteAsync(args[2] == "launches", args[3] == "pair");
        else if (args is [_, "preview", "wpf" or "composition", var name] && Fixtures.Names.Contains(name))
            action = () => PreviewAsync(Fixtures.Create(name), args[2] == "composition");
        else
        {
            Console.Error.WriteLine("Use --experimental verify | sheet | preview <wpf|composition> <fixture>");
            Console.Error.WriteLine("Pipe frames <launches|everyday> <film|pair> to a BGRA encoder.");
            Console.Error.WriteLine(string.Join(" ", Fixtures.Names));
            return 2;
        }

        if (args[1] != "preview") Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Idle;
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

    // Preview is deliberately an ordinary, single-play window. There is no tray or desktop overlay.
    static async Task PreviewAsync(Scene requested, bool native)
    {
        var scene = requested.Layers.Length == 0 || AllowMotion() ? requested : requested.Still();
        var window = new Window
        {
            Title = "AvaCodeStats   /   Experimental motion   /   " + (native ? "Windows Composition" : "WPF"),
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ShowActivated = false,
            Background = new SolidColorBrush(Board.ColorOf(Fixtures.Ink))
        };
        using var closed = new CancellationTokenSource();
        window.Closed += (_, _) => closed.Cancel();
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) window.Close(); };
        CompositionRenderer? renderer = null;
        var board = new Board(scene);
        window.Content = board;
        try
        {
            if (native && scene.Layers.Length > 0)
            {
                renderer = new();
                try
                {
                    renderer.Attach(new WindowInteropHelper(window).EnsureHandle());
                    renderer.SetDpi(VisualTreeHelper.GetDpi(window).DpiScaleX);
                    window.DpiChanged += (_, e) => renderer?.SetDpi(e.NewDpi.DpiScaleX);
                    await renderer.DrawAsync(scene).WaitAsync(TimeSpan.FromSeconds(3));
                }
                catch (Exception e) when (e is COMException or InvalidCastException or NotSupportedException or TimeoutException)
                {
                    Console.Error.WriteLine($"Composition unavailable (0x{e.HResult:X8}). Showing a still card.");
                    await renderer.DisposeAsync();
                    renderer = null;
                    scene = requested.Still();
                    window.Content = new Board(scene);
                }
            }
            else WpfRenderer.Draw(board.Art, scene);
            if (scene.Layers.Length == 0) window.Title = "AvaCodeStats   /   Experimental motion   /   Still";
            window.Show();
            try { await Task.Delay(scene.Duration, closed.Token); }
            catch (OperationCanceledException) when (closed.IsCancellationRequested) { }
        }
        finally
        {
            board.Art.Children.Clear();
            if (renderer != null) await renderer.DisposeAsync();
            if (!closed.IsCancellationRequested) window.Close();
        }
    }
}
