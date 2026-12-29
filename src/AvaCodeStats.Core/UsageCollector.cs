using System.Collections.Concurrent;
using AvaCodeStats.Core.Providers;
using AvaCodeStats.Core.Storage;
using AvaCodeStats.Core.Providers.GitHubCopilot;
using AvaCodeStats.Core.Tokens;

namespace AvaCodeStats.Core;

/// <summary>Polls every provider, writes history, and keeps the latest snapshot per quota.</summary>
public sealed class UsageCollector(UsageStore store, TokenStore tokens)
{
    // Written by polls on background threads while the UI reads them.
    private readonly ConcurrentDictionary<SubscriptionKey, UsageSnapshot> _latest = new();
    private readonly ConcurrentDictionary<string, string> _errors = new();
    private readonly Lock _gate = new();
    private Task _poll = Task.CompletedTask;
    private IReadOnlyList<IUsageProvider> _polling = [];

    public UsageStore Store => store;
    public TokenStore Tokens => tokens;

    public IReadOnlyList<IUsageProvider> Providers { get; set; } = [];

    public IReadOnlyDictionary<SubscriptionKey, UsageSnapshot> Latest => _latest;

    /// <summary>Last error per provider account ("github-copilot:login"), cleared on success.</summary>
    public IReadOnlyDictionary<string, string> Errors => _errors;

    /// <summary>Fresh successful pool readings for configured Copilot accounts, separate from ranked limits.</summary>
    public IEnumerable<CopilotOrgPool> CopilotOrgPools => Providers.OfType<GitHubCopilotProvider>()
        .Where(p => !_errors.ContainsKey($"{p.ProviderId}:{p.AccountId}"))
        .Select(p => p.OrgPool)
        .OfType<CopilotOrgPool>();

    public DateTimeOffset? LastCollectedUtc { get; private set; }

    /// <summary>Also covers automatic refreshes and callers sharing a running poll.</summary>
    public bool IsCollecting { get { lock (_gate) return !_poll.IsCompleted; } }

    public event EventHandler? Updated;

    /// <summary>Seeds <see cref="Latest"/> from history so the UI has data before the first poll.</summary>
    public void LoadFromHistory()
    {
        foreach (var s in store.GetLatestPerKey())
            _latest[s.Key] = s;
    }

    /// <summary>Treats the newest recorded reading as the last collection (screenshot mode, which does not poll).</summary>
    public void UseHistoryAsLastCollection()
    {
        var values = _latest.Values;
        if (values.Count > 0) LastCollectedUtc = values.Max(s => s.TimestampUtc);
    }

    /// <summary>
    /// Reads every provider, on a background thread: storing a reading can have to wait for another program's write.
    /// Called while a poll is running, it waits for that one; only when the running poll started with other providers
    /// (a subscription was just switched on) does another follow it.
    /// </summary>
    public async Task CollectAsync(CancellationToken ct = default)
    {
        bool current;
        var waited = false;
        do
        {
            Task poll;
            lock (_gate)
            {
                // After waiting, the poll with the current providers will do: someone else who waited started it.
                if (_poll.IsCompleted && !(waited && _polling == Providers))
                {
                    var providers = _polling = Providers;
                    _poll = Task.Run(() => PollAsync(providers, ct), ct);
                }
                (poll, current) = (_poll, _polling == Providers);
            }
            await poll.WaitAsync(ct);
            waited = true;
        }
        while (!current);
    }

    private async Task PollAsync(IReadOnlyList<IUsageProvider> providers, CancellationToken ct)
    {
        var results = await Task.WhenAll(providers.Select(async p =>
        {
            try { return (p, snapshots: await p.FetchAsync(ct), error: (string?)null); }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                return (p, snapshots: (IReadOnlyList<UsageSnapshot>)[], error: e.Message);
            }
        }));

        foreach (var (p, snapshots, error) in results)
        {
            var id = $"{p.ProviderId}:{p.AccountId}";
            if (error is not null) { _errors[id] = error; continue; }
            _errors.TryRemove(id, out _);
            if (p is GitHubCopilotProvider copilot)
            {
                // Older builds stored the API login rather than a configured alias.
                // Do not take over that historical key if it is also separately configured.
                var legacy = copilot.ReportedLogin is { } login && !providers.Any(other =>
                    !ReferenceEquals(other, p) && other.ProviderId == p.ProviderId
                    && SameLogin(other.AccountId, login)) ? login : null;
                var live = snapshots.Select(s => s.Key).ToHashSet();
                foreach (var key in _latest.Keys.Where(k => k.ProviderId == p.ProviderId
                    && (SameLogin(k.AccountId, p.AccountId) || SameLogin(k.AccountId, legacy))
                    && !live.Contains(k)))
                    _latest.TryRemove(key, out _);
            }
            foreach (var s in snapshots)
            {
                store.Add(s);
                _latest[s.Key] = s;
            }
        }
        LastCollectedUtc = DateTimeOffset.UtcNow;
        Updated?.Invoke(this, EventArgs.Empty);
    }

    private static bool SameLogin(string left, string? right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The quota for the tray: the configured one, else the one in the most trouble
    /// (worst pace status, then furthest over pace as a share of its quota, then most used).
    /// </summary>
    public UsageSnapshot? PickTray(string? configuredKey, Func<UsageSnapshot, bool>? include = null, PaceThresholds? thresholds = null)
    {
        include ??= _ => true;
        if (SubscriptionKey.TryParse(configuredKey) is { } k && _latest.TryGetValue(k, out var chosen) && include(chosen))
            return chosen;

        var now = DateTimeOffset.UtcNow;
        return _latest.Values
            .Where(s => !s.Unlimited && s.Entitlement > 0 && include(s))
            .Select(s => (s, pace: PaceCalculator.Calculate(s, now, thresholds)))
            .OrderByDescending(x => AlertRules.Severity(x.pace.Status))
            .ThenByDescending(x => x.pace.Delta / x.s.Entitlement)
            .ThenByDescending(x => x.s.UsedFraction)
            .Select(x => x.s)
            .FirstOrDefault();
    }
}
