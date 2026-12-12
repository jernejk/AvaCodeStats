using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AvaCodeStats.Theming;
using AvaCodeStats.Core;

namespace AvaCodeStats.Views;

public partial class LimitsPage : UserControl, IPage
{
    private readonly AppHost _host;
    private readonly MainWindow _window;

    internal LimitsPage(AppHost host, MainWindow window)
    {
        _host = host;
        _window = window;
        InitializeComponent();
    }

    public string Title => "Limits";

    private sealed record Metric(string Label, string Value, string Note, string Icon, Brush Ink, Brush Tint);
    private sealed record ResetRow(SubscriptionKey Key, string Day, string Time, string Name, string Window,
                                   string Countdown, string Remaining, Brush Ink);

    private void OnReset(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ResetRow row }) _window.ShowBurn(row.Key);
    }

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) Refresh();
    }

    public void Refresh()
    {
        var s = _host.Settings;
        var items = LimitItem.For(_host, s.ActiveProfile);
        var missing = QuotaInsight.Missing(s, s.ActiveProfile, _host.Collector.Latest.Values).ToList();
        var risks = items.Where(i => i.Insight.RunsOut.HasValue).OrderBy(i => i.Insight.RunsOut).ToList();
        var exhausted = items.Count(i => i.Insight.Exhausted);
        var unknown = items.Count(i => !i.Insight.Current);
        var now = DateTimeOffset.UtcNow;
        var schedule = items.Where(i => i.Insight.Current && i.Snapshot.PeriodEndUtc > now)
            .OrderBy(i => i.Snapshot.PeriodEndUtc).ThenBy(i => i.Provider).ThenBy(i => i.Title).ToList();
        var next = schedule.FirstOrDefault();
        var unconfirmed = items.Count - schedule.Count + missing.Count;
        ResetSummary.Text = next is null ? "No confirmed resets" :
            $"{schedule.Count} upcoming  ·  Next at {next.Snapshot.PeriodEndUtc.ToLocalTime():ddd HH:mm}  ·  Local time";
        ResetRows.ItemsSource = schedule.Select(i => new ResetRow(i.Key,
            QuotaInsight.ResetDay(i.Snapshot.PeriodEndUtc, now, TimeZoneInfo.Local),
            i.Snapshot.PeriodEndUtc.ToLocalTime().ToString("HH:mm"),
            i.Provider + Privacy.Suffix(s, i.Key.ProviderId, i.Key.AccountId),
            $"{i.Title}  ·  {Profiles.Label(s.ProfileOf(i.Key.ProviderId, i.Key.AccountId))}",
            $"in {i.ResetIn}", i.Insight.Exhausted ? "Used up" : $"{i.LeftPercent} left", i.StatusBrush)).ToList();
        ResetNote.Text = unconfirmed > 0
            ? $"{unconfirmed} unconfirmed. Check the data gaps below. Select a reset for burn history."
            : "Each window appears once. Select a reset for burn history.";
        var palette = ThemeService.Current;
        Metric Tile(string label, string value, string note, string icon, Color color) =>
            new(label, value, note, icon, ThemeService.Brush(color), ThemeService.Brush(color, 16));
        Metrics.ItemsSource = new[]
        {
            Tile("Quota risk", $"{risks.Count + exhausted}", $"{risks.Count} projected early  ·  {exhausted} used up", Glyphs.Gauge,
                risks.Count + exhausted > 0 ? palette.Bad : palette.Text),
            Tile("Next reset", next?.ResetIn ?? "—", next is null ? "No current windows" : $"{next.Provider} · {next.Title}", "\uE823", palette.Series[0]),
            Tile("Data gaps", $"{unknown + missing.Count}", $"{unknown} unconfirmed  ·  {missing.Count} missing", Glyphs.Info,
                unknown + missing.Count > 0 ? palette.Warn : palette.Text)
        };
        var lead = risks.FirstOrDefault();
        FocusCard.Visibility = lead is null ? Visibility.Collapsed : Visibility.Visible;
        FocusCard.DataContext = lead;
        if (lead is not null)
        {
            FocusTitle.Text = $"{lead.Provider}{Privacy.Suffix(s, lead.Key.ProviderId, lead.Key.AccountId)} · {lead.Title}  /  {Profiles.Label(s.ProfileOf(lead.Key.ProviderId, lead.Key.AccountId))}";
            FocusTime.Text = $"Projected out {lead.Insight.RunsOut!.Value.ToLocalTime():ddd d MMM HH:mm}";
        }
        Missing.ItemsSource = missing.Select(c =>
            $"{ProviderFactory.DisplayName(c.Provider)}{Privacy.Suffix(s, c.Provider, c.Account)} · {Profiles.Label(c.Profile)}   —   " +
            (_host.Collector.Errors.ContainsKey(c.Source) ? "Refresh failed. Check the provider and retry." :
                "No reading yet. Check the subscription in Settings."));
        var attention = Attention.IsChecked == true;
        var visible = items.Where(i => !attention || i.Insight.AtRisk || !i.Insight.Current)
            .OrderByDescending(i => i.Insight.Exhausted).ThenByDescending(i => i.Insight.AtRisk)
            .ThenBy(i => i.Insight.RunsOut).ThenBy(i => i.Insight.Current).ThenBy(i => i.Snapshot.PeriodEndUtc).ToList();
        Groups.ItemsSource = LimitGroup.From(visible, s, s.ActiveProfile == Profiles.Unified, s.CollapsedGroups);
        Empty.Visibility = visible.Count == 0 && missing.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Text = items.Count == 0 ? "No metered quotas here. Check subscriptions in Settings." :
            "No early runouts, exhausted quotas or data gaps in this profile.";
    }

    private void OnFocus(object sender, RoutedEventArgs e)
    {
        if (FocusCard.DataContext is LimitItem item) _window.ShowBurn(item.Key);
    }

    private void OnGroupClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LimitGroup { CanCollapse: true } group }) return;
        group.Toggle(_host.Settings.CollapsedGroups);
        _host.SaveSettings(); // raises Changed, which rebuilds the list
    }

    private void OnCardClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LimitItem item }) _window.ShowBurn(item.Key);
    }
}
