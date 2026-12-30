using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Theming;
using AvaCodeStats.Tray;
using AvaCodeStats.Views;

namespace AvaCodeStats.Demo;

/// <summary>Record only the off-screen sample window. Each cut is a settled WPF view with an open caption.</summary>
internal sealed class FeatureVideo(MainWindow window)
{
    private readonly FrameworkElement _root = (FrameworkElement)window.Content;
    private readonly List<(byte[] Png, int Seconds)> _shots = [];

    internal static async Task RecordAsync(string path, AppHost host, MainWindow window, UsageSnapshot week)
    {
        if (!host.ReadOnly || !path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("The demo needs a read-only sample window and an MP4 destination.");
        if (File.Exists(path)) throw new IOException("Choose a new output file for the walkthrough.");

        var film = new FeatureVideo(window);
        var limits = (LimitsPage)window.CurrentPage!;
        await limits.Activity.Ready;
        await Settle();
        var panel = limits.Descendants<ResetPanel>().Single(p => p.IsVisible);
        film.Cut(4, "Limits", "Can I start a heavy Codex run?",
            "There’s 91% left for the week, but only 22% left in the five-hour window.",
            new Rect(0, 0, film._root.ActualWidth, film.Bounds(panel).Top));

        limits.OpenResets.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var resets = (ResetsPage)window.CurrentPage!;
        await resets.Ready;
        await Settle();
        var history = film.Bounds(resets.History);
        var start = film.Bounds(resets.Month).Top - 14;
        film.Cut(5, "Resets", "Look back over 30 days",
            "Each block spans one quota window. The amber line marks an early reset.",
            new Rect(history.Left - 16, start, history.Width + 32, history.Bottom + 6 - start));

        resets.EarlyOnly.IsChecked = true;
        await Settle();
        if (resets.Rows.Items.Count != 1) throw new InvalidOperationException("Expected one early reset.");
        film.Cut(5, "Resets", "Codex reset two days early",
            "Select Early only. The local readings show weekly usage fell from 56.2% to 9.0%.",
            Rect.Union(film.Bounds(Card(resets.Rows), 8), film.Bounds(Card(resets.Upcoming), 8)));

        window.Navigate("news");
        var news = (NewsPage)window.CurrentPage!;
        await news.Ready;
        await Settle();
        var sources = film.Bounds(news.Sources);
        film.Cut(4, "News", "Choose what to follow",
            "All three feeds are opt-in. You can pause them for an hour and keep local history running.",
            new Rect(sources.Left - 16, 0, sources.Width + 32, film.Bounds(news.Detail).Bottom + 8));

        news.Descendants<ScrollViewer>().First().ScrollToEnd();
        await Settle();
        film.Cut(6, "News", "Which announcement matches the reset?",
            "The automatic post lines up with the drop. A manual grant stays separate.",
            Rect.Union(film.Bounds(Card(news.Posts), 10), film.Bounds(Card(news.Stories), 10)));

        host.Settings.ThemeMode = "dark";
        ThemeService.Apply(host.Settings);
        window.Navigate("limits");
        await limits.Activity.Ready;
        await Settle();
        panel = limits.Descendants<ResetPanel>().Single(p => p.IsVisible);
        if (!panel.Normal.Text.Contains("0.55") || !panel.Early.Text.Contains("3.25"))
            throw new InvalidOperationException("Unexpected sample rates.");
        panel.Expand.IsChecked = true;
        panel.Extra.Value = 0;
        await Settle();
        var budget = film.Bounds((FrameworkElement)limits.Groups.ContainerFromElement(panel));
        budget.Inflate(12, 4);
        film.Cut(6, "Limits", "Two trackers picked up the same post",
            "The normal rate is 0.55% per hour. A reset in 28 hours would allow 3.25% per hour.", budget);
        panel.Extra.Value = 40;
        await Settle();
        if (!panel.Miss.Text.Contains("45.3")) throw new InvalidOperationException("Unexpected reserve.");
        film.Cut(6, "Limits", "What if the early reset never comes?",
            "Set the slider to 40% to keep 45.3% in reserve, about 8% per day until the usual reset.", budget);

        window.Navigate("burn");
        var burn = (BurnPage)window.CurrentPage!;
        await burn.Drawing;
        await Settle();
        var picker = film.Bounds(burn.Picker);
        var overview = film.Bounds(burn.Overview);
        var status = film.Bounds(burn.HistoryStatus);
        film.Cut(4, "Burn", "Start with every limit in the profile",
            "Open Burn for the overview, then choose a single quota to inspect its pace.",
            new Rect(overview.Left - 12, status.Top - 5, overview.Width + 24,
                film.Bounds(Card(burn.OvChart)).Bottom + 14 - status.Top));

        var now = DateTimeOffset.UtcNow;
        var measured = week with { TimestampUtc = now, PeriodStartUtc = now.AddHours(-40), PeriodEndUtc = now.AddHours(128), Used = 24 };
        host.Collector.Store.Add(measured);
        host.Collector.LoadFromHistory();
        var forecast = host.News(now);
        host.StartReadOnly(forecast);
        window.ShowBurn(measured.Key);
        await burn.Drawing;
        await Settle();
        var measuredPanel = burn.Descendants<ResetPanel>().Single(p => p.IsVisible);
        if (!measuredPanel.Observed.Text.Contains("0.60"))
            throw new InvalidOperationException("Unexpected observed rate.");
        var quota = film.Bounds(Card(burn.Kpis), 10);
        film.Cut(5, "Burn", "Check the measured rate",
            "In this sample, 24% used in 40 hours works out to 0.60% per hour.",
            new Rect(quota.Left, picker.Top - 12, quota.Width, quota.Bottom + 12 - picker.Top));

        host.StartReadOnly(forecast with { Signal = forecast.Signal! with { Conflict = true } });
        burn.Refresh();
        await burn.Drawing;
        await Settle();
        if (burn.Descendants<ResetPanel>().Any(p => p.Comparison.IsVisible))
            throw new InvalidOperationException("Conflicting forecasts still show a budget.");
        quota = film.Bounds(Card(burn.Kpis), 10);
        film.Cut(4, "Burn", "When the trackers disagree",
            "The early budget disappears. The scheduled reset and measured usage stay in place.",
            new Rect(quota.Left, picker.Top - 12, quota.Width, quota.Bottom + 12 - picker.Top));

        window.Navigate("tokens");
        var tokens = (AnalyticsPage)window.CurrentPage!;
        await tokens.Ready;
        await Settle();
        film.Cut(5, "Tokens", "How many tokens were uncached?",
            "The uncached count includes fresh input, cache writes and the model’s output.",
            Rect.Union(film.Bounds(Card(tokens.Mix), 8), film.Bounds(Card(tokens.Totals), 8)));

        window.Navigate("limits");
        await limits.Activity.Ready;
        limits.Descendants<ScrollViewer>().First().ScrollToEnd();
        await Settle();
        film.Cut(5, "Limits", "Compare the two plans",
            "Combined leverage divides the total API estimate by both plans’ prorated fees.",
            film.Bounds((FrameworkElement)limits.Activity.Content, 14));

        limits.Activity.OpenCost.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var cost = (AnalyticsPage)window.CurrentPage!;
        await cost.Ready;
        await Settle();
        if (cost.Total.Text != "$1,896" || !cost.Baseline.Text.Contains("$6,228") || !cost.MixNote.Text.Contains("$4,332"))
            throw new InvalidOperationException("Review the sample cost caption against current prices.");
        film.Cut(6, "Cost", "How much did cache hits save?",
            "At API prices, cache hits cut the estimate from $6,228 to $1,896, a saving of $4,332.",
            Rect.Union(film.Bounds(Card(cost.Mix), 8), film.Bounds((FrameworkElement)cost.Leverage.Content, 8)));

        await film.EncodeAsync(path);

        async Task Settle()
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
        }
    }

