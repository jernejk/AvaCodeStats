using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AvaCodeStats.MotionLab;

// Deterministic WPF frames, never a desktop capture. The encoder consumes one frame at a time.
internal static class Reels
{
    record Shot(string Id, string Label, string Heading, string Description, float Zoom = 1);

    static readonly Shot[] Launches =
    [
        new("planet", "One planet", "A solo\narrival", "Terra takes one lap around\nthe centre ring."),
        new("orbit", "Shared orbit", "One launch,\nfour models", "Luna follows Terra. Astra takes\nthe outer orbit around Sol."),
        new("robot", "One robot", "A quick\nhello", "Watch the arm swing up and\nthe eyes blink on landing."),
        new("lineup", "Full lineup", "Meet\nthe crew", "Four robots arrive a beat apart\nand share one announcement.")
    ];

    static readonly Shot[] Everyday =
    [
        new("reset", "Short reset", "Five hours\nback", "The ring fills. A small burst\nfalls clear of the message.", 1.65f),
        new("boost", "Temporary boost", "Twice the\nallowance", "One pulse highlights the offer.\nThe expiry stays in view.", 1.65f),
        new("refresh", "Chart refresh", "Keep the\nchart still", "Only the thin strip moves\nwhile the next reading loads.", 1.22f),
        new("still", "Reduced motion", "Same news,\nless motion", "The caption carries the whole\nannouncement on its own.", 1.45f)
    ];

    public static Task WriteAsync(string reel, bool pair)
    {
        bool launches = reel == "launches";
        var shots = launches ? Launches : Everyday;
        int width = pair ? 896 : 1280, height = pair ? 288 : 720;
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var frame = new byte[width * height * 4];
        using var output = Console.OpenStandardOutput();
        var page = new DrawingVisual();
        void Send()
        {
            target.Render(page);
            target.CopyPixels(frame, width * 4, 0);
            output.Write(frame);
        }

        if (reel == "orbit")
        {
            Orbit(page, pair, Send);
            return Task.CompletedTask;
        }

        if (pair)
        {
            var scenes = (launches ? new[] { "orbit", "lineup" } : ["reset", "boost"]).Select(Fixtures.Create).ToArray();
            var boards = scenes.Select(s => new Board(s, showLabels: false)).ToArray();
            using (var dc = page.RenderOpen())
            {
                double scale = launches ? 288d / Scene.Height : 1;
                Panel(dc, boards[0], new Rect(0, 0, 448, 288), scale, 0);
                Panel(dc, boards[1], new Rect(448, 0, 448, 288), scale, 0);
                dc.DrawRectangle(Paint(0xff334560), null, new(447, 0, 2, 288));
            }
            for (int i = 0; i < Math.Round(scenes[0].Seconds * 10); i++)
            {
                for (int j = 0; j < scenes.Length; j++) WpfRenderer.Draw(boards[j].Art, scenes[j], i / 10f);
                Send();
            }
            return Task.CompletedTask;
        }

        for (int section = 0; section < shots.Length; section++)
        {
            var scene = Fixtures.Create(shots[section].Id);
            var board = new Board(scene, showLabels: false);
            var progress = new DrawingGroup();
            using (var dc = page.RenderOpen()) Layout(dc, shots, section, board, progress);
            int count = (int)Math.Round(scene.Seconds * 30);
            for (int i = 0; i < count; i++)
            {
                WpfRenderer.Draw(board.Art, scene, i / 30f);
                using (var bar = progress.Open())
                    bar.DrawRoundedRectangle(Paint(Fixtures.Mint), null,
                        new(64 + section * 292, 607, 276d * (i + 1) / count, 4), 2, 2);
                Send();
            }
        }
        return Task.CompletedTask;
    }

    static SolidColorBrush Paint(uint color) => new(Board.ColorOf(color));

