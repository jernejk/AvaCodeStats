using System.Net;
using System.Text.Json;

namespace AvaCodeStats.Core.News;

public readonly record struct NewsOptions(bool Forecast, bool Codex, bool Claude, bool Grok,
    bool CodexPosts = false, bool AntigravityPosts = false)
{
    public static NewsOptions From(AppSettings settings, DateTimeOffset now, string? profile = null)
    {
        if (settings.NewsSnoozedUntil > now) return default;
        bool Enabled(string provider) => settings.Subscriptions.Any(s => s.Enabled && s.Provider == provider
            && (profile == null || settings.InProfile(profile, provider, s.Account)));
        return new(settings.ResetForecasts && settings.CodexLiveUsage && Enabled("codex"),
            settings.LabNews && Enabled("codex"), settings.LabNews && Enabled("claude-code"),
            settings.LabNews && Enabled("grok-bot"), settings.ResetAnnouncements && Enabled("codex"),
            settings.ResetAnnouncements && Enabled("antigravity"));
    }

    public bool Includes(string provider) => provider switch
    {
        "codex" => Codex, "claude-code" => Claude, "grok-bot" => Grok, _ => false,
    };

    public bool IncludesPosts(string provider) => provider switch
    {
        "codex" => CodexPosts, "antigravity" => AntigravityPosts, _ => false,
    };

    public bool IncludesFeed(string key) => key switch
    {
        "forecast" => Forecast, "codex-posts" => CodexPosts, "antigravity-posts" => AntigravityPosts,
        _ => Includes(key),
    };
}

public sealed record FeedCheck(string Key, DateTimeOffset Attempt, DateTimeOffset? Success);
public sealed record Bulletin(LabUpdate Update, bool IsNew);
public sealed record NewsView(ResetSignal? Signal, IReadOnlyList<Bulletin> Items)
{
    public static readonly NewsView Empty = new(null, []);
    public IReadOnlyList<ResetPost> Posts { get; init; } = [];
    public IReadOnlyList<FeedCheck> Checks { get; init; } = [];
    public NewsView Filter(NewsOptions options, DateTimeOffset now) => new(
        options.Forecast && Signal?.Active(now) == true ? Signal : null,
        Items.Where(x => options.Includes(x.Update.Provider) && x.Update.Visible(now)).ToList())
    {
        Posts = Posts.Where(x => options.IncludesPosts(x.Provider) && x.Visible(now)).ToArray(),
        Checks = Checks.Where(c => options.IncludesFeed(c.Key) && c.Attempt <= now).ToArray(),
    };
}

