using System.Text.Json;
using AvaCodeStats.Core;
using AvaCodeStats.Core.Tokens;

namespace AvaCodeStats;

/// <summary>One in-flight or finished calculation per range for Limits, Tokens and Cost. Called on the dispatcher.</summary>
internal sealed class ReportReader(TokenStore store)
{
    internal sealed record Result(TokenReport Report, int Days, TimeSpan Bucket);
    private sealed record Key(DateTimeOffset From, DateTimeOffset To, TimeZoneInfo Zone, string Sources,
        List<ModelPrice> Prices, long Revision);
    private readonly Dictionary<Key, Task<Result>> _cache = [];
    private readonly SemaphoreSlim _workers = new(2);
    internal int Loads { get; private set; }

    internal Task<Result> Read(AppSettings settings, string range)
    {
        var sources = settings.ActiveSources();
        var now = DateTimeOffset.Now;
        var days = range switch { "24h" => 1, "7d" => 7, "90d" => 90, _ => 30 };
        var hourly = days == 1;
        var to = hourly ? now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(1)
            : new DateTimeOffset(now.Date.AddDays(1));
        var from = hourly ? to.AddHours(-24) : new DateTimeOffset(now.Date.AddDays(1 - days));
        var key = new Key(from, to, TimeZoneInfo.Local, JsonSerializer.Serialize(sources.Order(StringComparer.Ordinal)),
            settings.Pricing, store.Revision);
        if (_cache.TryGetValue(key, out var report) && !report.IsFaulted) return report;
        foreach (var stale in _cache.Keys.Where(k => k.Revision != key.Revision).ToList()) _cache.Remove(stale);
        if (_cache.Count >= 6) _cache.Remove(_cache.Keys.First());
        var bucket = hourly ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1);
        Loads++;
        return _cache[key] = Task.Run(async () =>
        {
            await _workers.WaitAsync();
            try
            {
                var data = TokenReport.Build(store.GetEvents(from, to, sources), new PriceTable(key.Prices),
                    from, to, bucket, key.Zone);
                return new Result(data, days, bucket);
            }
            finally { _workers.Release(); }
        });
    }
}