    // The close-up reuses just the globe drawings from the wide shot, in the same
    // order. Translate with Terra so the transit and eclipse are easy to inspect.
    static void Orbit(DrawingVisual page, bool pair, Action send)
    {
        int rate = pair ? 20 : 60;
        foreach (bool solo in pair ? new[] { false } : [false, true])
        {
            var scene = Fixtures.Create(solo ? "luna" : "orbit");
            var board = new Board(scene, showLabels: false);
            var detail = new DrawingGroup();
            using (var dc = page.RenderOpen())
            {
                if (pair)
                {
                    Panel(dc, board, new(0, 0, 448, 288), 288d / Scene.Height, 0);
                    dc.DrawRectangle(Paint(0xff0c162b), null, new(448, 0, 448, 288));
                }
                else
                {
                    Header(dc);
                    Text(dc, solo ? "Luna launches alone" : "Luna follows Terra", 63, 104, 30, white, true);
                    Text(dc, solo ? "Tracking Luna" : "Tracking Terra", 825, 112, 22, Fixtures.Mint, true);
                    Panel(dc, board, new(64, 165, 728, 420), 728d / Scene.Width, 24);
                    dc.DrawRoundedRectangle(Paint(0xff0c162b), new Pen(Paint(0xff2d405f), 1),
                        new(824, 165, 392, 420), 24, 24);
                    dc.DrawRectangle(Paint(line), null, new Rect(64, 616, 1152, 4));
                    Text(dc, solo ? "02    /    Solo launch" : "01    /    Shared orbit", 64, 644, 19, white, true);
                    Text(dc, solo ? "On its own, Luna gets the full spotlight." :
                        "Look for Luna crossing in front, then disappearing behind Terra.", 421, 644, 19, muted);
                }
                dc.DrawDrawing(detail);
            }
            int count = (int)Math.Round(scene.Seconds * rate);
            for (int i = 0; i < count; i++)
            {
                float t = (float)i / rate;
                WpfRenderer.Draw(board.Art, scene, t);
                bool Visible(Layer layer) => !layer.At(t).Hidden;
                int Index(Globe body) => Array.FindIndex(scene.Layers, l => l.Body == body && Visible(l));
                int luna = Index(Globe.Luna), terra = Index(Globe.Terra);
                var centre = scene.Layers[solo ? luna : terra].At(t);
                using (var dc = detail.Open())
                {
                    int x = pair ? 672 : 1020, y = pair ? 140 : 369;
                    dc.PushTransform(new TranslateTransform(x, y));
                    dc.PushTransform(new ScaleTransform(1.85, 1.85));
                    dc.PushTransform(new TranslateTransform(-centre.X, -centre.Y));
                    for (int j = 0; j < scene.Layers.Length; j++)
                        if (j == terra || j == luna) dc.DrawDrawing(board.Art.Children[j]);
                    dc.Pop();
                    dc.Pop();
                    dc.Pop();
                    if (!solo)
                    {
                        bool front = luna > terra;
                        Text(dc, front ? "NEAR SIDE" : "FAR SIDE", x - (front ? 43 : 36), pair ? 243 : 521,
                            16, front ? Fixtures.Gold : muted, true);
                    }
                    if (!pair)
                        dc.DrawRectangle(Paint(Fixtures.Mint), null,
                            new Rect(64, 616, 576d * ((solo ? 1 : 0) + (i + 1d) / count), 4));
                }
                send();
            }
        }
    }

    static void Panel(DrawingContext dc, Board board, Rect rect, double scale, int radius)
    {
        var clip = new RectangleGeometry(rect, radius, radius);
        dc.PushClip(clip);
        dc.PushTransform(new TranslateTransform(rect.X + (rect.Width - Scene.Width * scale) / 2,
            rect.Y + (rect.Height - Scene.Height * scale) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        board.Draw(dc);
        dc.Pop();
        dc.Pop();
        dc.Pop();
        if (radius > 0) dc.DrawGeometry(null, new Pen(Paint(0xff2d405f), 1), clip);
    }

    const uint white = 0xfff5f8ff, muted = 0xffadbed6, line = 0xff283950;

    static void Text(DrawingContext dc, string text, int x, int y, int size, uint color, bool bold = false)
    {
        var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
            bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
        dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            face, size, Paint(color), 1), new Point(x, y));
    }

    static void Header(DrawingContext dc)
    {
        dc.DrawRectangle(Paint(0xff090f1d), null, new Rect(0, 0, 1280, 720));
        dc.DrawEllipse(null, new Pen(Paint(Fixtures.Mint), 3), new(81, 62), 16, 16);
        dc.DrawEllipse(null, new Pen(Paint(Fixtures.Gold), 3), new(81, 62), 9, 9);
        Text(dc, "AvaCodeStats", 116, 44, 25, white, true);
        Text(dc, "/   Motion Lab", 293, 46, 23, muted);
        Text(dc, "EXPERIMENTAL    /    WPF    /    SAMPLE DATA", 872, 51, 16, muted, true);
    }

    static void Layout(DrawingContext dc, Shot[] shots, int index, Board board, DrawingGroup progress)
    {
        Header(dc);
        var shot = shots[index];
        Panel(dc, board, new Rect(448, 127, 768, 448), Math.Max(768d / Scene.Width, 448d / Scene.Height) * shot.Zoom, 28);
        Text(dc, (shots == Launches ? "LAUNCHES" : "EVERYDAY") + $"     /     0{index + 1}", 64, 193, 18, Fixtures.Mint, true);
        Text(dc, shot.Heading, 60, 239, 56, white, true);
        Text(dc, shot.Description, 64, 416, 22, muted);
        for (int i = 0; i < shots.Length; i++)
        {
            int x = 64 + i * 292;
            dc.DrawRoundedRectangle(Paint(i < index ? Fixtures.Mint : line), null, new Rect(x, 607, 276, 4), 2, 2);
            Text(dc, shots[i].Label, x, 632, 19, i == index ? white : muted, i == index);
        }
        dc.DrawDrawing(progress);
    }
}
