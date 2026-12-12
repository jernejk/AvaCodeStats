using System.Windows.Media;
using AvaCodeStats.Core;
using AvaCodeStats.Core.Providers.GitHubCopilot;
using AvaCodeStats.Theming;
using AvaCodeStats.Tray;

namespace AvaCodeStats.Views;

/// <summary>One quota, ready to show (Limits page and summary popup).</summary>
internal sealed class LimitItem(UsageSnapshot snapshot, QuotaInsight insight)
{
    public UsageSnapshot Snapshot { get; } = snapshot;
    public QuotaInsight Insight { get; } = insight;
    public PaceInfo Pace => Insight.Pace;
    public static LimitItem Create(AppHost host, UsageSnapshot snapshot, DateTimeOffset now) =>
        new(snapshot, host.InsightFor(snapshot, now));
    public SubscriptionKey Key => Snapshot.Key;

    public string Provider => ProviderFactory.DisplayName(Snapshot.ProviderId);
    public string Title => Snapshot.MetricName;
    /// <summary>First row of its group's card: no divider above it.</summary>
    public bool IsFirst { get; set; }
    public double LeftFraction => 1 - Math.Clamp(Snapshot.UsedFraction, 0, 1);
    public double TimeLeftFraction => 1 - Pace.ElapsedFraction;
    public string LeftPercent => !Insight.Current ? "—" : $"{LeftFraction * 100:0}%";
    public PaceStatus Status => Insight.Status;

    /// <summary>Counted quotas (Copilot) show counts; percentage-only limits (Claude, Codex) don't.</summary>
    public string Usage => Snapshot.ProviderId == CopilotQuotaParser.ProviderId || Snapshot.Entitlement != 100
        ? $"{Snapshot.Used:N0} of {Snapshot.Entitlement:N0} used"
        : $"{Snapshot.Used:0.#}% used";

    public string Age => Insight.Age.TotalMinutes < 1 ? "just now" : $"{Fmt.Countdown(Insight.Age)} ago";
    public string PaceText => Insight.State switch
    {
        ReadingState.ResetPending => "Awaiting new window",
        ReadingState.Stale => "Stale reading",
        ReadingState.Failed => "Refresh failed",
        ReadingState.Invalid => "Check reading",
        _ when Insight.RunsOut is { } at => $"Est. out in {Fmt.Countdown(at - Insight.AsOf)}",
        _ when Insight.Hourly && !Insight.Exhausted => $"{Fmt.Signed(Snapshot.UsedFraction - Pace.ElapsedFraction)} vs even pace",
        _ => PaceCalculator.Describe(Pace)
    };
    public string ResetIn => Snapshot.PeriodEndUtc <= Insight.AsOf ? "Passed" : Fmt.Countdown(Snapshot.PeriodEndUtc - Insight.AsOf);
    public string ResetText => Snapshot.PeriodEndUtc <= Insight.AsOf ? "Reset passed" :
        Insight.Current ? $"Resets in {ResetIn}" : "Reset unconfirmed";
    public string ResetTooltip => $"{(Insight.Current ? "Reset" : "Last reported reset")} · {Snapshot.PeriodEndUtc.ToLocalTime():dddd d MMM HH:mm}";
    public string Budget => Insight.Budget is { } b
        ? $"{b:0.##}{(Snapshot.Entitlement == 100 && Snapshot.ProviderId != CopilotQuotaParser.ProviderId ? "%" : "")}/{(Insight.Hourly ? "h" : "day")}"
        : "—";
    public string Guidance => !Insight.Current ? $"Last read {Age}  ·  Forecast paused" :
        Insight.Exhausted ? $"Available again {Snapshot.PeriodEndUtc.ToLocalTime():ddd HH:mm}" :
        Insight.Reduction is { } cut ? $"Reduce burn by {cut:0.#%} to {Budget}" :
        $"Budget to reset  ·  {Budget}";
    public string Detail => !Insight.Current ? $"{PaceText}  ·  {Guidance}. Refresh to check this quota." :
        Insight.RunsOut is { } at ? $"At the current average, this runs out {Fmt.Countdown(Snapshot.PeriodEndUtc - at)} early. {Guidance} until reset." :
        $"{Guidance}  ·  Last read {Age}";

    public Brush StatusBrush => ThemeService.Brush(Insight.Current ? ThemeService.Current.ForStatus(Status) : ThemeService.Current.TextSecondary);
    public Brush ProviderBrush => ThemeService.Brush(ThemeService.Current.ForProvider(Snapshot.ProviderId));

