using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace AvaCodeStats.Controls;

/// <summary>A static three-part ring. Its legend and automation name carry the same amounts and shares.</summary>
public sealed class CompositionRing : Control
{
    private IReadOnlyList<(double Amount, Brush Brush)> _parts = [];

    public void SetParts(IReadOnlyList<(double Amount, Brush Brush)> parts, string description)
    {
        _parts = parts;
        AutomationProperties.SetName(this, description);
        ToolTip = description;
        InvalidateVisual();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);

    protected override void OnRender(DrawingContext dc)
    {
        var center = new Point(ActualWidth / 2, ActualHeight / 2);
        var r = Math.Min(center.X, center.Y) - 6;
        if (r <= 0) return;
        var total = _parts.Sum(x => Math.Max(x.Amount, 0));
        dc.DrawEllipse(null, new Pen((Brush)FindResource("TrackBrush"), 10), center, r, r);
        if (total <= 0) return;
        var start = -Math.PI / 2;
        Point At(double angle) => new(center.X + r * Math.Cos(angle), center.Y + r * Math.Sin(angle));
        foreach (var (amount, brush) in _parts)
        {
            if (amount <= 0) continue;
            var pen = new Pen(brush, 10);
            if (amount >= total) { dc.DrawEllipse(null, pen, center, r, r); return; }
            var span = 2 * Math.PI * amount / total;
            var gap = Math.Min(.035, span * .08);
            var geometry = new StreamGeometry();
            using (var context = geometry.Open())
            {
                context.BeginFigure(At(start), false, false);
                context.ArcTo(At(start + span - gap), new Size(r, r), 0,
                    span - gap > Math.PI, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, pen, geometry);
            start += span;
        }
    }
}
