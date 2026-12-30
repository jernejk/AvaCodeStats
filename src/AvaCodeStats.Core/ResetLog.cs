using AvaCodeStats.Core.News;

namespace AvaCodeStats.Core;

/// <summary>Derived from two local readings. Public posts are joined only for display.</summary>
public sealed record ObservedReset(UsageSnapshot Before, UsageSnapshot After, DateTimeOffset At, bool Early)
{
    public SubscriptionKey Key => Before.Key;
    public TimeSpan Window => Before.PeriodEndUtc - Before.PeriodStartUtc;
    public bool Long => Window.TotalDays >= 6;
    public double Returned => Early ? Before.UsedFraction - After.UsedFraction : 0;
    // A laptop may have been asleep for most of the week. Only use a recent closing reading.
    public double? Left => !Early && Long && (Before.PeriodEndUtc - Before.TimestampUtc).TotalHours <= Math.Max(12, Window.TotalHours * .05)
        ? Math.Max(0, 1 - Before.UsedFraction) : null;

    public ResetPost? Nearby(IEnumerable<ResetPost> posts, DateTimeOffset now) => !Early ? null :
        posts.Where(p => p.Provider == Key.ProviderId && p.Automatic
            && (p.Posted - At).TotalHours is >= -3 and <= 6 && p.Visible(now))
            .MinBy(p => (p.Posted - At).Duration());
}

public static class ResetLog
{
    public static bool Valid(UsageSnapshot s) =>
        !s.Unlimited && s.Entitlement > 0 && double.IsFinite(s.Entitlement) && double.IsFinite(s.UsedFraction)
        && s.Used >= 0 && s.PeriodEndUtc > s.PeriodStartUtc
        && s.TimestampUtc - s.PeriodStartUtc >= -UsageSnapshot.PeriodJitter && s.TimestampUtc <= s.PeriodEndUtc;

    private static bool Comparable(UsageSnapshot a, UsageSnapshot b) =>
        a.Key == b.Key && b.TimestampUtc > a.TimestampUtc && a.Entitlement == b.Entitlement
        && (string.IsNullOrEmpty(a.PlanName) || string.IsNullOrEmpty(b.PlanName)
            || string.Equals(a.PlanName, b.PlanName, StringComparison.OrdinalIgnoreCase))
        && Math.Abs(((a.PeriodEndUtc - a.PeriodStartUtc) - (b.PeriodEndUtc - b.PeriodStartUtc)).TotalHours)
            <= Math.Max(1, (b.PeriodEndUtc - b.PeriodStartUtc).TotalHours * .12);

    /// <summary>One limit, in collection order. Never extrapolate missing weeks from a calendar.</summary>
    public static IEnumerable<ObservedReset> Read(IReadOnlyList<UsageSnapshot> samples, DateTimeOffset now)
    {
        for (int i = 1; i < samples.Count; i++)
        {
            var a = samples[i - 1];
            var b = samples[i];
            if ((i > 1 && samples[i - 2].TimestampUtc == a.TimestampUtc) ||
                (i + 1 < samples.Count && samples[i + 1].TimestampUtc == b.TimestampUtc)) continue;
            if (b.TimestampUtc > now || !Valid(a) || !Valid(b) || !Comparable(a, b) || a.UsedFraction < .005) continue;
            var length = b.PeriodEndUtc - b.PeriodStartUtc;
            double drift = Math.Max(600, length.TotalSeconds * .01);
            double moved = (b.PeriodEndUtc - a.PeriodEndUtc).TotalSeconds;
            if (moved < -drift || moved > length.TotalSeconds + drift) continue;

            var at = b.TimestampUtc;
            if (moved > drift)
            {
                if (b.PeriodStartUtc >= a.TimestampUtc && b.PeriodStartUtc < at) at = b.PeriodStartUtc;
                if ((a.PeriodEndUtc - at).TotalSeconds <= Math.Max(600, length.TotalSeconds * .002))
                {
                    // Offline Codex logs and Grok Bot may advance a stale deadline with an assumed zero.
                    // Only count that window once we also see usage in it.
                    var observed = b;
                    if (b.Used == 0 && b.ProviderId is "codex" or "grok-bot")
                    {
                        for (var j = i + 1; j < samples.Count; j++)
                        {
                            var later = samples[j];
                            if (later.TimestampUtc > now || !later.SamePeriodAs(b) || !Comparable(b, later) || !Valid(later)) break;
                            if (later.Used > 0) { observed = later; break; }
                        }
                        if (observed.Used == 0) continue;
                    }
                    yield return new(a, observed, a.PeriodEndUtc < b.TimestampUtc ? a.PeriodEndUtc : at, false);
                    continue;
                }
                if (b.UsedFraction >= a.UsedFraction) continue;
            }
            else if (a.Used - b.Used <= a.Entitlement * .10 || at >= a.PeriodEndUtc) continue;

            var next = i + 1 < samples.Count ? samples[i + 1] : null;
            if (next == null || next.TimestampUtc > now || !Valid(next) || !Comparable(b, next))
            {
                // A drop on an unchanged deadline needs another reading to distinguish a correction.
                if (moved <= drift) continue;
            }
            else if (Math.Abs((next.PeriodEndUtc - a.PeriodEndUtc).TotalSeconds) <= drift &&
                next.UsedFraction > a.UsedFraction - .05 &&
                (moved > drift || (next.TimestampUtc - b.TimestampUtc).TotalSeconds <= Math.Min(3600, length.TotalSeconds * .1)))
                continue;
            yield return new(a, b, at, true);
        }
    }
}
