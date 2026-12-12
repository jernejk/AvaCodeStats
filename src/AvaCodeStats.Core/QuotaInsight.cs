namespace AvaCodeStats.Core;

public enum ReadingState { Current, Stale, ResetPending, Failed, Invalid }

/// <summary>Current quota guidance. Never extrapolate across a reset or from an unreliable source.</summary>
public sealed record QuotaInsight(ReadingState State, PaceInfo Pace, TimeSpan Age, bool Hourly, DateTimeOffset AsOf)
{
    public bool Current => State == ReadingState.Current;
    public static string ResetDay(DateTimeOffset end, DateTimeOffset now, TimeZoneInfo zone)
    {
        var day = TimeZoneInfo.ConvertTime(end, zone).Date;
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        return (day - today).Days switch
        {
            0 => "Today",
            1 => "Tomorrow",
            _ => day.ToString("ddd d MMM")
        };
    }
    public bool Exhausted => Current && Pace.Status == PaceStatus.Exhausted;
    public DateTimeOffset? RunsOut => Current ? Pace.ProjectedExhaustionUtc : null;
    public bool AtRisk => Exhausted || RunsOut.HasValue;
    public PaceStatus Status => !Current ? PaceStatus.Unknown :
        AtRisk && Pace.Status == PaceStatus.OnPace ? PaceStatus.SlightlyOver : Pace.Status;
    public double? Budget => Current ? Pace.DailyBudgetLeft / (Hourly ? 24 : 1) : null;

    // Compare the sustainable rate to the average since the start of this window.
    public double? Reduction => RunsOut.HasValue && Pace.DaysLeft > 0
        ? Math.Clamp(1 - (RunsOut.Value - AsOf).TotalDays / Pace.DaysLeft, 0, 1)
        : null;

    public static QuotaInsight Evaluate(UsageSnapshot s, DateTimeOffset now, AppSettings settings, bool failed = false)
    {
        var age = now - s.TimestampUtc;
        // Allow for provider caches (Antigravity refreshes every ten minutes) and delayed polls.
        var tolerance = TimeSpan.FromMinutes(Math.Max(15, 3d * settings.PollMinutes));
        var state = s.Unlimited || !double.IsFinite(s.Entitlement) || s.Entitlement <= 0 || s.Used < 0 || !double.IsFinite(s.UsedFraction)
                    || s.PeriodStartUtc >= s.PeriodEndUtc || s.PeriodStartUtc - now > UsageSnapshot.PeriodJitter
                    || -age > UsageSnapshot.PeriodJitter ? ReadingState.Invalid
            : now >= s.PeriodEndUtc || s.PeriodStartUtc - s.TimestampUtc > UsageSnapshot.PeriodJitter ? ReadingState.ResetPending
            : failed ? ReadingState.Failed
            : age > tolerance ? ReadingState.Stale
            : ReadingState.Current;
        var pace = PaceCalculator.Calculate(s, now, settings.Thresholds);
        if (state != ReadingState.Current)
            pace = pace with { Status = PaceStatus.Unknown, ProjectedExhaustionUtc = null, DailyBudgetLeft = 0, ProjectedUsedAtReset = s.Used };
        return new(state, pace, age, s.PeriodEndUtc - s.PeriodStartUtc <= TimeSpan.FromDays(1), now);
    }

    public static IEnumerable<SubscriptionConfig> Missing(AppSettings settings, string profile, IEnumerable<UsageSnapshot> readings)
    {
        var known = readings.Select(x => (x.ProviderId, x.AccountId)).ToHashSet();
        return settings.Subscriptions.Where(c => c.Enabled && settings.InProfile(profile, c.Provider, c.Account)
            && !known.Contains((c.Provider, c.Account)));
    }
}
