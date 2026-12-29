namespace AvaCodeStats.Core;

/// <summary>Drawing and hit testing on a series whose coordinates stay fixed for the life of the chart.</summary>
public sealed class ChartLine(double[] x, double[] y)
{
    // Local clock times can go backwards at a daylight saving transition or after a correction.
    private readonly bool _ordered = IsOrdered(x);

    private static bool IsOrdered(double[] xs)
    {
        for (var i = 1; i < xs.Length; i++)
            if (xs[i] < xs[i - 1]) return false;
        return true;
    }

    /// <summary>Nearest by screen distance. The first in drawing order wins a tie.</summary>
    public double NearestX(double mouse, Func<double, double> pixel)
    {
        double Distance(double v) => Math.Abs(pixel(v) - mouse);
        if (!_ordered) return x.MinBy(Distance);
        var lo = 0;
        var hi = x.Length;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (pixel(x[mid]) < mouse) lo = mid + 1;
            else hi = mid;
        }
        return lo > 0 && (lo == x.Length || Distance(x[lo - 1]) <= Distance(x[lo])) ? x[lo - 1] : x[lo];
    }

    /// <summary>First exact match (before a vertical step), otherwise the last sample before the guide.</summary>
    public int ValueIndex(double at)
    {
        if (!_ordered)
        {
            var exact = Array.IndexOf(x, at);
            return exact >= 0 ? exact : Array.FindLastIndex(x, v => v <= at);
        }
        var lo = 0;
        var hi = x.Length;
        while (lo < hi)
        {
            var mid = lo + (hi - lo) / 2;
            if (x[mid] < at) lo = mid + 1;
            else hi = mid;
        }
        return lo < x.Length && x[lo] == at ? lo : lo - 1;
    }

    /// <summary>
    /// For the stroke only. Keep the entry, both extremes and the exit of each physical pixel column,
    /// in sample order. In particular a reset must not turn into a diagonal across adjacent columns.
    /// </summary>
    public IEnumerable<int> DrawingIndices(double origin, double pixelsPerUnit)
    {
        double Column(int i) => Math.Floor((x[i] - origin) * pixelsPerUnit);
        for (var start = 0; start < x.Length;)
        {
            var column = Column(start);
            var min = start;
            var max = start;
            var next = start + 1;
            while (next < x.Length && Column(next) == column)
            {
                if (y[next] < y[min]) min = next;
                if (y[next] > y[max]) max = next;
                next++;
            }

            yield return start;
            if (min > max) (min, max) = (max, min);
            if (min > start && min < next - 1) yield return min;
            if (max > start && max < next - 1) yield return max;
            if (next - 1 > start) yield return next - 1;
            start = next;
        }
    }
}
