using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.News;

namespace AvaCodeStats.Views;

public partial class LimitsPage : UserControl, IPage
{
    private readonly AppHost _host;
    private readonly MainWindow _window;
    /// <summary>Quotas that lose their star stay in the Starred list until it is left: a second click puts the star back.</summary>
    private readonly HashSet<SubscriptionKey> _kept = [];

    internal LimitsPage(AppHost host, MainWindow window)
    {
        _host = host;
        _window = window;
        InitializeComponent();
        Unloaded += (_, _) => _kept.Clear();
    }

    public string Title => "Limits";

    public void Refresh()
    {
        var s = _host.Settings;
        if (s.ActiveProfile != Profiles.Starred) _kept.Clear();
        var items = LimitItem.For(_host, s.ActiveProfile, _kept);
        var now = DateTimeOffset.UtcNow;
        foreach (var item in items) item.Forecast = ForecastRow.For(_host, item, now);
        var view = _host.News(now);
        var news = view.Items;
        var next = items.Where(i => !i.HasReset && ResetLog.Valid(i.Snapshot)).MinBy(i => i.Snapshot.PeriodEndUtc);
        NextReset.Text = next == null ? "Resets · See local history" :
            $"Resets · {next.Provider} {next.Title} in {Fmt.Countdown(next.Snapshot.PeriodEndUtc - now)}";
        NewsSummary.Text = "News · " + (s.NewsSnoozedUntil > now ? "Paused" :
            !s.ResetAnnouncements && !s.LabNews && !s.ResetForecasts ? "Choose your sources" :
            items.Any(i => i.Forecast != null) ? "Codex reset forecast" :
            news.FirstOrDefault()?.Update.Title ?? view.Posts.FirstOrDefault()?.Title ?? "See sources and updates");
        FromLabs.Visibility = news.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        InPlace.SetItems(NewsItems, news.Select(b => new Story(b.Update, b.IsNew)).ToList());
        Activity.Refresh(_host, _window);
        // Each quota in Starred was chosen, so none of them is folded away.
        InPlace.SetItems(Groups, LimitGroup.From(items, s, Profiles.IsMixed(s.ActiveProfile), s.ActiveProfile == Profiles.Starred ? null : s.CollapsedGroups));

        Legend.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var pools = CopilotPoolItem.For(_host, s.ActiveProfile);
        InPlace.SetItems(OrgPools, pools);
        Empty.Visibility = items.Count == 0 && pools.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = _host.NothingStarred(s.ActiveProfile, "Choose All") ?? _host.NothingYet("limits", s.ActiveProfile);
    }

    private void OnResets(object sender, RoutedEventArgs e) => _window.Navigate("resets");
    private void OnNews(object sender, RoutedEventArgs e) => _window.Navigate("news");

    private sealed record Story(LabUpdate Update, bool IsNew)
    {
        public string Heading => (IsNew ? "New · " : "") + Update.Title + " ↗";
        public string Detail => "  " + Update.Detail + (Update.Kind != NewsKind.Boost
            ? $" · {Update.Published.ToLocalTime():d MMM}" : Update.Provider == "grok-bot" ? "" : $" · until {Update.Expires.ToLocalTime():d MMM HH:mm}");
    }

    private void OnStory(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkContentElement { DataContext: Story story } && story.Update.Visible(DateTimeOffset.UtcNow))
            ForecastRow.Open(story.Update.Url);
    }

    private void OnGroupClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LimitGroup group }) return;
        group.Toggle(_host.Settings.CollapsedGroups);
        _host.SaveSettings(); // raises Changed, which rebuilds the list
    }

    private void OnStar(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: LimitItem item } star || star.IsChecked == item.Starred) return; // only filled in
        _kept.Add(item.Key);
        _host.Settings.Star(item.Key, !item.Starred);
        _host.SaveSettings();
    }

    private void OnCardClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LimitItem item }) _window.ShowBurn(item.Key, fromLimits: true);
    }
}
