using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.Storage;
using AvaCodeStats.Core.Tokens;
using AvaCodeStats.Theming;
using AvaCodeStats.Tray;
using AvaCodeStats.Views;
using Microsoft.Data.Sqlite;

namespace AvaCodeStats.Performance;

// Opt-in, standalone Windows probe. No App.OnStartup, discovery, registration, credentials or live polls.
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 0 || args is ["quick"]) return Run(args.Length == 0);
        if (args is not [var mode, var stamp] || !long.TryParse(stamp, out var start)
            || !File.Exists(Path.Combine(AppSettings.DataDirectory, "synthetic.marker"))) return 2;

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/AvaCodeStats;component/Styles.xaml", UriKind.Relative) });
        app.Startup += async (_, _) =>
        {
            using var host = new AppHost();
            if (host.Collector.Latest.Count != 12) throw new InvalidDataException();
            host.Settings.ReadOnly = true;
            ThemeService.Initialise(host.Settings);
            using var tray = new TrayIcon(host);
            Console.Write($"tray={Ms(start):F1} ");
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var popup = new SummaryPopup(host);
            popup.Prepare();
            Console.WriteLine($"prepared={Ms(start):F1}");
            if (mode == "idle")
            {
                using var process = Process.GetCurrentProcess();
                await Task.Delay(2000);
                process.Refresh();
                var before = process.TotalProcessorTime;
                var initial = process.WorkingSet64;
                await Task.Delay(60000);
                host.SaveSettings(); // read-only, raises Changed just like the minute tick
                await Task.Delay(5000);
                process.Refresh();
                Console.WriteLine($"idle65s cpu_ms={(process.TotalProcessorTime - before).TotalMilliseconds:F1} ws_MiB={MiB(initial):F1}->{MiB(process.WorkingSet64):F1} private_MiB={MiB(process.PrivateMemorySize64):F1}");
            }
            if (mode == "pages") await Pages(host);
            popup.Close();
            app.Shutdown(File.Exists(CrashLog.Path) ? 1 : 0);
        };
        return app.Run();
    }

    private static int Run(bool full)
    {
        var root = Directory.CreateTempSubdirectory("AvaCodeStats-perf-");
        Environment.SetEnvironmentVariable("AVACODESTATS_DATA", root.FullName);
        if (AppSettings.DataDirectory != root.FullName) throw new InvalidOperationException();
        try
        {
            Seed();
            SqliteConnection.ClearAllPools();
            File.WriteAllText(Path.Combine(root.FullName, "synthetic.marker"), "");
            var runs = full ? new[] { "start", "start", "start", "start", "start", "idle", "pages" } : ["pages"];
            foreach (var mode in runs)
            {
                var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "AvaCodeStats.Performance.exe"));
                info.ArgumentList.Add(mode);
                info.ArgumentList.Add(Stopwatch.GetTimestamp().ToString());
                using var child = Process.Start(info)!;
                child.WaitForExit();
                if (child.ExitCode != 0) return child.ExitCode;
            }
            return 0;
        }
        finally
        {
            foreach (var name in new[] { "usage.db-wal", "usage.db-shm", "usage.db", "settings.json", "synthetic.marker", "errors.log" })
                File.Delete(Path.Combine(root.FullName, name));
            root.Delete();
        }
    }

    // Interleave four accounts' three quotas every ten minutes. End at local midnight so runs
    // on the same day have identical rows and stable 7, 30 and 90 day filters.
    private static void Seed()
    {
        var settings = new AppSettings { ThemeMode = "light", ActiveProfile = Profiles.Unified, TrayProfile = Profiles.Unified };
        for (var i = 0; i < 4; i++)
            settings.Subscriptions.Add(new SubscriptionConfig { Provider = "codex", Account = $"sample{i}", Profile = i < 2 ? Profiles.Work : Profiles.Personal });
        settings.Save();
        _ = new UsageStore(AppSettings.DatabasePath);
        _ = new TokenStore(AppSettings.DatabasePath);
        using var db = new SqliteConnection($"Data Source={AppSettings.DatabasePath}");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            WITH RECURSIVE ticks(t) AS (VALUES(0) UNION ALL SELECT t+1 FROM ticks WHERE t<12960),
            accounts(a) AS (VALUES(0),(1),(2),(3)), periods(n) AS (VALUES(30),(1008),(4320)),
            readings AS (SELECT t, a, n, (t+a*11+17)%n AS used FROM ticks CROSS JOIN accounts CROSS JOIN periods)
            INSERT INTO samples(provider,account,metric,metric_name,ts_utc,used,entitlement,unlimited,period_start_utc,period_end_utc)
            SELECT 'codex','sample'||a,'m'||n,'Quota '||n,
              strftime('%Y-%m-%dT%H:%M:%fZ',$base+t*600+a,'unixepoch'), used,n,0,
              strftime('%Y-%m-%dT%H:%M:%fZ',$base+(t-used)*600,'unixepoch'),
              strftime('%Y-%m-%dT%H:%M:%fZ',$base+(t-used+n)*600,'unixepoch') FROM readings;
            WITH RECURSIVE events(i) AS (VALUES(0) UNION ALL SELECT i+1 FROM events WHERE i<129599)
            INSERT INTO token_events
            SELECT 'codex:sample'||(i%4), 'event'||i, strftime('%Y-%m-%dT%H:%M:%fZ',$base+i*60,'unixepoch'),
              'session'||(i/40), 'gpt-6-astra', 1000,2000,0,0,200,'standard' FROM events;
            """;
        cmd.Parameters.AddWithValue("$base", new DateTimeOffset(DateTime.Today).AddDays(-90).ToUnixTimeSeconds());
        cmd.ExecuteNonQuery();
    }

    private static double Ms(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    private static double MiB(long bytes) => bytes / 1048576d;

    private static async Task Pages(AppHost host)
    {
        var collector = host.Collector;
        DateTimeOffset end = DateTime.Today.AddDays(1);
        var from = end.AddDays(-90);
        var all = host.Settings.ActiveSources();
        var prices = new PriceTable();
        for (var i = 0; i < 4; i++)
        {
            var stamp = Stopwatch.GetTimestamp();
            collector.LoadFromHistory();
            var latest = Ms(stamp);
            stamp = Stopwatch.GetTimestamp();
            var count = collector.Latest.Keys.Sum(k => collector.Store.GetSamples(k, from, end).Count);
            var samples = Ms(stamp);
            stamp = Stopwatch.GetTimestamp();
            var events = collector.Tokens.GetEvents(from, end, all);
            var read = Ms(stamp);
            stamp = Stopwatch.GetTimestamp();
            var report = TokenReport.Build(events, prices, from, end, TimeSpan.FromDays(1), TimeZoneInfo.Local);
            Console.WriteLine($"latest={latest:F2} samples={count}/{samples:F1} tokens={events.Count}/{read:F1} report={Ms(stamp):F1} total={report.Totals.Total}");
        }

        var window = new Window { Width = 1060, Height = 840, Left = -32000, Top = -32000, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        var analytics = new AnalyticsPage(host, AnalyticsPage.TokensMode);
        window.Content = analytics;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var ranges = ((Panel)analytics.Range30.Parent).Children.OfType<RadioButton>();
        foreach (var range in new[] { "7d", "90d", "7d", "90d", "7d", "90d", "7d", "90d" })
        {
            var previous = analytics.Chart.Model;
            var bytes = GC.GetTotalAllocatedBytes();
            var start = Stopwatch.GetTimestamp();
            ranges.Single(r => (string)r.Tag == range).IsChecked = true;
            while (analytics.Chart.Model == previous)
            {
                if (Ms(start) > 30000) throw new TimeoutException(range);
                await Task.Delay(1);
            }
            analytics.Chart.UpdateLayout();
            Console.WriteLine($"Tokens {range} ms={Ms(start):F1} alloc_MiB={MiB(GC.GetTotalAllocatedBytes()-bytes):F1}");
        }
        foreach (var pace in new[] { false, true })
        {
            var page = new BurnPage(host, pace);
            host.Changed += page.Refresh;
            window.Content = page;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var chart = page.OvChart;
            await Change("30d", page.Refresh);
            for (var i = 0; i < 4; i++)
            {
                await Change("7d", () => page.SetRange("7d"));
                await Change("90d", () => page.SetRange("90d"));
                await Change("weekly", () => page.WindowWeekly.IsChecked = true);
                await Change("all", () => page.WindowAll.IsChecked = true);
                var target = new RenderTargetBitmap((int)chart.ActualWidth, (int)chart.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                var stamp = Stopwatch.GetTimestamp();
                chart.InvalidateVisual();
                chart.UpdateLayout();
                target.Render(chart);
                var render = Ms(stamp);
                stamp = Stopwatch.GetTimestamp();
                for (var j = 0; j < 40; j++)
                    chart.Hover(new Point(chart.Plot.Left + chart.Plot.Width * j / 40, chart.Plot.Top + 50));
                Console.WriteLine($"{page.Title} points={chart.Model!.Series.Sum(s => s.X.Length)} render={render:F1} hover={Ms(stamp)/40:F2}");
                chart.Hover(null);
            }
            host.Changed -= page.Refresh;

            async Task Change(string label, Action action)
            {
                var previous = chart.Model;
                var bytes = GC.GetTotalAllocatedBytes();
                var start = Stopwatch.GetTimestamp();
                var last = start;
                double gap = 0;
                action();
                while (chart.Model == previous)
                {
                    if (Ms(start) > 30000) throw new TimeoutException(label);
                    await Task.Delay(1);
                    gap = Math.Max(gap, Ms(last));
                    last = Stopwatch.GetTimestamp();
                }
                chart.UpdateLayout();
                gap = Math.Max(gap, Ms(last));
                if (chart.Model!.Series.Count != (label == "weekly" ? 8 : 12)) throw new InvalidDataException(label);
                Console.WriteLine($"{page.Title} {label} ms={Ms(start):F1} gap={gap:F1} alloc_MiB={MiB(GC.GetTotalAllocatedBytes()-bytes):F1}");
            }
        }
        await VerifySwitching(window, host);
        window.Close();
    }

    private static async Task VerifySwitching(Window window, AppHost host)
    {
        // Stay on the dispatcher until both consumers release the same in-flight query.
        var reader = new ReportReader(host.Collector.Tokens);
        var first = reader.Read(host.Settings, "30d");
        first = reader.Read(host.Settings, "30d", first);
        var shared = reader.Read(host.Settings, "30d");
        if (first != shared) throw new InvalidDataException("Duplicate range read");
        first.Release();
        if (!shared.Reusable) throw new InvalidDataException("Cancelled another view's read");
        shared.Release();
        if (shared.Reusable) throw new InvalidDataException("Superseded read still cached");
        try { await shared.Work; }
        catch (OperationCanceledException) { }
        var retry = reader.Read(host.Settings, "30d");
        if (retry == shared || (await retry.Work).Report.Totals.Total <= 0 || reader.Loads != 2)
            throw new InvalidDataException("Cancelled report not reloaded");
        retry.Release();

        var page = new AnalyticsPage(host, AnalyticsPage.TokensMode);
        window.Content = page;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var ranges = ((Panel)page.Range30.Parent).Children.OfType<RadioButton>();
        void Select(string name) => ranges.Single(r => (string)r.Tag == name).IsChecked = true;
        double? Total() => page.Chart.Model?.Series.Single().Y.Sum();

        Select("90d");
        await Task.Delay(25);
        Select("7d");
        await WaitForChart(page.Chart, null);
        var total = Total();
        if (total is not > 0) throw new InvalidDataException("Missing report");
        var previous = page.Chart.Model;
        host.Settings.ActiveProfile = Profiles.Work;
        page.Refresh();
        await WaitForChart(page.Chart, previous);
        if (Total() != total / 2) throw new InvalidDataException("Wrong profile");
        previous = page.Chart.Model;
        host.Settings.ActiveProfile = Profiles.Unified;
        page.Refresh();
        await WaitForChart(page.Chart, previous);
        if (Total() != total) throw new InvalidDataException("Wrong cached report");
        previous = page.Chart.Model;
        host.Collector.Tokens.Upsert([new TokenEvent("codex:sample0", "new", DateTimeOffset.UtcNow,
            "session", "gpt-6-astra", 1, 0, 0, 0, 0)]);
        page.Refresh();
        await WaitForChart(page.Chart, previous);
        if (Total() != total + 1) throw new InvalidDataException("Stale report");
        Select("90d");
        host.Settings.ActiveProfile = Profiles.Starred;
        page.Refresh();
        host.Settings.ActiveProfile = Profiles.Unified;
        previous = page.Chart.Model;
        Select("7d");
        if (page.Chart.Model == previous || Total() != total + 1) throw new InvalidDataException("Lost cached report");
        var cost = new AnalyticsPage(host, AnalyticsPage.CostMode);
        window.Content = cost;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var costRanges = ((Panel)cost.Range30.Parent).Children.OfType<RadioButton>();
        costRanges.Single(r => (string)r.Tag == "7d").IsChecked = true;
        // Both pages render a completed report synchronously; a second SQLite read would still be pending.
        if (cost.Chart.Model?.Series.Single().Y.Sum() is not > 0) throw new InvalidDataException("Missing shared report");

        foreach (var pace in new[] { false, true })
        {
            var overview = new BurnPage(host, pace);
            window.Content = overview;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            overview.SetRange("90d");
            await Task.Delay(25);
            overview.SetRange("30d");
            overview.SetRange("7d");
            await WaitForChart(overview.OvChart, null);
            var model = overview.OvChart.Model!;
            if (model.Series.Count != 12 || model.XMax - model.XMin is < 5 or > 8)
                throw new InvalidDataException("Superseded range");
            overview.SetRange("90d");
            window.Content = null;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            window.Content = overview;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            overview.Refresh();
            await overview.Drawing;
            var resumed = overview.OvChart.Model!;
            if (resumed.XMax - resumed.XMin < 88 || !overview.HistoryStatus.Text.StartsWith("History ready"))
                throw new InvalidDataException("History failed to resume after navigation");
        }
        Console.WriteLine("Rapid switches, profile isolation, token revision and shared reports passed");

        static async Task WaitForChart(ChartView chart, ChartModel? previous)
        {
            var stamp = Stopwatch.GetTimestamp();
            while (chart.Model == previous)
            {
                if (Ms(stamp) > 10000) throw new TimeoutException("Chart");
                await Task.Delay(1);
            }
            chart.UpdateLayout();
        }
    }
}
