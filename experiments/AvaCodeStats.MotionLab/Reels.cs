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

    public static Task WriteAsync(bool launches, bool pair)
    {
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

    static void Layout(DrawingContext dc, Shot[] shots, int index, Board board, DrawingGroup progress)
    {
        const uint white = 0xfff5f8ff, muted = 0xffadbed6, line = 0xff283950;
        void Text(string text, int x, int y, int size, uint color, bool bold = false)
        {
            var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
                bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
            dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                face, size, Paint(color), 1), new Point(x, y));
        }
        dc.DrawRectangle(Paint(0xff090f1d), null, new Rect(0, 0, 1280, 720));
        dc.DrawEllipse(null, new Pen(Paint(Fixtures.Mint), 3), new(81, 62), 16, 16);
        dc.DrawEllipse(null, new Pen(Paint(Fixtures.Gold), 3), new(81, 62), 9, 9);
        Text("AvaCodeStats", 116, 44, 25, white, true);
        Text("/   Motion Lab", 293, 46, 23, muted);
        Text("EXPERIMENTAL    /    WPF    /    SAMPLE DATA", 872, 51, 16, muted, true);
        var shot = shots[index];
        Panel(dc, board, new Rect(448, 127, 768, 448), Math.Max(768d / Scene.Width, 448d / Scene.Height) * shot.Zoom, 28);
        Text((shots == Launches ? "LAUNCHES" : "EVERYDAY") + $"     /     0{index + 1}", 64, 193, 18, Fixtures.Mint, true);
        Text(shot.Heading, 60, 239, 56, white, true);
        Text(shot.Description, 64, 416, 22, muted);
        for (int i = 0; i < shots.Length; i++)
        {
            int x = 64 + i * 292;
            dc.DrawRoundedRectangle(Paint(i < index ? Fixtures.Mint : line), null, new Rect(x, 607, 276, 4), 2, 2);
            Text(shots[i].Label, x, 632, 19, i == index ? white : muted, i == index);
        }
        dc.DrawDrawing(progress);
    }
}
