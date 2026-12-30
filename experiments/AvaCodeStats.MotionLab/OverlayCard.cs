using System.Windows;
using System.Windows.Media;

namespace AvaCodeStats.MotionLab;

internal sealed class OverlayCard : FrameworkElement
{
    readonly Board board;
    readonly Scene scene;
    readonly Rect crop;
    public bool Corner { get; }
    public Size Nominal { get; }
    public Rect Caption { get; }
    public bool Animated => scene.Layers.Length > 0;

    public OverlayCard(string fixture, bool still)
    {
        if (fixture is "refresh" or "still") throw new ArgumentException("Expected a celebration.");
        var original = Fixtures.Create(fixture);
        Corner = fixture is "reset" or "boost";
        // Keep the small icon and both lines of text even when motion is off.
        scene = !still ? original : Corner ? original with { Layers = [] } : original.Still();
        board = new Board(scene, showLabels: false, transparent: true);
        // Falling reset particles can travel left of the pill by about 125 DIPs.
        crop = fixture == "reset" && !still ? new(130, 190, 522, 292)
            : Corner ? new(248, 190, 404, 108)
            : still ? new(220, 182, 460, 124) : new(0, 0, Scene.Width, Scene.Height);
        Nominal = !Corner && !still ? new(720, 416) : crop.Size;
        Caption = Corner ? new(270, 207, 360, 74) : new(242, still ? 199 : 364, 416, 90);
    }

    public void SetPose(float? seconds) => WpfRenderer.Draw(board.Art, scene, seconds);
    public (Matrix Transform, double Opacity)[] Sample() =>
        board.Art.Children.OfType<DrawingGroup>().Select(g => (g.Transform.Value, g.Opacity)).ToArray();

    public void Clear() => board.Art.Children.Clear();

    public Rect CaptionBounds(Rect target) => new(
        target.X + (Caption.X - crop.X) * target.Width / crop.Width,
        target.Y + (Caption.Y - crop.Y) * target.Height / crop.Height,
        Caption.Width * target.Width / crop.Width, Caption.Height * target.Height / crop.Height);

    public void Draw(DrawingContext dc, Rect target)
    {
        dc.PushClip(new RectangleGeometry(target));
        dc.PushTransform(new TranslateTransform(target.X, target.Y));
        dc.PushTransform(new ScaleTransform(target.Width / crop.Width, target.Height / crop.Height));
        dc.PushTransform(new TranslateTransform(-crop.X, -crop.Y));
        board.Draw(dc);
        dc.Pop();
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    protected override void OnRender(DrawingContext dc) => Draw(dc, new Rect(RenderSize));
}

// Screen and work area are physical pixels. Only sizes and padding start in DIPs.
// When an anchor disappears, re-evaluate against the remaining primary display.
internal readonly record struct OverlayDisplay(Rect Screen, Rect Work, double Scale)
{
    public static OverlayDisplay Select(IReadOnlyList<OverlayDisplay> displays, Point anchor)
    {
        if (displays.Count == 0) throw new ArgumentException("No display.");
        foreach (var display in displays)
        {
            var r = display.Screen;
            if (anchor.X >= r.Left && anchor.X < r.Right && anchor.Y >= r.Top && anchor.Y < r.Bottom)
                return display;
        }
        return displays[0];
    }

    public Rect Place(OverlayCard card)
    {
        int gap = (int)Math.Ceiling(16 * Scale);
        double width = Work.Width - 2 * gap, height = Work.Height - 2 * gap;
        var size = card.Nominal;
        double zoom = Math.Min(Scale, Math.Min(width / size.Width, height / size.Height));
        if (zoom <= 0) return Rect.Empty;
        double w = Math.Floor(size.Width * zoom), h = Math.Floor(size.Height * zoom);
        if (w < 1 || h < 1) return Rect.Empty;
        return new Rect(card.Corner ? Work.Right - gap - w : Work.X + Math.Floor((Work.Width - w) / 2),
            card.Corner ? Work.Top + gap : Work.Y + Math.Floor((Work.Height - h) / 2), w, h);
    }
}
