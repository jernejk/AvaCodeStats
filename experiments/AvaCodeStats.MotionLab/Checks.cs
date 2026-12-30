using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AvaCodeStats.MotionLab;

internal static class Checks
{
    static void Require(bool ok, string message)
    {
        if (ok) return;
        Console.Error.WriteLine(message);
        throw new InvalidOperationException();
    }

    static void ValidateKeys(Scene scene, Layer layer)
    {
        float last = -1;
        foreach (var (progress, p) in scene.Keys(layer))
        {
            Require(last < 0 ? progress == 0 : progress > last, $"Invalid timing in {scene.Id}");
            last = progress;
            Require(float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Degrees) &&
                    float.IsFinite(p.Scale) && p.Scale >= 0 && p.Alpha is >= 0 and <= 1,
                    $"Invalid pose in {scene.Id} at {progress}");
        }
        Require(last == 1, $"Missing end key in {scene.Id}");
        foreach (var child in layer.Children) ValidateKeys(scene, child);
    }

    internal static byte[] Pixels(Board board)
    {
        var image = board.Snapshot();
        int stride = image.PixelWidth * 4;
        byte[] bytes = new byte[stride * image.PixelHeight];
        image.CopyPixels(bytes, stride, 0);
        return bytes;
    }

    static void CheckCoverage()
    {
        static byte[] White(params byte[] alpha) => alpha.SelectMany(a => new[] { a, a, a, a }).ToArray();
        var reference = White(128, 255, 255, 128);
        Require(PixelChecks.Compare(reference, reference) == (100, 0), "Identical edges must match.");
        Require(PixelChecks.Compare(White(255, 255, 255, 0), reference) == (71.44, 72.82),
            "Coverage must count partial pixels and premultiplied color.");
        var blank = new byte[reference.Length];
        foreach (var (a, b) in new[] { (blank, reference), (reference, blank), (blank, blank) })
        {
            try { PixelChecks.Compare(a, b); }
            catch (InvalidOperationException) { continue; }
            throw new InvalidOperationException("A blank image must invalidate the run.");
        }
        Console.WriteLine("PASS pixel coverage, premultiplied color and blank-image rejection");
    }

    static void CheckTrialConditions()
    {
        var ac = new TrialConditions("on", "AC", "AC", false, false, true, 0, 0);
        var dc = ac with { Supply = "battery", Line = "battery" };
        Require(ac.Ready && dc.Ready, "A stable local session should be eligible.");
        TrialConditions[] blocked =
        [
            ac with { Display = "off" }, ac with { Display = "dim" }, ac with { Display = "unknown" },
            ac with { Supply = "unknown" }, ac with { Supply = "UPS" }, dc with { Line = "AC" },
            dc with { Saving = true }, ac with { Saving = null }, ac with { Remote = true },
            ac with { Animations = false }, ac with { DisplayChanges = 2 }, dc with { PowerChanges = 2 }
        ];
        Require(blocked.All(b => !b.Ready), "Invalid hardware trial accepted.");
        Console.WriteLine("PASS AC and battery controls, 12 display and power exclusions");
    }

    public static async Task RunAsync()
    {
        var elapsed = Stopwatch.StartNew();
        Console.WriteLine($"Experimental, synthetic only. Runtime {Environment.Version}.");
        bool rejected = false;
        try { IsolatedDesktop.RequireInactive(); }
        catch (InvalidOperationException) { rejected = true; }
        Require(rejected, "An unassigned thread must never pass the isolated desktop guard.");
        Console.WriteLine("PASS isolated desktop guard rejected the ordinary dispatcher");
        CheckCoverage();
        CheckTrialConditions();
        OverlayChecks.Run();
        OrbitChecks.Run();
        var window = new Window { Width = Scene.Width, Height = Scene.Height, ShowInTaskbar = false };
        try
        {
            // An unshown HWND exercises real desktop interop without displaying a surface.
            var hwnd = new WindowInteropHelper(window).EnsureHandle();
            await using var native = new CompositionRenderer();
            native.Attach(hwnd);
            native.SetDpi(1);
            foreach (string id in Fixtures.Names)
            {
                var scene = Fixtures.Create(id);
                Require(scene.Id == id && scene.Seconds is > 0 and <= 6, id);
                var still = scene.Still();
                Require(still.Layers.Length == 0 && still.Title == scene.Title && still.Detail == scene.Detail, id);
                foreach (var layer in scene.Layers) ValidateKeys(scene, layer);
                var board = new Board(scene);
                WpfRenderer.Draw(board.Art, scene, .05f);
                var start = Pixels(board);
                WpfRenderer.Draw(board.Art, scene, 1.2f);
                bool changed = !start.AsSpan().SequenceEqual(Pixels(board));
                Require(changed == (id != "still"), $"Unexpected frame change for {id}");
                WpfRenderer.Draw(board.Art, scene, .05f);
                Require(start.AsSpan().SequenceEqual(Pixels(board)), $"Non-repeatable frame for {id}");
                WpfRenderer.Draw(board.Art, scene);
                Require(board.Art.Children.Count == scene.Layers.Length, id);
                board.Art.Children.Clear();
                await native.DrawAsync(scene).WaitAsync(TimeSpan.FromSeconds(3));
                Require(native.LayerCount == scene.Layers.Length, $"Native layer count for {id}");
                Require(!window.IsVisible && elapsed.Elapsed < TimeSpan.FromSeconds(15), id);
                Console.WriteLine($"PASS {id,-8} WPF frame checks and native commit, {scene.Layers.Length} top-level layers");
            }
        }
        finally { window.Close(); }
        foreach (var path in new[] { "still", "wpf", "composition" })
        {
            bool ready = false, stopped = false;
            await Program.PlayAsync(Fixtures.Create("orbit"), path, Display.Hidden,
                ready: actual =>
                {
                    Require(!ready && actual == path, $"Unexpected renderer for {path}");
                    ready = true;
                },
                stopped: cancelled =>
                {
                    Require(ready && !stopped && cancelled, $"Unexpected close for {path}");
                    stopped = true;
                }, cancelAtReady: true);
            Require(stopped, $"Missing stop for {path}");
            Console.WriteLine($"PASS {path} early close and disposal");
        }
        Console.WriteLine($"PASS hidden session disposed. {elapsed.Elapsed.TotalMilliseconds:F0} ms elapsed.");
    }

    // A self-contained image for inspecting the WPF fixtures in headless environments.
    public static Task SheetAsync()
    {
        const int columns = 3, width = 630, height = 364;
        var sheet = new DrawingVisual();
        using (var dc = sheet.RenderOpen())
        {
            int i = 0;
            foreach (string id in Fixtures.Names)
            {
                var scene = Fixtures.Create(id);
                var board = new Board(scene);
                WpfRenderer.Draw(board.Art, scene, id switch
                {
                    "reset" => 1.7f, "refresh" => .65f, "orbit" => 1.35f, _ => 2.15f
                });
                dc.DrawImage(board.Snapshot(), new Rect(i % columns * width, i / columns * height, width, height));
                i++;
            }
        }
        int rows = (Fixtures.Names.Length + columns - 1) / columns;
        var target = new RenderTargetBitmap(columns * width, height * rows, 96, 96, PixelFormats.Pbgra32);
        target.Render(sheet);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var bytes = new MemoryStream();
        encoder.Save(bytes);
        Console.WriteLine("data:image/png;base64," + Convert.ToBase64String(bytes.ToArray()));
        return Task.CompletedTask;
    }
}
