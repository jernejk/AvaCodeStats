namespace AvaCodeStats.Core.News;

/// <summary>All amounts are points of the measured weekly limit, rates are points per hour.</summary>
public sealed record ResetScenario(ResetSignal Signal, UsageSnapshot Weekly, DateTimeOffset Now,
    IReadOnlyList<UsageSnapshot> ShortLimits)
{
    public double ScheduledHours => (Weekly.PeriodEndUtc - Now).TotalHours;
    public double EarlyHours => (Signal.Deadline - Now).TotalHours;
    public double ScheduledRate => Weekly.Remaining / ScheduledHours;
    public double EarlyRate => Weekly.Remaining / EarlyHours;
    public double Multiplier => ScheduledHours / EarlyHours;
    public double NormalSpend => ScheduledRate * EarlyHours;
    public double AtRisk => Weekly.Remaining - NormalSpend;
    public double? ObservedRate => Observed(Weekly, Now);
    public double ScheduledLead => Lead(Weekly.PeriodEndUtc);
    public double EarlyLead => Lead(Signal.Deadline);

    private double Lead(DateTimeOffset end) =>
        Weekly.UsedFraction * (end - Weekly.PeriodStartUtc).TotalHours - (Now - Weekly.PeriodStartUtc).TotalHours;

    public (double Spend, double Reserve, double Daily) Plan(double extraFraction)
    {
        var reserve = AtRisk * (1 - Math.Clamp(extraFraction, 0, 1));
        return (Weekly.Remaining - reserve, reserve, Math.Min(reserve, reserve * 24 / (ScheduledHours - EarlyHours)));
    }

    private static bool Current(UsageSnapshot s, DateTimeOffset now) =>
        s.ProviderId == "codex" && !s.Unlimited && s.Entitlement == 100 && s.Used is >= 0 and <= 100
        && s.PeriodStartUtc <= s.TimestampUtc && s.TimestampUtc <= now && now < s.PeriodEndUtc
        && now - s.TimestampUtc <= TimeSpan.FromHours(1);

    // Wall time since the last poll cannot move an observation past the 3% grace period.
    public static double? Observed(UsageSnapshot s, DateTimeOffset now)
    {
        var elapsed = s.TimestampUtc - s.PeriodStartUtc;
        return Current(s, now) && elapsed / (s.PeriodEndUtc - s.PeriodStartUtc) >= .03
            ? s.Used / elapsed.TotalHours : null;
    }

    public static bool Applicable(UsageSnapshot s, ResetSignal? signal, DateTimeOffset now) =>
        signal != null && signal.Active(now) && Current(s, now) && s.Remaining > 0
        && s.MetricId is "secondary_10080" or "primary_10080" && s.PeriodEndUtc - s.PeriodStartUtc == TimeSpan.FromDays(7)
        && s.PeriodStartUtc < signal.Posted && signal.Deadline < s.PeriodEndUtc
        && (signal.Deadline - now).TotalMinutes >= 1;

    /// <summary>Only the most recent successful live response can confirm this account, never replayed history.</summary>
    public static ResetScenario? Create(UsageSnapshot s, IReadOnlyList<UsageSnapshot> confirmed,
        ResetSignal? signal, DateTimeOffset now)
    {
        if (signal is not { Conflict: false } || !Applicable(s, signal, now) || !confirmed.Contains(s)) return null;
        var caps = confirmed.Where(x => x.AccountId == s.AccountId && Current(x, now)
            && x.PeriodEndUtc - x.PeriodStartUtc < TimeSpan.FromDays(7)).OrderBy(x => x.Remaining).ToArray();
        return new(signal, s, now, caps);
    }
}
