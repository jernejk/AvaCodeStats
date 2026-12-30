using System.Windows.Media;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.Providers.GitHubCopilot;
using AvaCodeStats.Theming;
using AvaCodeStats.Tray;

namespace AvaCodeStats.Views;

/// <summary>One quota, ready to show (Limits page and summary popup).</summary>
internal sealed class LimitItem(UsageSnapshot snapshot, PaceInfo pace, DateTimeOffset now) : IKeyedRow
{
    public UsageSnapshot Snapshot { get; } = snapshot;
    public PaceInfo Pace { get; } = pace;
    public SubscriptionKey Key => Snapshot.Key;
    public ForecastRow? Forecast { get; set; }
    public object RowKey => Key;

    public string Provider => ProviderFactory.DisplayName(Snapshot.ProviderId);
    public string Title => Snapshot.MetricName;
    /// <summary>First row of its group's card: no divider above it.</summary>
    public bool IsFirst { get; set; }
    /// <summary>The provider, with the account when it has several.</summary>
    public string GroupName { get; set; } = ProviderFactory.DisplayName(snapshot.ProviderId);
    /// <summary>Has a star (see the Star style).</summary>
    public bool Starred { get; init; }
    /// <summary>In Starred, a quota that has lost its star is dimmed: it goes when the page is left.</summary>
    public double RowOpacity { get; init; } = 1;
    public string StarName => $"Star {GroupName}, {Title}";
    public string StarTip => Starred ? "Remove from Starred" : "Add to Starred";
    /// <summary>The row in words, for screen readers.</summary>
    public string Description => $"{GroupName}, {Title}: {LeftPercent} left, {PaceText}, {ResetText}";
    public double LeftFraction => 1 - Math.Clamp(Snapshot.UsedFraction, 0, 1);
    public double TimeLeftFraction => 1 - Pace.ElapsedFraction;
    public string LeftPercent => $"{LeftFraction * 100:0}%";
    public PaceStatus Status => Pace.Status;

    /// <summary>Counted quotas (Copilot) show counts; percentage-only limits (Claude, Codex) don't.</summary>
    public string Usage => Snapshot.ProviderId == CopilotQuotaParser.ProviderId || Snapshot.Entitlement != 100
        ? $"{Snapshot.Used:N0} of {Snapshot.Entitlement:N0} used"
        : $"{Snapshot.Used:0.#}% used";

    public string PaceText => PaceCalculator.Describe(Pace);
    /// <summary>The period is over and no newer reading has come in, so the numbers are still the old period's.</summary>
    public bool HasReset => Snapshot.PeriodEndUtc <= now;
    public string ResetText => HasReset ? "Has reset" : $"Resets in {Fmt.Countdown(Snapshot.PeriodEndUtc - now)}";
    public string ResetTooltip => (HasReset ? "Reset" : "Resets") + $" {Snapshot.PeriodEndUtc.ToLocalTime():dddd d MMM HH:mm}"
                                  + (HasReset ? "; waiting for a new reading" : "");

    public Brush StatusBrush => ThemeService.Brush(ThemeService.Current.ForStatus(Status));
    public Brush ProviderBrush => ThemeService.Brush(ThemeService.Current.ForProvider(Snapshot.ProviderId));

    public string StatusGlyph => Status switch
    {
        PaceStatus.UnderPace or PaceStatus.OnPace => Glyphs.Check,
        PaceStatus.SlightlyOver => Glyphs.Warning,
        PaceStatus.FarOver or PaceStatus.Exhausted => Glyphs.Error,
        _ => Glyphs.Info,
    };

    /// <summary>The quotas that a profile shows, and those of <paramref name="kept"/>.</summary>
    public static IReadOnlyList<LimitItem> For(AppHost host, string profile, ICollection<SubscriptionKey>? kept = null)
    {
        var now = DateTimeOffset.UtcNow;
        var s = host.Settings;
        return host.Collector.Latest.Values
            .Where(x => s.Shows(kept?.Contains(x.Key) == true ? Profiles.Unified : profile, x))
            .OrderBy(x => x.ProviderId).ThenBy(x => x.AccountId)
            .ThenBy(x => x.PeriodEndUtc - x.PeriodStartUtc).ThenBy(x => x.MetricName)
            .Select(x => new LimitItem(x, PaceCalculator.Calculate(x, now, s.Thresholds), now)
            {
                Starred = s.IsStarred(x.Key),
                RowOpacity = profile == Profiles.Starred && !s.IsStarred(x.Key) ? 0.5 : 1,
            })
            .ToList();
    }
}