    private static Border Card(DependencyObject part)
    {
        while (part is not Border) part = VisualTreeHelper.GetParent(part)
            ?? throw new InvalidOperationException("The selected control is outside a dashboard card.");
        return (Border)part;
    }

    private Rect Bounds(FrameworkElement part, double padding = 0)
    {
        var bounds = part.TransformToAncestor(_root).TransformBounds(new Rect(part.RenderSize));
        bounds.Inflate(padding, padding);
        return bounds;
    }

    private void Cut(int seconds, string section, string title, string caption, Rect source)
    {
        const int width = 1920, height = 1080;
        if (source.IsEmpty || source.Width <= 0 || source.Height <= 0 || !new Rect(_root.RenderSize).Contains(source))
            throw new InvalidOperationException($"The {section} view is outside the recording area.");
        double scale = Math.Min(1744 / source.Width, 742 / source.Height);
        double w = Math.Round(source.Width * scale), h = Math.Round(source.Height * scale);
        var frame = new Rect(Math.Round((width - w) / 2), Math.Round(280 + (742 - h) / 2), w, h);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var ground = new SolidColorBrush(Color.FromRgb(14, 19, 26));
            var accent = new SolidColorBrush(Color.FromRgb(114, 231, 194));
            var muted = new SolidColorBrush(Color.FromRgb(191, 204, 218));
            dc.DrawRectangle(ground, null, new Rect(0, 0, width, height));
            using var icon = RingRenderer.CreateIcon(64, .78, .60, PaceStatus.OnPace, darkTaskbar: true);
            var logo = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            dc.DrawImage(logo, new Rect(88, 46, 36, 36));
            Write("AvaCodeStats   /   Windows", 141, 44, 28, Brushes.White, true);
            Write("Sample data", 1832, 44, 26, muted, right: true);
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(48, 63, 78)), null, new Rect(88, 104, 1744, 2));
            Write(section.ToUpperInvariant(), 1832, 149, 27, accent, true, true);
            Write(title, 86, 119, 56, Brushes.White, true);
            Write(caption, 88, 201, 33, muted);

            var mask = new RectangleGeometry(frame, 18, 18);
            dc.PushClip(mask);
            dc.DrawRectangle(window.FindResource("SolidBackgroundFillColorBaseBrush") as Brush, null, frame);
            dc.DrawRectangle(new VisualBrush(_root) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = source,
                Stretch = Stretch.Fill }, null, frame);
            dc.Pop();
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(66, 77, 90)), 2), mask);

            void Write(string text, double x, double y, int size, Brush ink, bool bold = false, bool right = false)
            {
                var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
                    bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
                var line = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, ink, 1);
                if (line.Width > 1744) throw new InvalidOperationException("Caption too wide.");
                dc.DrawText(line, new Point(right ? x - line.Width : x, y));
            }
        }
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        using var png = new MemoryStream();
        new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } }.Save(png);
        Console.WriteLine($"{_shots.Sum(s => s.Seconds),2}s  {section}  {title}");
        _shots.Add((png.ToArray(), seconds));
    }

    private async Task EncodeAsync(string path)
    {
        // Repeat each settled view in whole seconds. No desktop capture, audio, cursor effects or transitions.
        var start = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true };
        foreach (var arg in new[] { "-hide_banner", "-loglevel", "error", "-n", "-f", "image2pipe", "-framerate", "1",
            "-c:v", "png", "-i", "pipe:0", "-an", "-vf", "fps=24,scale=out_color_matrix=bt709,format=yuv420p",
            "-c:v", "libx264", "-crf", "14", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709",
            "-movflags", "+faststart", path })
            start.ArgumentList.Add(arg);
        using var encoder = Process.Start(start)!;
        await using (var input = encoder.StandardInput.BaseStream)
            foreach (var (png, seconds) in _shots)
                for (var i = 0; i < seconds; i++) await input.WriteAsync(png);
        await encoder.WaitForExitAsync();
        if (encoder.ExitCode != 0) throw new InvalidOperationException($"FFmpeg exited with {encoder.ExitCode}.");
        Console.WriteLine($"Recorded {_shots.Count} views in {_shots.Sum(s => s.Seconds)} seconds.");
    }
}
