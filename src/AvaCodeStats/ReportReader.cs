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
    private readonly Dictionary<Key, Request> _cache = [];

    // A range may still be on screen in another view. Only the last reader leaving cancels the query.
    internal sealed class Request
    {
        private readonly CancellationTokenSource _stop = new();
        private int _readers;
        internal Task<Result> Work { get; }
        internal bool Reusable => !_stop.IsCancellationRequested && !Work.IsFaulted && !Work.IsCanceled;

        internal Request(Func<CancellationToken, Task<Result>> read) => Work = RunAsync(read);

        private async Task<Result> RunAsync(Func<CancellationToken, Task<Result>> read)
        {
            using (_stop) return await read(_stop.Token); // dispose back on the dispatcher
        }

        internal void Join() => _readers++;
        internal void Release()
        {
            if (--_readers == 0 && !Work.IsCompleted) _stop.Cancel();
        }
    }

    private readonly SemaphoreSlim _workers = new(2);
    internal int Loads { get; private set; }

    internal Request Read(AppSettings settings, string range, Request? current = null)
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
        if (!_cache.TryGetValue(key, out var report) || !report.Reusable) report = Start();
        if (report == current) return report;
        report.Join();
        current?.Release();
        return report;

        Request Start()
        {
            foreach (var stale in _cache.Keys.Where(k => k.Revision != key.Revision).ToList()) _cache.Remove(stale);
            if (_cache.Count >= 6 && !_cache.ContainsKey(key)) _cache.Remove(_cache.Keys.First());
            var bucket = hourly ? TimeSpan.FromHours(1) : TimeSpan.FromDays(1);
            Loads++;
            return _cache[key] = new Request(ct => Task.Run(async () =>
            {
                await _workers.WaitAsync(ct);
                try
                {
                    var data = TokenReport.Build(store.ReadEvents(from, to, sources, ct), new PriceTable(key.Prices),
                        from, to, bucket, key.Zone);
                    return new Result(data, days, bucket);
                }
                finally { _workers.Release(); }
            }, ct));
        }
    }
}
