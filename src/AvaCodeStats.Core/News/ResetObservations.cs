namespace AvaCodeStats.Core.News;

/// <summary>A decrease may be a correction or an early reset without a changed deadline.
/// Either invalidates an earlier spending plan. Neither turns a post into a confirmed reset.</summary>
public sealed class ResetObservations
{
    private readonly Dictionary<SubscriptionKey, UsageSnapshot> _last = [];
    private readonly Dictionary<SubscriptionKey, DateTimeOffset> _drops = [];

    /// <summary>Look back once after startup so a same-window drop also survives a restart.</summary>
    public void Restore(IEnumerable<UsageSnapshot> orderedHistory)
    {
        UsageSnapshot? previous = null;
        foreach (var item in orderedHistory)
        {
            if (previous != null && item.Key == previous.Key && item.TimestampUtc > previous.TimestampUtc
                && item.Used < previous.Used && item.TimestampUtc > _drops.GetValueOrDefault(item.Key))
                _drops[item.Key] = item.TimestampUtc;
            previous = item;
        }
    }

    public void Observe(IEnumerable<UsageSnapshot> readings)
    {
        foreach (var item in readings.Where(s => s.ProviderId == "codex" && s.PeriodEndUtc - s.PeriodStartUtc == TimeSpan.FromDays(7)))
        {
            if (_last.TryGetValue(item.Key, out var previous))
            {
                if (item.TimestampUtc <= previous.TimestampUtc) continue;
                if (item.Used < previous.Used) _drops[item.Key] = item.TimestampUtc;
            }
            _last[item.Key] = item;
        }
    }

    public bool Superseded(SubscriptionKey key, ResetSignal signal) =>
        _drops.TryGetValue(key, out var drop) && drop >= signal.Posted;
}
