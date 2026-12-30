using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AvaCodeStats.MotionLab;

// The same static WPF drawing sits behind either set of moving visuals.
internal sealed class Board : FrameworkElement
{
    readonly DrawingGroup paper = new();
    public DrawingGroup Art { get; } = new();

    public Board(Scene scene, bool showLabels = true, bool transparent = false)
    {
        Width = Scene.Width;
        Height = Scene.Height;
        using (var dc = paper.Open()) DrawPaper(dc, scene, showLabels, transparent);
        paper.Freeze();
    }

    public static Color ColorOf(uint c) => Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
    static SolidColorBrush Fill(uint c) => new(ColorOf(c));

    static void DrawPaper(DrawingContext dc, Scene scene, bool showLabels, bool transparent)
    {
        const uint ice = 0xfff1f5ff, smoke = 0xffa2b4ce, rule = 0xff293958;
        void Text(string words, double x, double y, double size, uint color, bool bold = false, bool center = false)
        {
            var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
                bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
            var text = new FormattedText(words, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                face, size, Fill(color), 1);
            dc.DrawText(text, new Point(center ? x - text.Width / 2 : x, y));
        }
        void Panel(Rect rect, double r) =>
            dc.DrawRoundedRectangle(Fill(0xff111b30), new Pen(Fill(rule), 1), rect, r, r);
        void Line(double x1, double y1, double x2, double y2, uint c, double w = 1) =>
            dc.DrawLine(new Pen(Fill(c), w), new(x1, y1), new(x2, y2));

        if (!transparent)
            dc.DrawRectangle(new LinearGradientBrush(ColorOf(0xff172644), ColorOf(0xff090f21), 70),
                null, new Rect(0, 0, Scene.Width, Scene.Height));
        if (scene.Id == "refresh")
        {
            Panel(new(147, 84, 606, 339), 24);
            Line(180, 116, 720, 116, rule, 2);
            Text(scene.Title, 180, 138, 23, ice, true);
            Text(scene.Detail, 180, 174, 14, smoke);
            for (int i = 0; i < 4; i++) Line(180, 224 + i * 45, 720, 224 + i * 45, rule);
            double[] samples = [0, 17, 33, 30, 56, 80, 78, 89, 118, 126];
            for (int i = 1; i < samples.Length; i++)
                Line(180 + 60 * (i - 1), 357 - samples[i - 1], 180 + 60 * i, 357 - samples[i], Fixtures.Mint, 3);
            Text("Mon", 180, 371, 13, smoke);
            Text("Sun", 695, 371, 13, smoke);
        }
        else if (scene.Id is "reset" or "boost")
        {
            Panel(new(270, 207, 360, 74), 37);
            Text(scene.Id == "boost" ? "2×" : "5h", 315, 232, 16, ice, true, true);
            Text(scene.Title, 355, 220, 17, ice, true);
            Text(scene.Detail, 355, 245, 14, smoke);
        }
        else
        {
            bool still = scene.Id == "still";
            double y = still ? 199 : 364;
            Panel(new(242, y, 416, 90), 23);
            Text(scene.Title, 450, y + 13, 22, ice, true, true);
            Text(scene.Detail, 450, y + 49, 15, smoke, center:true);
        }
        if (!showLabels) return;
        Text("AVA   /   MOTION LAB", 30, 24, 13, Fixtures.Mint, true);
        Text("EXPERIMENTAL     •     SAMPLE DATA", 645, 24, 13, smoke, true);
        Text("AvaCodeStats", 30, 479, 14, smoke);
        Text(scene.Id.ToUpperInvariant(), 450, 480, 12, smoke, true, true);
    }

    protected override void OnRender(DrawingContext dc) => Draw(dc);

    public void Draw(DrawingContext dc)
    {
        dc.DrawDrawing(paper);
        dc.DrawDrawing(Art);
    }

    public BitmapSource Snapshot()
    {
        Measure(new Size(Width, Height));
        Arrange(new Rect(0, 0, Width, Height));
        var target = new RenderTargetBitmap(Scene.Width, Scene.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(this);
        target.Freeze();
        return target;
    }
}
