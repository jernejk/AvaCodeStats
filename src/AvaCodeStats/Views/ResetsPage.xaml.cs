using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.News;
using AvaCodeStats.Theming;

namespace AvaCodeStats.Views;

public partial class ResetsPage : UserControl, IPage
{
    private readonly AppHost _host;
    private readonly MainWindow _window;
    private int _generation;
    private int _limit = 10;
    private string? _profile;
    private IReadOnlyList<ObservedReset> _log = [];
    private Dictionary<SubscriptionKey, LimitItem> _limits = [];
    internal Task Ready { get; private set; } = Task.CompletedTask;
    public string Title => "Resets";

    internal ResetsPage(AppHost host, MainWindow window)
    {
        _host = host;
        _window = window;
        InitializeComponent();
    }

    private sealed record Row(SubscriptionKey Key, string Name, DateTimeOffset Stamp, string When, string Summary,
        string Detail, Color Tint) : IKeyedRow
    {
        public Brush Ink => ThemeService.Brush(Tint);
        public object RowKey => (Key, Stamp);
        public string Description => $"{Name}. {When}. {Summary} {Detail}. Open Burn.";
    }

    private static string Label(LimitItem item) => $"{item.GroupName} · {item.Title}";

    private Row Next(LimitItem item, DateTimeOffset now)
    {
        var s = item.Snapshot;
        bool stale = s.TimestampUtc > now || _host.Collector.Errors.ContainsKey($"{s.ProviderId}:{s.AccountId}");
        var until = s.PeriodEndUtc - now;
        return new(s.Key, Label(item), s.PeriodEndUtc, until <= TimeSpan.Zero ? "Due" : Fmt.Countdown(until), "",
            $"{s.PeriodEndUtc.ToLocalTime():ddd d MMM HH:mm} · " +
            (until <= TimeSpan.Zero || stale ? "Waiting for a fresh reading" : $"{item.LeftPercent} left · {item.PaceText}"),
            ThemeService.Current.ForProvider(s.ProviderId));
    }

    private static Row Record(ObservedReset e, LimitItem limit, NewsView news, DateTimeOffset now)
    {
        var before = e.Before;
        var detail = e.Early ? $"{Fmt.Countdown(before.PeriodEndUtc - e.At)} early · due {before.PeriodEndUtc.ToLocalTime():d MMM HH:mm}"
            + (e.Nearby(news.Posts, now) != null ? " · Public post nearby" : "") :
            e.Left is { } left ? $"{left:P0} left at last reading" : $"Last read {before.TimestampUtc.ToLocalTime():d MMM HH:mm}";
        var summary = (e.Early ? "Early" : "Scheduled") + $" · {before.UsedFraction:P1} → {e.After.UsedFraction:P1} used";
        return new(e.Key, Label(limit), e.At, $"{e.At.ToLocalTime():d MMM HH:mm}", summary, detail,
            e.Early ? ThemeService.Current.Warn : ThemeService.Current.ForProvider(before.ProviderId));
    }

    public void Refresh() => Ready = RefreshAsync(++_generation);

    private async Task RefreshAsync(int generation)
    {
        var s = _host.Settings;
        var profile = s.ActiveProfile;
        var now = DateTimeOffset.UtcNow;
        var days = Week.IsChecked == true ? 7 : Quarter.IsChecked == true ? 90 : 30;
        var from = now.AddDays(-days);
        var items = LimitItem.For(_host, profile);
        foreach (var i in items) i.GroupName = i.Provider + Privacy.Suffix(s, i.Snapshot.ProviderId, i.Snapshot.AccountId);
        var limits = items.ToDictionary(i => i.Key);
        var news = _host.News(now);
        var forecast = items.Select(i => ForecastRow.For(_host, i, now)).FirstOrDefault(f => f != null);
        var headlines = new List<string>();
        if (forecast != null) headlines.Add(forecast.Title);
        if (news.Posts.FirstOrDefault() is { } recent)
            headlines.Add($"{ProviderFactory.DisplayName(recent.Provider)} · {recent.Title} · {recent.Posted.ToLocalTime():d MMM}");
        if (news.Items.FirstOrDefault() is { } story) headlines.Add(story.Update.Title);
        Latest.Text = s.NewsSnoozedUntil > now ? "Public news is paused." :
            headlines.Count > 0 ? string.Join("\n", headlines) : !s.ResetAnnouncements ?
            "Follow public reset posts for Codex and Antigravity." : "No recent reset posts for this profile.";
        var upcoming = items.Where(i => ResetLog.Valid(i.Snapshot)).OrderBy(i => i.HasReset).ThenBy(i => i.Snapshot.PeriodEndUtc).ToList();
        InPlace.SetItems(Upcoming, upcoming.Select(i => Next(i, now)));
        NoLimits.Visibility = upcoming.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        NoLimits.Text = _host.NothingStarred(profile) ?? _host.NothingYet("scheduled limits", profile);

        if (_profile != profile)
        {
            _profile = profile;
            _limit = 10;
            Render([], items, limits, from, now);
            State.Text = "Reading local reset history…";
        }
        try
        {
            var history = await _host.Resets.ReadAsync(limits.Keys, now);
            if (generation != _generation) return;
            Render(history.Where(e => e.At >= from).ToArray(), items, limits, from, now);
            State.Text = $"Local history · {from.ToLocalTime():d MMM} – {now.ToLocalTime():d MMM yyyy} · Times shown in your time zone";
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            if (generation != _generation) return;
            Render([], items, limits, from, now);
            State.Text = "Local history is unavailable. Refresh to try again.";
        }
    }

