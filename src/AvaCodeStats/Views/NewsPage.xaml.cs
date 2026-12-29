using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.News;
using AvaCodeStats.Theming;

namespace AvaCodeStats.Views;

public partial class NewsPage : UserControl, IPage
{
    private readonly AppHost _host;
    private readonly MainWindow _window;
    private int _limit = 6;
    private int _generation;
    internal Task Ready { get; private set; } = Task.CompletedTask;
    public string Title => "News";

    internal NewsPage(AppHost host, MainWindow window)
    {
        _host = host;
        _window = window;
        InitializeComponent();
    }

    private sealed record Headline(string Key, string Provider, string Meta, string Title, string Detail, string Url) : IKeyedRow
    {
        public object RowKey => Key;
        public string Description => $"{Meta}. {Title}. {Detail}. Open original post.";
        private Color Tint { get; } = ThemeService.Current.ForProvider(Provider);
        public Brush Dot => ThemeService.Brush(Tint);
    }

    private static Headline Release(Bulletin item)
    {
        var update = item.Update;
        var date = update.Kind == NewsKind.Boost && update.Provider != "grok-bot"
            ? $"Until {update.Expires.ToLocalTime():d MMM HH:mm}" : $"{update.Published.ToLocalTime():d MMM}";
        var meta = (item.IsNew ? "New · " : "") + ProviderFactory.DisplayName(update.Provider) + " · " + date;
        return new(update.Url + "/" + update.Detail, update.Provider, meta, update.Title + " ↗", update.Detail, update.Url);
    }

    private static Headline Announcement(ResetPost post, ObservedReset? nearby)
    {
        var detail = post.Kind switch
        {
            PostKind.Unknown => "Type unknown. Excluded from reset matching.",
            PostKind.Banked => "A credit may be available. Check your account for eligibility.",
            _ when nearby != null => $"Early reset also seen locally · {nearby.After.MetricName} · {nearby.At.ToLocalTime():d MMM HH:mm}",
            _ => "No matching early reset in this profile.",
        };
        return new(post.Provider + "/" + post.Id, post.Provider,
            $"{ProviderFactory.DisplayName(post.Provider)} · {post.Posted.ToLocalTime():d MMM HH:mm}", post.Title + " ↗", detail, post.Url);
    }

    private static string FeedName(string key) => key switch
    {
        "forecast" => "Codex forecast", "codex-posts" => "Codex posts", "antigravity-posts" => "Antigravity posts",
        "codex" => "OpenAI", "claude-code" => "Claude", _ => "Grok offers",
    };

    public void Refresh() => Ready = RefreshAsync(++_generation);

