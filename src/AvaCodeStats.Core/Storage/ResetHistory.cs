namespace AvaCodeStats.Core.Storage;

/// <summary>Share the same local history between Resets and News. Keep events, not months of raw samples.</summary>
public sealed class ResetHistory(UsageStore store)
{
    private sealed record Entry(DateTimeOffset Until, DateTimeOffset? Future, DateTimeOffset Tail, List<ObservedReset> Events, bool Dirty = false);
    private readonly Dictionary<SubscriptionKey, Entry> _cache = [];
    private long _cursor = -1;
    public int Loads { get; private set; }

    public Task<IReadOnlyList<ObservedReset>> ReadAsync(IEnumerable<SubscriptionKey> keys, DateTimeOffset now)
    {
        var selected = keys.Distinct().ToArray();
        if (selected.Length == 0) return Task.FromResult<IReadOnlyList<ObservedReset>>([]);
        return Task.Run<IReadOnlyList<ObservedReset>>(() =>
        {
            lock (_cache)
            {
                var (cursor, changes) = store.ChangesSince(_cursor);
                if (cursor < _cursor) _cache.Clear();
                foreach (var (key, stamp) in changes)
                {
                    if (!_cache.TryGetValue(key, out var old)) continue;
                    if (stamp <= old.Until || old.Future != null) _cache.Remove(key);
                    else _cache[key] = old with { Dirty = true };
                }
                _cursor = cursor;
                return selected.SelectMany(key => Read(key, now)).Where(e => (now - e.At).TotalDays is >= 0 and < 90)
                    .OrderByDescending(e => e.At).ToArray();
            }
        });
    }

    private List<ObservedReset> Read(SubscriptionKey key, DateTimeOffset now)
    {
        if (_cache.TryGetValue(key, out var prior) && now >= prior.Until && !(prior.Future <= now))
        {
            if (!prior.Dirty) return prior.Events;
        }
        else prior = null;
        // Revisit the last pair on append, as its successor can confirm a drop or rule it out.
        var from = prior?.Tail ?? now.AddDays(-125);
        var rows = store.GetSamples(key, from, DateTimeOffset.MaxValue);
        Loads++;
        var events = prior?.Events.Where(e => e.Before.TimestampUtc < from && (now - e.At).TotalDays < 90).ToList() ?? [];
        events.AddRange(ResetLog.Read(rows, now));
        var future = rows.FirstOrDefault(s => s.TimestampUtc > now)?.TimestampUtc;
        // Keep the last nonzero reading in reach while a rolled-forward zero awaits confirmation.
        var index = rows.Count - 2;
        while (index > 0 && rows[index].Used == 0) index--;
        var tail = index >= 0 ? rows[index].TimestampUtc : from;
        _cache[key] = new(now, future, tail, events);
        return events;
    }
}
