using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.News;
using AvaCodeStats.Core.Tokens;
using AvaCodeStats.Theming;
using AvaCodeStats.Views;

namespace AvaCodeStats.Demo;

/// <summary>Off-screen Windows smoke test. Does not run the tray entry point, discovery or a real provider.</summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var lane = Path.GetFullPath(args.Single());
        Directory.CreateDirectory(Path.Combine(lane, "evidence"));
        var data = Directory.CreateDirectory(Path.Combine(lane, "sample-" + Guid.NewGuid().ToString("N"))).FullName;
        Environment.SetEnvironmentVariable("AVACODESTATS_DATA", data);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/AvaCodeStats;component/Styles.xaml", UriKind.Relative)
        });
        app.Startup += async (_, _) =>
        {
            try { await RunAsync(lane); app.Shutdown(0); }
            catch (Exception e) { Console.Error.WriteLine(e); app.Shutdown(1); }
        };
        return app.Run();
    }

    private static void Check(bool passed, string reason)
    {
        if (!passed) throw new InvalidOperationException(reason);
    }

    private static async Task RunAsync(string lane)
    {
        var settings = new AppSettings
        {
            ActiveProfile = Profiles.Unified, TrayProfile = Profiles.Unified, ThemeMode = "light",
            ResetForecasts = true, LabNews = true, ReadOnly = true,
            Subscriptions =
            [
                new() { Provider = "codex", Account = "default", MonthlyUsd = 100 },
                new() { Provider = "claude-code", Account = "default", MonthlyUsd = 200, Profile = Profiles.Work },
                new() { Provider = "grok-bot", Account = "default" },
            ],
        };
        var now = DateTimeOffset.UtcNow;
        using var host = new AppHost(settings, AppSettings.DatabasePath);
        var week = new UsageSnapshot("codex", "default", "secondary_10080", "Weekly", 9, 100, false,
            now.AddHours(-4), now.AddHours(164), now, "ChatGPT Pro");
        var samples = new[]
        {
            week,
            week with { MetricId = "primary_300", MetricName = "5-hour", Used = 78, PeriodStartUtc = now.AddHours(-3), PeriodEndUtc = now.AddHours(2) },
            week with { ProviderId = "claude-code", Used = 39, PlanName = "Max", PeriodStartUtc = now.AddDays(-3), PeriodEndUtc = now.AddDays(4) },
            week with { ProviderId = "grok-bot", MetricId = "weekly", MetricName = "Weekly total", Used = 36, PlanName = "Individual",
                PeriodStartUtc = now.AddDays(-4), PeriodEndUtc = now.AddDays(3) },
        };
        foreach (var s in samples)
        {
            for (var i = 30; i >= 1; i--)
            {
                var stamp = now.AddDays(-i);
                if (stamp >= s.PeriodStartUtc) continue;
                var end = s.PeriodStartUtc;
                var period = s.PeriodEndUtc - s.PeriodStartUtc;
                while (end - period > stamp) end -= period;
                host.Collector.Store.Add(s with { TimestampUtc = stamp, PeriodStartUtc = end - period, PeriodEndUtc = end,
                    Used = 80 * ((stamp - (end - period)) / period) });
            }
            host.Collector.Store.Add(s);
        }
        host.Collector.Tokens.Upsert(Enumerable.Range(0, 30000).Select(i => new TokenEvent(
            i % 3 == 0 ? "claude-code:default" : "codex:default", i.ToString(), now.AddMinutes(-i - 1), (i % 130).ToString(),
            i % 3 == 0 ? "claude-opus-5-5" : "gpt-6.2-sol", 5600 + i % 1271, 42000 + i % 39000, 118, 91,
            i % 3 == 0 ? 3200 + i % 1740 : 1200 + i % 920)).ToList());
        host.Collector.LoadFromHistory();
        host.Collector.UseHistoryAsLastCollection();
        host.StartReadOnly(new(new(Tracker.Both, "https://x.com/thsottiaux/status/123456", now.AddHours(-3),
            now.AddHours(28), now.AddMinutes(-2), 93),
            [new(new("codex", NewsKind.Launch, "Codex models", "Luna 6.3 · Terra 6.3 · Sol 6.3 · Astra 6.3",
                "https://openai.com/index/sample/", now.AddDays(-1), now.AddDays(13)), false),
             new(new("claude-code", NewsKind.Boost, "Claude · 2× usage", "Eligible plans · sample offer",
                ReleaseFeed.Offers[0].Url, now.AddDays(-1), now.AddDays(4)), false)]));
        var tray = host.TrayQuota;
        var window = new MainWindow(host) { ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual };
        await Screenshots.MoveOffScreenAsync(window, 1240, 900);
        window.Navigate("limits");
        window.Show();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        async Task Shot(string name)
        {
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var root = (FrameworkElement)window.Content;
            var image = Screenshots.Picture(window, root, 1);
            var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(image) } };
            using var file = File.Create(Path.Combine(lane, "evidence", name + ".png"));
            png.Save(file);
        }

        foreach (var theme in new[] { "light", "dark" })
        {
            settings.ThemeMode = theme;
            ThemeService.Apply(settings);
            window.Navigate("limits");
            var limits = (LimitsPage)window.CurrentPage!;
            await limits.Activity.Ready;
            window.UpdateLayout();
            var panel = limits.Descendants<ResetPanel>().Single(p => p.IsVisible);
            Check(panel.Normal.Text.Contains("0.55") && panel.Early.Text.Contains("3.25"), "Unexpected scenario rates");
            panel.Expand.IsChecked = true;
            panel.Extra.Value = 40;
            Check(panel.Miss.Text.Contains("45.3"), "Slider reserve");
            var scroll = limits.Descendants<ScrollViewer>().First();
            scroll.ScrollToTop();
            await Shot("limits-" + theme);
            scroll.ScrollToEnd();
            await Shot("news-" + theme);
            window.Navigate("burn");
            var burn = (BurnPage)window.CurrentPage!;
            await burn.Drawing;
            Check(!burn.IsFiltered && burn.HistoryStatus.Text.StartsWith("History ready"), "Ordinary Burn scope");
            await Shot("burn-" + theme);
            window.ShowBurn(week.Key, fromLimits: true);
            await burn.Drawing;
            Check(burn.IsFiltered && burn.CanGoBack && burn.Forecasts.Items.Count == 1, "Drill-in");
            burn.GoBack();
            Check(window.CurrentPage == limits, "Return to Limits");
            foreach (var page in new[] { "tokens", "cost" })
            {
                window.Navigate(page);
                var analytics = (AnalyticsPage)window.CurrentPage!;
                await analytics.Ready;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Check(analytics.Results.IsVisible, page + " results " + analytics.LoadStatus.Text);
                Check(AutomationProperties.GetName(analytics.Mix).Contains("Output"), page + " accessible ring");
                await Shot(page + "-" + theme);
            }
        }
        Check(host.Reports.Loads == 1, "Repeated report queries for the same range");
        window.Width = 900;
        await Shot("cost-narrow");
        window.Navigate("settings");
        var options = (SettingsPage)window.CurrentPage!;
        window.UpdateLayout();
        options.Descendants<ScrollViewer>().First().ScrollToEnd();
        await Shot("settings-narrow");
        window.Width = 1240;
        window.Navigate("limits");
        var overview = (LimitsPage)window.CurrentPage!;
        var previous = overview.Activity.Combined.Text;
        Check(previous.Contains('×'), "No combined leverage");
        host.Collector.Tokens.Upsert([new("codex:default", "import", now.AddSeconds(-3), "import", "gpt-6.2-sol", 20000000, 0, 0, 0, 0)]);
        overview.Refresh();
        await overview.Activity.Ready;
        Check(host.Reports.Loads == 2 && overview.Activity.Combined.Text != previous, "Report failed to refresh after token import");

        window.Navigate("burn");
        var chart = (BurnPage)window.CurrentPage!;
        await chart.Drawing;
        chart.ShowScope("sub:codex:default");
        Check(chart.IsFiltered, "Explicit subscription scope");
        window.Navigate("cost");
        window.Navigate("burn");
        await chart.Drawing;
        Check(!chart.IsFiltered, "Sticky subscription scope");
        window.ProfileWork.IsChecked = true;
        await chart.Drawing;
        Check(!chart.IsFiltered && chart.Forecasts.Items.Count == 0, "Single-account profile");
        window.ProfileUnified.IsChecked = true;
        await chart.Drawing;
        Check(!chart.IsFiltered && chart.Forecasts.Items.Count == 1, "All accounts after single-account profile");
        var timings = new List<double>();
        for (var n = 0; n < 10; n++)
        {
            var timer = Stopwatch.StartNew();
            chart.Refresh();
            await chart.Drawing;
            window.UpdateLayout();
            timings.Add(timer.Elapsed.TotalMilliseconds);
        }
        var later = DateTimeOffset.UtcNow;
        var measured = week with { TimestampUtc = later, PeriodStartUtc = later.AddHours(-40), PeriodEndUtc = later.AddHours(128), Used = 24 };
        host.Collector.Store.Add(measured);
        host.Collector.LoadFromHistory();
        var forecast = host.News(later);
        host.StartReadOnly(forecast);
        window.ShowBurn(measured.Key);
        await chart.Drawing;
        await Shot("burn-observed");
        Check(chart.Descendants<ResetPanel>().Single(p => p.IsVisible).Observed.Text.Contains("0.60"), "Measured rate after grace");
        host.StartReadOnly(forecast with { Signal = forecast.Signal! with { Conflict = true } });
        chart.Refresh();
        await chart.Drawing;
        await Shot("burn-conflict");
        Check(!chart.Descendants<ResetPanel>().Single(p => p.IsVisible).Comparison.IsVisible, "Conflicting rates shown");
        tray = host.TrayQuota;
        window.Navigate("settings");
        var config = (SettingsPage)window.CurrentPage!;
        config.LabNews.IsChecked = config.ResetForecasts.IsChecked = false;
        Check(host.News(DateTimeOffset.UtcNow) is { Items.Count: 0, Signal: null }, "News switches");
        Check(tray == host.TrayQuota && host.Collector.Latest.Count == 4, "News changed quota or tray");
        Console.WriteLine($"PASS · 30,000 events · {host.Reports.Loads} report loads including import · 10 warm Burn refreshes (layout included) median {timings.Order().ElementAt(5):0.0} ms, max {timings.Max():0.0} ms");
        Console.WriteLine("PASS · light/dark WPF · rates, slider, profiles, navigation, leverage, token import, accessible rings, news off and tray isolation");
        window.Close();
    }
}
