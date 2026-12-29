namespace AvaCodeStats.Core.Tests;

public class ChartLineTests
{
    [Fact]
    public void Dense_columns_keep_endpoints_extrema_and_reset_direction()
    {
        double[] x = [10, 10.1, 10.2, 10.2, 10.3, 10.4, 10.5, 10.6, 10.7, 10.8, 10.9, 11];
        double[] y = [30, 45, 100, 0, 5, 7, 15, -5, 50, 25, 30, 34];
        var line = new ChartLine(x, y);
        Assert.Equal([0, 2, 3, 5, 6, 7, 8, 10, 11], line.DrawingIndices(10, 2));
        Assert.Equal([0, 2, 7, 10, 11], line.DrawingIndices(10, 1));
        Assert.Equal(2, line.ValueIndex(10.2));
        Assert.Equal(3, line.ValueIndex(10.25));
        Assert.Equal(4, line.ValueIndex(10.3)); // hidden in the stroke, still a tooltip target
    }

    [Fact]
    public void Flat_columns_do_not_duplicate_points()
    {
        Assert.Empty(new ChartLine([], []).DrawingIndices(0, 1));
        Assert.Equal([0, 3, 4], new ChartLine([1, 1, 1, 1, 2], [5, 5, 5, 5, 5]).DrawingIndices(0, 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hover_matches_full_scan_even_across_repeated_times_and_clock_changes(bool clockChange)
    {
        double[] x = [1, 1, 3, 4, 4, 5, 6, 8, 8];
        if (clockChange) x[5] = 2;
        var line = new ChartLine(x, new double[x.Length]);
        static double Pixel(double v) => 10 + v * 2;
        for (double at = 0; at <= 10; at += 0.125)
        {
            var exact = Array.IndexOf(x, at);
            Assert.Equal(exact >= 0 ? exact : Array.FindLastIndex(x, v => v <= at), line.ValueIndex(at));
            Assert.Equal(x.MinBy(v => Math.Abs(Pixel(v) - Pixel(at))), line.NearestX(Pixel(at), Pixel));
        }
    }
}
