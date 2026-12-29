using System.Text;
using AvaCodeStats.Core.News;
using static AvaCodeStats.Core.Tests.ResetScenarioTests;

namespace AvaCodeStats.Core.Tests;

public sealed class PublicNewsTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), $"public-news-test-{Guid.NewGuid():N}.json");
    public void Dispose() => File.Delete(_cache);
    private static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
    private static byte[] Rss(string title, string slug = "release") => Bytes($"""
        <rss><channel><item><title><![CDATA[{title}]]></title><link>https://openai.com/index/{slug}/</link>
        <pubDate>Tue, 29 Dec 2026 01:00:00 GMT</pubDate></item></channel></rss>
        """);
    private static readonly NewsOptions Codex = new(false, true, false, false);

    [Fact]
    public void Strict_official_launches_and_expiration()
    {
        var launch = Rss("Introducing GPT‑6.3 Luna, Terra, Sol and Astra");
        var item = Assert.Single(ReleaseFeed.Parse("codex", launch, Now)!);
        Assert.Equal("Luna 6.3 · Terra 6.3 · Sol 6.3 · Astra 6.3", item.Detail);
        Assert.Empty(ReleaseFeed.Parse("codex", launch, Now.AddDays(14))!);
        Assert.Empty(ReleaseFeed.Parse("codex", launch, Now.AddDays(-1))!);
        foreach (var title in new[] { "Benchmarking GPT-6.3 Sol", "GPT-6.3 Astra is now cheaper", "Meet Skydive", "Codex CLI update" })
            Assert.Empty(ReleaseFeed.Parse("codex", Rss(title), Now)!);
        var feature = Assert.Single(ReleaseFeed.Parse("codex", Rss("Meet Skydive", "meet-skydive"), Now)!);
        Assert.Equal(NewsKind.Feature, feature.Kind);
        Assert.False(feature.Visible(Now.AddDays(7)));
        foreach (var offer in ReleaseFeed.Offers)
        {
            Assert.False(offer.Visible(offer.Published.AddSeconds(-1)));
            Assert.True(offer.Visible(offer.Published));
            Assert.False(offer.Visible(offer.Expires));
        }
    }

    [Fact]
    public void Claude_groups_linked_models_and_excludes_mentions()
    {
        var bytes = Bytes("""
            ### December 29, 2026
            * We’ve launched **[Claude Opus 5.6](/opus)** and **[Claude Sonnet 5.6](/sonnet)**
            * Changes to Claude Haiku 5.6
            * We've launched Claude Opus 5.6, an update to Claude Opus 5.5
            * We launched Claude Code support for Claude Fable 5.6
            * Introducing Claude Haiku 5.6
            """);
        var item = Assert.Single(ReleaseFeed.Parse("claude-code", bytes, Now)!);
        Assert.Equal("Opus 5.6 · Sonnet 5.6 · Haiku 5.6", item.Detail);
    }

    [Fact]
    public void Rejects_bad_input_including_unsafe_links_and_wrong_envelopes()
    {
        var rss = Encoding.UTF8.GetString(Rss("GPT-6.3 Luna"));
        foreach (var text in new[] { "<html>error</html>", "<rss><channel></channel>", "<!DOCTYPE rss>" + rss,
            rss.Replace("openai.com", "openai.com.invalid"), rss.Replace("https://", "http://"), rss.Replace("openai.com", "u@openai.com") })
            Assert.Null(ReleaseFeed.Parse("codex", Bytes(text), Now));
        Assert.Null(ReleaseFeed.Parse("codex", new byte[2097153], Now));
        Assert.Null(ReleaseFeed.Parse("claude-code", Bytes("### never\n* Claude"), Now));
        Assert.Null(ReleaseFeed.Parse("claude-code", [255, 255], Now));
    }

    [Fact]
    public async Task First_valid_fetch_is_silent_then_dedupes_across_restarts_and_regrouping()
    {
        var calls = 0;
        byte[]? reply = null;
        PublicNews Service() => new(_cache, (url, ct) =>
        {
            Assert.Equal(ReleaseFeed.OpenAi, url);
            calls++;
            return Task.FromResult(reply);
        });
        var service = Service();
        Assert.Empty((await service.RefreshAsync(Codex, Now, default)).Items);
        reply = Bytes("<html>Unavailable</html>");
        await service.RefreshAsync(Codex, Now.AddMinutes(14), default);
        Assert.Equal(1, calls);
        await service.RefreshAsync(Codex, Now.AddMinutes(15), default);
        reply = Rss("GPT-6.3 Luna");
        var seed = await service.RefreshAsync(Codex, Now.AddMinutes(30), default);
        Assert.False(Assert.Single(seed.Items).IsNew);
        reply = Rss("GPT-6.3 Sol and Terra");
        await Service().RefreshAsync(Codex, Now.AddHours(1), default);
        Assert.Equal(3, calls);
        var fresh = await Service().RefreshAsync(Codex, Now.AddHours(7), default);
        Assert.True(Assert.Single(fresh.Items).IsNew);
        reply = Rss("GPT-6.3 Terra, Luna and Sol");
        Assert.False(Assert.Single((await Service().RefreshAsync(Codex, Now.AddHours(32), default)).Items).IsNew);
        reply = null;
        Assert.Empty((await Service().RefreshAsync(Codex, Now.AddDays(15), default)).Items);
    }

    [Fact]
    public async Task Switching_off_during_a_request_does_not_seed_a_feed()
    {
        var service = new PublicNews(_cache, async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Rss("GPT-6.3 Luna");
        });
        using var cts = new CancellationTokenSource();
        var pending = service.RefreshAsync(Codex, Now, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(File.Exists(_cache));
        Assert.Empty((await service.RefreshAsync(default, Now, default)).Items);
    }

    [Fact]
    public async Task Concurrent_refreshes_share_cadence_and_disabled_providers_never_fetch()
    {
        var calls = 0;
        var service = new PublicNews(_cache, async (url, token) =>
        {
            Assert.Equal(ReleaseFeed.OpenAi, url);
            Interlocked.Increment(ref calls);
            await Task.Yield();
            return Rss("GPT-6.3 Sol");
        });
        var views = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => service.RefreshAsync(Codex, Now, default)));
        Assert.Equal(1, calls);
        Assert.All(views, view => Assert.False(Assert.Single(view.Items).IsNew));
        var settings = new AppSettings
        {
            LabNews = true, ResetForecasts = true, CodexLiveUsage = false,
            Subscriptions = [new() { Provider = "codex", Account = "fixture" },
                new() { Provider = "claude-code", Enabled = false }]
        };
        Assert.Equal(Codex, NewsOptions.From(settings, Now));
        settings.LabNews = false;
        Assert.Empty(views[0].Filter(NewsOptions.From(settings, Now), Now).Items);
    }

    [Fact]
    public async Task Outage_clock_rollback_snooze_and_switches_leave_measured_data_alone()
    {
        var settings = new AppSettings { ResetForecasts = true, Subscriptions = [new() { Provider = "codex", Account = "fixture" }] };
        var alarms = (settings.WarnAtPercent, settings.CriticalAtPercent, settings.NotifyWhenFarOverPace);
        Assert.Equal(default, NewsOptions.From(settings, Now, Profiles.Work));
        var calls = 0;
        var online = true;
        var service = new PublicNews(_cache, (url, ct) =>
        {
            Interlocked.Increment(ref calls);
            if (!online) throw new HttpRequestException();
            return Task.FromResult<byte[]?>(Bytes(url == ResetSignal.ForecastUrl ? Forecast : Status));
        });
        async Task<NewsView> Refresh(int minutes)
        {
            var t = Now.AddMinutes(minutes);
            return await service.RefreshAsync(NewsOptions.From(settings, t), t, default);
        }
        var view = await Refresh(0);
        Assert.NotNull(view.Signal);
        online = false;
        Assert.NotNull((await Refresh(16)).Signal);
        Assert.Null((await Refresh(60)).Signal);
        Assert.Equal(6, calls);
        online = true;
        Assert.NotNull((await Refresh(0)).Signal);
        settings.NewsSnoozedUntil = Now.AddHours(1);
        Assert.Null((await Refresh(20)).Signal);
        Assert.Null(view.Filter(NewsOptions.From(settings, Now), Now).Signal);
        Assert.True(NewsOptions.From(settings, Now.AddHours(1)).Forecast);
        settings.ResetForecasts = false;
        Assert.Null((await Refresh(61)).Signal);
        Assert.Equal(8, calls);
        Assert.Equal(alarms, (settings.WarnAtPercent, settings.CriticalAtPercent, settings.NotifyWhenFarOverPace));
    }
}