/// <summary>
/// Quotas of one provider account, shown as one card. Groups and rows keep the order of the items given.
/// Folded, the card shows only the most pressing quota: worst pace, then least left, then soonest reset.
/// </summary>
internal sealed class LimitGroup : IKeyedRow
{
    private LimitGroup(AppSettings settings, string providerId, string account, string? plan, string? profile, IReadOnlyList<LimitItem> items, bool canCollapse, bool collapsed)
    {
        Key = $"{providerId}:{account}";
        Name = ProviderFactory.DisplayName(providerId) + Privacy.Suffix(settings, providerId, account);
        Plan = Fmt.Plan(plan);
        Profile = Plan.Length > 0 && profile is not null ? $"  ·  {profile}" : profile ?? "";
        Dot = ThemeService.Brush(ThemeService.Current.ForProvider(providerId));
        Items = items;
        CanCollapse = canCollapse && items.Count > 1;
        IsCollapsed = collapsed && CanCollapse;
        foreach (var item in items) item.GroupName = Name;
        Rows = IsCollapsed ? [Worst(items)] : items;
        for (var i = 0; i < Rows.Count; i++) Rows[i].IsFirst = i == 0;
    }

    /// <summary>"provider:account", as stored in the collapsed-group settings.</summary>
    public string Key { get; }
    public object RowKey => Key;
    public string Name { get; }
    public string Plan { get; }
    /// <summary>"Work" or "Personal" after the plan, in a list that has both; else empty.</summary>
    public string Profile { get; }
    public string Meta => Plan + Profile;
    public Brush Dot { get; }
    public IReadOnlyList<LimitItem> Items { get; }
    /// <summary>What the card shows: every quota, or only the most pressing one when folded.</summary>
    public IReadOnlyList<LimitItem> Rows { get; }
    public bool CanCollapse { get; }
    public bool IsCollapsed { get; }
    public string Chevron => IsCollapsed ? Glyphs.ChevronRight : Glyphs.ChevronDown;
    public string ToggleTip => IsCollapsed ? $"Show all {Items.Count} limits" : "Show only the most pressing limit";
    public string HiddenText => IsCollapsed ? $"+{Items.Count - 1} more" : "";
    /// <summary>The header in words, for screen readers.</summary>
    public string Description => CanCollapse ? $"{Name}, {Items.Count} limits, {(IsCollapsed ? "folded" : "unfolded")}" : Name;

    /// <summary>The most pressing quota: worst pace, then least left, then soonest reset.</summary>
    internal static LimitItem Worst(IEnumerable<LimitItem> items) => items
        .OrderByDescending(i => AlertRules.Severity(i.Status))
        .ThenBy(i => i.LeftFraction)
        .ThenBy(i => i.Snapshot.PeriodEndUtc)
        .First();

    /// <summary>The quotas by subscription. <paramref name="collapsed"/> holds the folded ones; null when none can be folded.</summary>
    public static IReadOnlyList<LimitGroup> From(IEnumerable<LimitItem> items, AppSettings settings, bool showProfile, ICollection<string>? collapsed) =>
        items.GroupBy(i => (i.Snapshot.ProviderId, i.Snapshot.AccountId))
            .Select(g => new LimitGroup(settings, g.Key.ProviderId, g.Key.AccountId, g.First().Snapshot.PlanName,
                showProfile ? Profiles.Label(settings.ProfileOf(g.Key.ProviderId, g.Key.AccountId)) : null, g.ToList(),
                collapsed is not null, collapsed?.Contains($"{g.Key.ProviderId}:{g.Key.AccountId}") == true))
            .ToList();

    /// <summary>Folds or unfolds the group in <paramref name="collapsed"/> (a settings list).</summary>
    public void Toggle(List<string> collapsed)
    {
        if (!collapsed.Remove(Key)) collapsed.Add(Key);
    }
}

/// <summary>A pool is an account status, not a limit to star, graph or rank.</summary>
internal sealed record CopilotPoolItem(string Account, string Title) : IKeyedRow
{
    public const string Status = "Org pool - no personal cap shown";
    public object RowKey => Account;
    public string StatusText => Status;

    public static IReadOnlyList<CopilotPoolItem> For(AppHost host, string profile) =>
        profile == Profiles.Starred ? [] : host.Collector.CopilotOrgPools
            .Where(pool => host.Settings.InProfile(profile, CopilotQuotaParser.ProviderId, pool.AccountId))
            .OrderBy(pool => pool.AccountId, StringComparer.OrdinalIgnoreCase)
            .Select(pool => new CopilotPoolItem(pool.AccountId,
                "GitHub Copilot" + Privacy.Suffix(host.Settings, CopilotQuotaParser.ProviderId, pool.AccountId)))
            .ToList();
}
