using System.Windows;
using System.Windows.Media;
using AvaCodeStats.Core;

namespace AvaCodeStats.Views;

internal sealed record Interval(double Start, double End, double Used, bool Early, bool Current, string Label);

internal sealed record ResetTrack(LimitItem Limit, IReadOnlyList<Interval> Bars)
{
    public string Name => Limit.GroupName + " · " + Limit.Title;
    public string Key => Limit.Key.ToString();
    public string Description => Name + "\n" + string.Join("\n", Bars.Select(b => b.Label));

    public static ResetTrack Create(LimitItem item, IEnumerable<ObservedReset> events, DateTimeOffset from, DateTimeOffset now)
    {
        var bars = new List<Interval>();
        var cursor = from;
        void Add(UsageSnapshot s, DateTimeOffset end, bool early, bool current)
        {
            var start = s.PeriodStartUtc > cursor ? s.PeriodStartUtc : cursor;
            if (end <= start || end > now) return;
            var label = $"{start.ToLocalTime():d MMM HH:mm} – {end.ToLocalTime():d MMM HH:mm} · {s.UsedFraction:P0} used · "
                + (current ? "last reading" : early ? "early" : "scheduled");
            bars.Add(new((start - from) / (now - from), (end - from) / (now - from), s.UsedFraction, early, current, label));
            cursor = end;
        }
        foreach (var e in events.OrderBy(e => e.At))
            Add(e.Before, e.At, e.Early, false);
        Add(item.Snapshot, item.Snapshot.TimestampUtc, false, true);
        return new(item, bars);
    }
}

/// <summary>Widths are elapsed time. Empty stretches stay empty. The parent button reads every interval aloud.</summary>
public sealed class ResetStrip : FrameworkElement
{
    public ResetStrip() => DataContextChanged += (_, _) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        if (DataContext is not ResetTrack track || ActualWidth <= 0 || ActualHeight <= 0) return;
        var baseline = (Brush)FindResource("TrackBrush");
        var early = (Brush)FindResource("StatusWarnBrush");
        var current = (Brush)FindResource("HeroBrush");
        dc.DrawRectangle(baseline, null, new Rect(0, ActualHeight - 1, ActualWidth, 1));
        foreach (var bar in track.Bars)
        {
            var x = ActualWidth * bar.Start;
            var width = Math.Max(1, ActualWidth * (bar.End - bar.Start) - 2);
            var h = ActualHeight * Math.Clamp(bar.Used, 0, 1);
            var ink = bar.Current ? current : track.Limit.ProviderBrush;
            dc.DrawRoundedRectangle(baseline, null, new Rect(x, 0, width, ActualHeight), 2, 2);
            dc.DrawRoundedRectangle(ink, null, new Rect(x, ActualHeight - h, width, h), 2, 2);
            if (bar.Early)
                dc.DrawRectangle(early, null, new Rect(Math.Max(0, x + width - 3), 0, 3, ActualHeight));
        }
    }
}
