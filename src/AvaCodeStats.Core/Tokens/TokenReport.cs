namespace AvaCodeStats.Core.Tokens;

public sealed record TokenTotals(long Input, long CacheRead, long CacheWrite, long Output, CostParts Cost)
{
    public long Total => Input + CacheRead + CacheWrite + Output;
    public long CachedInput => CacheRead;
    public long UncachedInput => Input + CacheWrite;
    public long Uncached => UncachedInput + Output;
    public double? HitRate => UncachedInput + CachedInput > 0 ? (double)CachedInput / (UncachedInput + CachedInput) : null;
    public (double Fresh, double Cached, double Output) Composition(bool cost) => cost
        ? (Cost.Input + Cost.CacheWrite, Cost.CacheRead, Cost.Output) : (UncachedInput, CachedInput, Output);

    public static TokenTotals Zero { get; } = new(0, 0, 0, 0, CostParts.Zero);
}

public sealed record GroupTotals(string Key, string ProviderId, int Sessions, TokenTotals Totals);

public sealed record Bucket(DateTimeOffset StartUtc, IReadOnlyDictionary<string, TokenTotals> ByProvider);

/// <summary>Aggregates token events for the Cost and Tokens views.</summary>
public sealed class TokenReport
{
    public required TokenTotals Totals { get; init; }
    public required int Sessions { get; init; }
    public required IReadOnlyList<GroupTotals> ByProvider { get; init; }
    public IReadOnlyDictionary<string, CostParts> CostBySource { get; init; } = new Dictionary<string, CostParts>();
    public required IReadOnlyList<GroupTotals> ByModel { get; init; }
    public required IReadOnlyList<Bucket> Buckets { get; init; }
    public required CostParts StandardSpeed { get; init; }
    public required CostParts FastSpeed { get; init; }
    public required IReadOnlyList<string> UnpricedModels { get; init; }

    /// <param name="bucket">Bucket width; buckets are aligned to local midnight/hour.</param>
    public static TokenReport Build(IReadOnlyList<TokenEvent> events, PriceTable prices,
        DateTimeOffset fromUtc, DateTimeOffset toUtc, TimeSpan bucket, TimeZoneInfo zone)
    {
        var totals = new Sum();
        var standard = new Sum();
        var fast = new Sum();
        var sessions = new HashSet<(string Source, string Session)>();
        var providerOf = new Dictionary<string, string>();
        var byProvider = new Dictionary<string, Sum>();
        var bySource = new Dictionary<string, Sum>();
        // Per tool and model: the same model used from two tools (Codex and Copilot) is two rows.
        var byModel = new Dictionary<(string Provider, string Model), Sum>();
        var buckets = new SortedDictionary<DateTimeOffset, Dictionary<string, Sum>>();
        var unpriced = new SortedSet<string>();

        var first = AlignLocal(fromUtc, bucket, zone);
        for (var b = first; b < toUtc; b = Next(b, bucket, zone)) buckets[b] = [];

        var slotQuarter = long.MinValue;
        Dictionary<string, Sum> slot = [];
        foreach (var e in events)
        {
            var c = prices.Cost(e);
            if (!c.Priced) unpriced.Add(e.Model);
            totals.Add(e, c);
            (e.Speed == "fast" ? fast : standard).Add(e, c);
            sessions.Add((e.Source, e.SessionId));

            if (!providerOf.TryGetValue(e.Source, out var provider)) providerOf[e.Source] = provider = e.ProviderId;
            For(byProvider, provider).Add(e, c, e.SessionId);
            For(bySource, e.Source).Add(e, c);
            For(byModel, (provider, e.Model)).Add(e, c, e.SessionId);

            // Time zones are whole quarter hours from UTC and change on one, so a quarter hour is always in one bucket.
            var quarter = e.TimestampUtc.UtcTicks / (15 * TimeSpan.TicksPerMinute);
            if (quarter != slotQuarter)
            {
                slotQuarter = quarter;
                slot = For(buckets, AlignLocal(e.TimestampUtc, bucket, zone));
            }
            For(slot, provider).Add(e, c);
        }

        return new TokenReport
        {
            Totals = totals.Totals,
            Sessions = sessions.Count,
            CostBySource = bySource.ToDictionary(kv => kv.Key, kv => kv.Value.Totals.Cost),
            ByProvider = byProvider.Select(kv => new GroupTotals(kv.Key, kv.Key, kv.Value.Sessions, kv.Value.Totals))
                .OrderByDescending(g => g.Totals.Cost.Total).ThenByDescending(g => g.Totals.Total).ToList(),
            ByModel = byModel.Select(kv => new GroupTotals(kv.Key.Model, kv.Key.Provider, kv.Value.Sessions, kv.Value.Totals))
                .OrderByDescending(g => g.Totals.Cost.Total).ThenByDescending(g => g.Totals.Total).ToList(),
            Buckets = buckets.Select(kv => new Bucket(kv.Key, kv.Value.ToDictionary(x => x.Key, x => x.Value.Totals))).ToList(),
            StandardSpeed = standard.Totals.Cost,
            FastSpeed = fast.Totals.Cost,
            UnpricedModels = unpriced.ToList(),
        };
    }

    private static TValue For<TKey, TValue>(IDictionary<TKey, TValue> all, TKey key) where TValue : new()
    {
        if (!all.TryGetValue(key, out var value)) all[key] = value = new TValue();
        return value;
    }

    /// <summary>Running totals, added to in place: records would be two new objects per event and total.</summary>
    private sealed class Sum
    {
        private readonly HashSet<string> _sessions = [];
        private long _input, _cacheRead, _cacheWrite, _output;
        private double _costInput, _costCacheRead, _costCacheWrite, _costOutput, _savings, _fastPremium;
        private bool _priced = true;

        public int Sessions => _sessions.Count;

        public TokenTotals Totals => new(_input, _cacheRead, _cacheWrite, _output,
            new CostParts(_costInput, _costCacheRead, _costCacheWrite, _costOutput, _savings, _priced, _fastPremium));

        public void Add(TokenEvent e, CostParts c, string? session = null)
        {
            _input += e.Input;
            _cacheRead += e.CacheRead;
            _cacheWrite += e.CacheWrite;
            _output += e.Output;
            _costInput += c.Input;
            _costCacheRead += c.CacheRead;
            _costCacheWrite += c.CacheWrite;
            _costOutput += c.Output;
            _savings += c.CacheSavings;
            _fastPremium += c.FastPremium;
            _priced &= c.Priced;
            if (session is not null) _sessions.Add(session);
        }
    }

    private static DateTimeOffset AlignLocal(DateTimeOffset utc, TimeSpan bucket, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(utc, zone);
        var aligned = bucket >= TimeSpan.FromDays(1)
            ? new DateTime(local.Year, local.Month, local.Day)
            : new DateTime(local.Year, local.Month, local.Day, local.Hour, 0, 0);
        return new DateTimeOffset(aligned, bucket < TimeSpan.FromDays(1) ? local.Offset : zone.GetUtcOffset(aligned)).ToUniversalTime();
    }

    private static DateTimeOffset Next(DateTimeOffset bucketStartUtc, TimeSpan bucket, TimeZoneInfo zone) =>
        AlignLocal(bucketStartUtc + bucket + TimeSpan.FromHours(bucket >= TimeSpan.FromDays(1) ? 2 : 0), bucket, zone);
}
