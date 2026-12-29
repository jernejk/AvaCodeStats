using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.News;

namespace AvaCodeStats.Views;

internal sealed record ForecastRow(SubscriptionKey Key, string Name, ResetSignal Signal, ResetScenario? Plan) : IKeyedRow
{
    public object RowKey => (Key, Signal.Post);
    public string Title => Plan is null ? $"{Name} · Trackers disagree. Use the scheduled reset."
        : $"{Name} · If the week resets by {Signal.Deadline.ToLocalTime():ddd d MMM HH:mm zzz}";
    public string Source => Signal.Source switch
    {
        Tracker.Both when !Signal.Conflict => "Two trackers · one post ↗",
        Tracker.Both => "Forecast post ↗",
        Tracker.Forecast => "codex-reset.com ↗",
        _ => "codex-resets.com ↗",
    };
    public string Trust => (Signal.Score is { } score ? $" · Post score {score}/100" : " · Unscored post")
        + $" · Checked {Signal.Checked.ToLocalTime():ddd HH:mm} · Account eligibility unconfirmed";

    public static ForecastRow? For(AppHost host, LimitItem item, DateTimeOffset now)
    {
        var s = item.Snapshot;
        if (s.ProviderId != "codex" || !host.Settings.Shows(host.Settings.ActiveProfile, s)
            || host.News(now).Signal is not { } signal || !ResetScenario.Applicable(s, signal, now)) return null;
        var confirmed = host.Confirmed(s);
        if (!confirmed.Contains(s) || host.Superseded(s, signal)) return null;
        return new(s.Key, "Codex" + Privacy.Suffix(host.Settings, s.ProviderId, s.AccountId), signal,
            ResetScenario.Create(s, confirmed, signal, now));
    }

    internal static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { /* No browser registered. */ }
    }
}

public partial class ResetPanel : UserControl
{
    public ResetPanel() => InitializeComponent();

    private static string Rate(double rate) => $"{rate:0.00}%/h";
    private static string Pace(double hours) => Math.Abs(hours) < 1.0 / 60 ? "On pace" :
        Fmt.Countdown(TimeSpan.FromHours(Math.Abs(hours))) + (hours > 0 ? " over pace" : " under pace");

    private void OnUpdate(object sender, DependencyPropertyChangedEventArgs e)
    {
        Visibility = e.NewValue is ForecastRow ? Visibility.Visible : Visibility.Collapsed;
        if (e.NewValue is not ForecastRow row) return;
        if (e.OldValue is not ForecastRow old || !old.RowKey.Equals(row.RowKey))
        {
            Extra.Value = 0;
            Expand.IsChecked = false;
        }
        Comparison.Visibility = row.Plan == null ? Visibility.Collapsed : Visibility.Visible;
        Multiplier.Text = "";
        if (row.Plan is not { } p) return;
        Multiplier.Text = $"{p.Multiplier:0.00}× scheduled";
        Normal.Text = Rate(p.ScheduledRate);
        Early.Text = Rate(p.EarlyRate);
        NormalPace.Text = $"{Pace(p.ScheduledLead)} · {p.Weekly.PeriodEndUtc.ToLocalTime():ddd HH:mm}";
        EarlyPace.Text = Pace(p.EarlyLead);
        Observed.Text = p.ObservedRate is { } rate ? Rate(rate) : "Too early";
        ObservedNote.Text = p.ObservedRate switch
        {
            null => "Waiting for 3% of the week",
            double r when r > p.EarlyRate => "May run out before either reset",
            _ => $"Measured at {p.Weekly.TimestampUtc.ToLocalTime():HH:mm}",
        };
        Caps.Text = p.ShortLimits.Count == 0 ? "Short limits still apply · no current short reading" :
            string.Join("\n", p.ShortLimits.Select(cap =>
                $"{cap.MetricName} limit · {cap.Remaining:0.#}% left until {cap.PeriodEndUtc.ToLocalTime():ddd HH:mm}"
                + (cap.Remaining == 0 ? " · Used up. Wait for this limit to reset."
                    : $" · {Rate(cap.Remaining / (cap.PeriodEndUtc - p.Now).TotalHours)} of this separate limit")));
        Risk.Text = $"Plan for a miss   ·   {p.NormalSpend:0.#}% at scheduled pace   ·   Up to {p.AtRisk:0.#} points extra at risk";
        UpdateSpend();
    }

    private void OnExpand(object sender, RoutedEventArgs e) =>
        Details.Visibility = Expand.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    private void OnSpend(object sender, RoutedPropertyChangedEventArgs<double> e) => UpdateSpend();
    private void UpdateSpend()
    {
        if (DataContext is not ForecastRow { Plan: { } p }) return;
        var plan = p.Plan(Extra.Value / 100);
        Miss.Text = $"Spending {plan.Spend:0.#}% by then averages {Rate(plan.Spend / p.EarlyHours)}. If it misses, "
            + $"{plan.Reserve:0.#}% remains for {p.ScheduledHours - p.EarlyHours:0.#} h ({plan.Daily:0.##}%/day).";
        AutomationProperties.SetHelpText(Extra, Miss.Text);
    }

    private void OnPost(object sender, RoutedEventArgs e)
    {
        if (DataContext is ForecastRow row && row.Signal.Active(DateTimeOffset.UtcNow)) ForecastRow.Open(row.Signal.Post);
    }
}