/// <summary>Dashboard only. Own HTTP client and cache, no reference to quota storage or provider connections.</summary>
public sealed class PublicNews(string path, Func<string, CancellationToken, Task<byte[]?>>? fetch = null)
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
        AutomaticDecompression = DecompressionMethods.All, MaxResponseHeadersLength = 32
    });
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, DateTimeOffset> _attempt = [];
    private Cache? _cache;
    private readonly HashSet<string> _highlight = [];
    private static readonly string[] Providers = ["codex", "claude-code", "grok-bot"];
    private static readonly Dictionary<string, string> PostFeeds = new()
    {
        ["codex"] = ResetPost.CodexFeed, ["antigravity"] = ResetPost.AntigravityFeed,
    };
    private sealed class Cache
    {
        public ResetSignal? Signal { get; set; }
        public List<ResetPost> Posts { get; set; } = [];
        public List<LabUpdate> Releases { get; set; } = [];
        public Dictionary<string, DateTimeOffset> Checked { get; set; } = [];
        public Dictionary<string, DateTimeOffset> Seen { get; set; } = [];
        public Dictionary<string, DateTimeOffset> Highlighted { get; set; } = [];
    }

    private Cache Load()
    {
        try
        {
            if (new FileInfo(path) is { Exists: true, Length: <= 262144 })
            {
                var cache = JsonSerializer.Deserialize<Cache>(File.ReadAllBytes(path));
                if (cache is { Releases: not null, Posts: not null, Checked: not null, Seen: not null, Highlighted: not null }
                    && cache.Posts.Count <= 200 && cache.Posts.All(x => x != null)
                    && cache.Releases.All(x => x is { Url: not null, Title: not null, Detail: not null })) return cache;
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
        return new();
    }

    private bool Save(Cache cache)
    {
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(cache);
            if (bytes.Length > 262144) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public async Task<NewsView> RefreshAsync(NewsOptions options, DateTimeOffset now, CancellationToken token, bool manual = false)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (options == default) { _highlight.Clear(); return NewsView.Empty; }
            var cache = _cache ??= Load();
            bool Due(Dictionary<string, DateTimeOffset> times, string key, int minutes) =>
                !times.TryGetValue(key, out var last) || last > now || (now - last).TotalMinutes >= minutes;
            bool ShouldRead(string key, int cadence) => options.IncludesFeed(key) &&
                Due(_attempt, key, manual ? 1 : 15) && (manual || Due(cache.Checked, key, cadence));
            var check = options.Forecast && Due(_attempt, "forecast", manual ? 1 : 15);
            var providers = Providers.Where(p => ShouldRead(p, 360)).ToList();
            var posts = PostFeeds.Where(pair => ShouldRead(pair.Key + "-posts", 15)).ToList();
            if (check || providers.Count > 0 || posts.Count > 0)
            {
                var requests = posts.Select(p => p.Value).ToList();
                if (check) requests.AddRange([ResetSignal.ForecastUrl, ResetSignal.StatusUrl]);
                if (providers.Contains("codex")) requests.Add(ReleaseFeed.OpenAi);
                if (providers.Contains("claude-code")) requests.Add(ReleaseFeed.Claude);
                var replies = requests.ToDictionary(url => url, url => ReadAsync(url, token));
                await Task.WhenAll(replies.Values).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                byte[]? Reply(string url) => replies[url].Result;

                if (check)
                {
                    _attempt["forecast"] = now;
                    var a = Reply(ResetSignal.ForecastUrl);
                    var b = Reply(ResetSignal.StatusUrl);
                    // Keep a still-fresh signal through an outage, never through a withdrawal.
                    if (a != null || b != null || cache.Signal?.Active(now) != true)
                        cache.Signal = ResetSignal.Resolve(a, b, now);
                    if (ResetSignal.HasFreshResponse(a, b, now)) cache.Checked["forecast"] = now;
                }
                cache.Posts.RemoveAll(post => !post.Visible(now));
                foreach (var (provider, url) in posts)
                {
                    var key = provider + "-posts";
                    _attempt[key] = now;
                    if (ResetPost.Parse(provider, Reply(url), now) is not { } parsed) continue;
                    cache.Checked[key] = now;
                    var updated = parsed.Select(x => x.Id).ToHashSet();
                    cache.Posts.RemoveAll(post => post.Provider == provider && updated.Contains(post.Id));
                    cache.Posts.AddRange(parsed);
                }
                cache.Posts = cache.Posts.OrderByDescending(p => p.Posted).Take(200).ToList();
                foreach (var p in providers)
                {
                    _attempt[p] = now;
                    IReadOnlyList<LabUpdate>? items = p == "grok-bot" ? [] :
                        Reply(p == "codex" ? ReleaseFeed.OpenAi : ReleaseFeed.Claude) is { } bytes
                            ? ReleaseFeed.Parse(p, bytes, now) : null;
                    if (items == null) continue;
                    var seeded = cache.Checked.TryGetValue(p, out var last) && last <= now;
                    cache.Checked[p] = now;
                    cache.Releases.RemoveAll(x => x.Provider == p || !x.Visible(now));
                    cache.Releases.AddRange(items);
                    foreach (var item in items.Concat(ReleaseFeed.Offers).Where(x => x.Provider == p && x.Visible(now))
                        .OrderByDescending(x => x.Kind == NewsKind.Launch))
                    {
                        var unseen = item.Ids.Where(id => !cache.Seen.ContainsKey(id)).ToList();
                        foreach (var id in item.Ids) cache.Seen[id] = item.Expires;
                        var slot = item.Kind == NewsKind.Launch ? p : p + "-minor";
                        if (!seeded || unseen.Count == 0 || (now - item.Published).TotalHours >= 48
                            || !Due(cache.Highlighted, slot, 1440)) continue;
                        cache.Highlighted[slot] = cache.Highlighted[p + "-minor"] = now;
                        _highlight.UnionWith(unseen);
                    }
                }
                cache.Seen = cache.Seen.Where(x => x.Value > now).OrderByDescending(x => x.Value)
                    .Take(512).ToDictionary();
                _highlight.IntersectWith(cache.Seen.Keys);
                if (!Save(cache)) _highlight.Clear();
            }

            var news = cache.Releases.Concat(ReleaseFeed.Offers)
                .Where(x => options.Includes(x.Provider) && x.Visible(now))
                .OrderByDescending(x => x.Kind == NewsKind.Boost).ThenByDescending(x => x.Published)
                .Select(x => new Bulletin(x, (now - x.Published).TotalHours < 48 && x.Ids.Any(_highlight.Contains))).Take(8).ToList();
            var checks = new List<FeedCheck>();
            foreach (var key in cache.Checked.Keys.Union(_attempt.Keys).Where(options.IncludesFeed).Order())
            {
                DateTimeOffset? success = cache.Checked.TryGetValue(key, out var last) && last <= now ? last : null;
                var attempt = _attempt.TryGetValue(key, out var tried) ? tried : success;
                if (attempt <= now) checks.Add(new(key, attempt.Value, success));
            }
            return new NewsView(cache.Signal, news)
            {
                Posts = cache.Posts.OrderByDescending(p => p.Posted).DistinctBy(p => (p.Provider, p.Id)).ToArray(),
                Checks = checks,
            }.Filter(options, now);
        }
        finally { _gate.Release(); }
    }

    private async Task<byte[]?> ReadAsync(string url, CancellationToken token)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(TimeSpan.FromSeconds(12));
            if (fetch != null) return await fetch(url, limit.Token).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("usage-monitor/1.0");
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            int max = url is ReleaseFeed.OpenAi or ReleaseFeed.Claude ? 2097152 : 262144;
            if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > max) return null;
            await response.Content.LoadIntoBufferAsync(max, limit.Token).ConfigureAwait(false);
            return await response.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException) { return null; }
    }
}