    private async Task RefreshAsync(int generation)
    {
        Sources.Refresh(_host);
        var s = _host.Settings;
        var now = DateTimeOffset.UtcNow;
        var profile = s.ActiveProfile;
        var options = NewsOptions.From(s, now, profile);
        var news = _host.News(now);
        var limits = LimitItem.For(_host, profile);
        var forecasts = limits.Select(i => ForecastRow.For(_host, i, now)).OfType<ForecastRow>().ToList();
        InPlace.SetItems(Forecasts, forecasts);
        var paused = s.NewsSnoozedUntil > now;
        var enabled = s.LabNews || s.ResetAnnouncements || s.ResetForecasts;
        var checks = news.Checks.Where(c => c.Key != "grok-bot").ToList();
        var failed = checks.Where(c => c.Success != c.Attempt).ToList();
        CheckNow.IsEnabled = !_host.ReadOnly && options with { Grok = false } != default
            && checks.All(c => now - c.Attempt >= TimeSpan.FromMinutes(1));
        Status.Text = paused ? "News is paused" : !enabled ? "Choose a source above to start" :
            options == default ? "No matching sources in this profile" :
            failed.Count > 0 ? "Unavailable · " + string.Join(", ", failed.Select(c => FeedName(c.Key))) :
            checks.Count > 0 ? $"Last checked {checks.Max(c => c.Attempt).ToLocalTime():ddd d MMM HH:mm}" :
            _host.ReadOnly ? "Sample news" : options with { Grok = false } == default ? "Curated offers" : "Checking public sources…";
        Detail.Text = paused ? "Local reset history is still available." :
            s.ResetForecasts && !s.CodexLiveUsage ? "Enable live Codex usage in Settings to compare an early reset." :
            failed.Count > 0 ? "Showing unexpired saved items. Failed checks retry automatically in 15 minutes." :
            options.Forecast && forecasts.Count == 0 ? "No applicable early reset for a current live weekly limit. Follow the scheduled reset." :
            "Resets are checked every 15 minutes and releases every 6 hours. All times are local.";
        Status.ToolTip = string.Join("\n", checks.Select(c => FeedName(c.Key) +
            (c.Success is { } last ? $" · last success {last.ToLocalTime():d MMM HH:mm}" : " · waiting for first success")));

        InPlace.SetItems(Stories, news.Items.Select(Release));
        LabState.Visibility = news.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LabState.Text = paused ? "Paused" : !s.LabNews ? "Turn on model launches above to follow OpenAI, Claude and selected usage offers." :
            !options.Codex && !options.Claude && !options.Grok ? "No supported subscriptions in this profile." : "No current releases or offers.";
        PostState.Text = paused ? "Paused" : !s.ResetAnnouncements ? "Turn on reset announcements above to see automatic resets and manual grants." :
            !options.CodexPosts && !options.AntigravityPosts ? "No Codex or Antigravity subscription in this profile." : "No recent announcements.";
        PostState.Visibility = news.Posts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PostSummary.Visibility = news.Posts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PostSummary.Text = string.Join(" · ", news.Posts.GroupBy(p => p.Provider).Select(g =>
            $"{ProviderFactory.DisplayName(g.Key)} · {Fmt.Count(g.Count(p => p.Automatic), "automatic reset post")}"));
        More.Visibility = news.Posts.Count > _limit ? Visibility.Visible : Visibility.Collapsed;
        More.Content = $"Show more ({Math.Max(0, news.Posts.Count - _limit)} remaining)";
        var keys = limits.Where(l => news.Posts.Any(p => p.Automatic && p.Provider == l.Snapshot.ProviderId)).Select(l => l.Key).ToArray();
        IReadOnlyList<ObservedReset> events = [];
        bool unavailable = false;
        if (keys.Length > 0)
        {
            try { events = await _host.Resets.ReadAsync(keys, now); }
            catch (Microsoft.Data.Sqlite.SqliteException)
            {
                if (generation != _generation) return;
                unavailable = true;
                PostState.Text = "Couldn’t check local history. Showing public posts only.";
                PostState.Visibility = Visibility.Visible;
            }
        }
        if (generation != _generation) return;
        var matches = events.Where(e => e.Early).ToLookup(e => e.Nearby(news.Posts, now));
        InPlace.SetItems(Posts, news.Posts.Take(_limit).Select(p =>
        {
            var headline = Announcement(p, matches[p].FirstOrDefault());
            return p.Automatic && unavailable ? headline with { Detail = "Local history unavailable." } : headline;
        }));
    }

    private void OnMore(object sender, RoutedEventArgs e) { _limit += 10; Refresh(); }
    private void OnResets(object sender, RoutedEventArgs e) => _window.Navigate("resets");
    private void OnCheck(object sender, RoutedEventArgs e) => CheckSources();
    internal void CheckSources()
    {
        if (!CheckNow.IsEnabled) return;
        CheckNow.IsEnabled = false;
        Status.Text = "Checking public sources…";
        _host.RefreshNews(manual: true);
    }

    private void OnStory(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Headline story }) return;
        var view = _host.News(DateTimeOffset.UtcNow);
        if (view.Items.Any(i => i.Update.Url == story.Url) || view.Posts.Any(p => p.Url == story.Url))
            ForecastRow.Open(story.Url);
    }
}
