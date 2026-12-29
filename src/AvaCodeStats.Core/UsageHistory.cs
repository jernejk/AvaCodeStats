using AvaCodeStats.Core.Storage;

namespace AvaCodeStats.Core;

internal readonly record struct HistoryReading(DateTimeOffset TimestampUtc, double Used, double Entitlement,
    DateTimeOffset PeriodStartUtc, DateTimeOffset PeriodEndUtc)
{
    public static HistoryReading From(UsageSnapshot s) => new(s.TimestampUtc, s.Used, s.Entitlement, s.PeriodStartUtc, s.PeriodEndUtc);
    public double UsedFraction => Entitlement <= 0 ? 0 : Used / Entitlement;
    public bool IsLaterPeriodThan(HistoryReading previous) => PeriodStartUtc - previous.PeriodStartUtc > UsageSnapshot.PeriodJitter;
}

/// <summary>Full-resolution points and the statistic shown alongside a quota in the overview.</summary>
public sealed record OverviewLine(IReadOnlyList<(DateTimeOffset At, double Value)> Points, double Burned = 0, double? Average = null);

/// <summary>
/// Shared by Burn and Pace for the lifetime of one dashboard. Keep at most one span per quota,
/// bounded to 12 MiB of readings. The live reading, window and averages are reapplied on every request.
/// </summary>
public sealed class UsageHistory(UsageStore store)
{
    private readonly ReadingCache _cache = new(196608);

    internal sealed class ReadingCache(int capacity)
    {
        private sealed record Entry(DateTimeOffset From, DateTimeOffset Until, HistoryReading[] Rows);
        private readonly Dictionary<SubscriptionKey, Entry> _entries = [];
        private readonly Lock _gate = new();
        private long _revision;
        private int _size;

        public HistoryReading[]? Get(SubscriptionKey key, long revision, DateTimeOffset from, DateTimeOffset until)
        {
            lock (_gate)
            {
                return revision == _revision && _entries.TryGetValue(key, out var entry)
                    && entry.From <= from && entry.Until >= until ? entry.Rows : null;
            }
        }

        public void Add(SubscriptionKey key, long revision, DateTimeOffset from, DateTimeOffset until, HistoryReading[] rows)
        {
            lock (_gate)
            {
                // Loads can finish out of order. Keep the newest revision and the widest useful span.
                if (revision < _revision) return;
                if (revision > _revision)
                {
                    _entries.Clear();
                    _size = 0;
                    _revision = revision;
                }
                _entries.TryGetValue(key, out var old);
                if (old is not null && old.From <= from && old.Until >= until) return;
                // A dashboard larger than the budget revisits keys in the same order. Bypass excess
                // reads instead of evicting every entry immediately before it would have been reused.
                var size = _size - (old?.Rows.Length ?? 0) + rows.Length;
                if (size > capacity || (old is null && _entries.Count >= 128)) return;
                _entries[key] = new Entry(from, until, rows);
                _size = size;
            }
        }
    }

    private HistoryReading[] Read(SubscriptionKey key, DateTimeOffset from, DateTimeOffset until, CancellationToken ct)
    {
        var id = store.LastSampleId();
        if (_cache.Get(key, id, from, until) is { } cached) return cached;
        // Cover the moving right edge too. New inserts invalidate this span even inside the same minute.
        var end = new DateTimeOffset(until.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
        var rows = store.ReadHistory(key, from, end, ct);
        ct.ThrowIfCancellationRequested();
        _cache.Add(key, id, from, end, rows);
        return rows;
    }

    public OverviewLine Overview(UsageSnapshot current, DateTimeOffset from, DateTimeOffset to, bool pace, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        // Same two-hour baseline and millisecond, half-open store bounds as GetSamples.
        var baseline = Milliseconds(from.AddHours(-2));
        var until = Milliseconds(to.AddMinutes(1));
        var rows = Read(current.Key, baseline, until, ct);
        var live = HistoryReading.From(current);
        if (pace)
        {
            var points = UsageAnalytics.PaceLine(Merged(firstWins: false), to);
            return new OverviewLine(points, Average: UsageAnalytics.TimeAverage(points, from, to));
        }
        var used = UsageAnalytics.UsedLine(Merged(firstWins: false).Where(s => s.TimestampUtc >= from));
        return new OverviewLine(used, UsageAnalytics.BurnedInOrder(Merged(firstWins: true), from, to.AddMinutes(1)));

        static DateTimeOffset Milliseconds(DateTimeOffset value) => value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMillisecond));

        // The index already orders readings. Insert the live value after any equal timestamps.
        IEnumerable<HistoryReading> WithLive()
        {
            var inserted = false;
            for (var i = 0; i < rows.Length; i++)
            {
                if ((i & 1023) == 0) ct.ThrowIfCancellationRequested();
                var row = rows[i];
                if (row.TimestampUtc < baseline) continue;
                if (row.TimestampUtc >= until) break;
                if (!inserted && live.TimestampUtc < row.TimestampUtc)
                {
                    yield return live;
                    inserted = true;
                }
                yield return row;
            }
            if (!inserted) yield return live;
        }

        // Burn totals take the first duplicate. Lines take the last, after excluding invalid pace periods.
        IEnumerable<HistoryReading> Merged(bool firstWins)
        {
            HistoryReading? pending = null;
            foreach (var next in WithLive())
            {
                if (pace && (next.Entitlement <= 0 || next.PeriodEndUtc <= next.PeriodStartUtc)) continue;
                if (pending is { } last)
                {
                    if (next.TimestampUtc != last.TimestampUtc) yield return last;
                    else if (firstWins) continue;
                }
                pending = next;
            }
            if (pending is { } final) yield return final;
        }
    }
}