    private void Render(IReadOnlyList<ObservedReset> events, IReadOnlyList<LimitItem> items,
        Dictionary<SubscriptionKey, LimitItem> limits, DateTimeOffset from, DateTimeOffset now)
    {
        var early = events.Count(e => e.Early);
        Count.Text = $"{events.Count:N0}";
        Breakdown.Text = $"{events.Count - early} scheduled · {early} early";
        var best = events.Where(e => e.Long && e.Early).GroupBy(e => e.Key)
            .Select(g => (g.Key, Fraction: g.Sum(e => e.Returned))).OrderByDescending(x => x.Fraction).FirstOrDefault();
        Returned.Text = best.Fraction > 0 ? $"{best.Fraction:P1}" : "—";
        Best.Text = best.Fraction > 0 ? Label(limits[best.Key]) + " · total drop in usage" : "No early drop on a long limit";
        var left = events.Select(e => e.Left).OfType<double>().ToList();
        Left.Text = left.Count > 0 ? $"{left.Average():P1}" : "—";
        Closing.Text = left.Count == 0 ? "Waiting for a recent closing reading" : $"{Fmt.Count(left.Count, "scheduled reset")} · long limits";
        var windows = events.Where(e => e.Long).ToLookup(e => e.Key);
        var tracks = items.Where(i => ResetLog.Valid(i.Snapshot) && BurnPage.IsLongWindow(i.Snapshot))
            .Select(i => ResetTrack.Create(i, windows[i.Key], from, now)).Where(t => t.Bars.Count > 0).ToList();
        History.Visibility = tracks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        From.Text = $"{from.ToLocalTime():d MMM}";
        Middle.Text = $"{(from + (now - from) / 2).ToLocalTime():d MMM}";
        InPlace.SetItems(Tracks, tracks);
        _limits = limits;
        _log = events;
        ShowLog();
    }

    private void ShowLog()
    {
        var now = DateTimeOffset.UtcNow;
        var news = _host.News(now);
        var filtered = _log.Where(e => (EarlyOnly.IsChecked != true || e.Early) && (LongOnly.IsChecked != true || e.Long)).ToList();
        InPlace.SetItems(Rows, filtered.Take(_limit).Select(e => Record(e, _limits[e.Key], news, now)));
        Empty.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = EarlyOnly.IsChecked == true ? "No early reset seen in this period." :
            "No reset recorded in this period. History appears when readings show a new window or a sustained drop in usage.";
        More.Visibility = filtered.Count > _limit ? Visibility.Visible : Visibility.Collapsed;
        More.Content = $"Show more ({Math.Max(0, filtered.Count - _limit)} remaining)";
    }

    private void OnMore(object sender, RoutedEventArgs e) { _limit += 20; ShowLog(); }
    private void OnRange(object sender, RoutedEventArgs e) { if (IsInitialized) { _limit = 10; Refresh(); } }
    private void OnFilter(object sender, RoutedEventArgs e) { _limit = 10; ShowLog(); }
    private void OnNews(object sender, RoutedEventArgs e) => _window.Navigate("news");
    private void OnBurn(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement element) return;
        if (element.DataContext is Row row) _window.ShowBurn(row.Key);
        if (element.DataContext is ResetTrack track) _window.ShowBurn(track.Limit.Key);
    }
}