    public string StatusGlyph => Status switch
    {
        PaceStatus.UnderPace or PaceStatus.OnPace => Glyphs.Check,
        PaceStatus.SlightlyOver => Glyphs.Warning,
        PaceStatus.FarOver or PaceStatus.Exhausted => Glyphs.Error,
        _ => Glyphs.Info,
    };

    public static IReadOnlyList<LimitItem> For(AppHost host, string profile)
    {
        var now = DateTimeOffset.UtcNow;
        var s = host.Settings;
        return host.Collector.Latest.Values
            .Where(x => !x.Unlimited && x.Entitlement > 0 && s.InProfile(profile, x.ProviderId, x.AccountId)
                        && s.Subscriptions.Any(c => c.Enabled && c.Provider == x.ProviderId && c.Account == x.AccountId))
            .OrderBy(x => x.ProviderId).ThenBy(x => x.AccountId)
            .ThenBy(x => x.PeriodEndUtc - x.PeriodStartUtc).ThenBy(x => x.MetricName)
            .Select(x => Create(host, x, now))
            .ToList();
    }
}

/// <summary>
/// Quotas of one provider account, shown as one card. Groups and rows keep the order of the items given.
/// Folded, the card shows only the most pressing quota: exhausted first, then earliest runout, then pace and remaining quota.
/// </summary>
internal sealed class LimitGroup
{
    private LimitGroup(AppSettings settings, string providerId, string account, string? plan, string? profile, IReadOnlyList<LimitItem> items, bool collapsed)
    {
        Key = $"{providerId}:{account}";
        Name = ProviderFactory.DisplayName(providerId) + Privacy.Suffix(settings, providerId, account);
        Meta = string.Join("  ·  ", new[] { plan, profile }.Where(x => !string.IsNullOrEmpty(x)));
        Dot = ThemeService.Brush(ThemeService.Current.ForProvider(providerId));
        Items = items;
        CanCollapse = items.Count > 1;
        IsCollapsed = collapsed && CanCollapse;
        Rows = IsCollapsed ? [Worst(items)] : items;
        for (var i = 0; i < Rows.Count; i++) Rows[i].IsFirst = i == 0;
    }

    /// <summary>"provider:account", as stored in the collapsed-group settings.</summary>
    public string Key { get; }
    public string Name { get; }
    public string Meta { get; }
    public Brush Dot { get; }
    public IReadOnlyList<LimitItem> Items { get; }
    /// <summary>What the card shows: every quota, or only the most pressing one when folded.</summary>
    public IReadOnlyList<LimitItem> Rows { get; }
    public bool CanCollapse { get; }
    public bool IsCollapsed { get; }
    public string Chevron => IsCollapsed ? Glyphs.ChevronRight : Glyphs.ChevronDown;
    public string ToggleTip => IsCollapsed ? $"Show all {Items.Count} limits" : "Show only the most pressing limit";
    public string HiddenText => IsCollapsed ? $"+{Items.Count - 1} more" : "";

    /// <summary>The most pressing quota: exhausted first, then earliest runout, then pace and remaining quota.</summary>
    internal static LimitItem Worst(IEnumerable<LimitItem> items) => items
        .OrderByDescending(i => i.Insight.Exhausted)
        .ThenByDescending(i => i.Insight.AtRisk)
        .ThenBy(i => i.Insight.RunsOut)
        .ThenByDescending(i => AlertRules.Severity(i.Status))
        .ThenBy(i => i.LeftFraction)
        .ThenBy(i => i.Snapshot.PeriodEndUtc)
        .First();

    public static IReadOnlyList<LimitGroup> From(IEnumerable<LimitItem> items, AppSettings settings, bool showProfile, ICollection<string> collapsed) =>
        items.GroupBy(i => (i.Snapshot.ProviderId, i.Snapshot.AccountId))
            .Select(g => new LimitGroup(settings, g.Key.ProviderId, g.Key.AccountId, g.First().Snapshot.PlanName,
                showProfile ? Profiles.Label(settings.ProfileOf(g.Key.ProviderId, g.Key.AccountId)) : null, g.ToList(),
                collapsed.Contains($"{g.Key.ProviderId}:{g.Key.AccountId}")))
            .ToList();

    /// <summary>Folds or unfolds the group in <paramref name="collapsed"/> (a settings list).</summary>
    public void Toggle(List<string> collapsed)
    {
        if (!collapsed.Remove(Key)) collapsed.Add(Key);
    }
}
