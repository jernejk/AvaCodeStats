using System.Text;
using AvaCodeStats.Core.News;
using static AvaCodeStats.Core.Tests.ResetScenarioTests;

namespace AvaCodeStats.Core.Tests;

public sealed class ResetPostTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), $"reset-posts-{Guid.NewGuid():N}.json");
    public void Dispose() => File.Delete(_cache);
    private static readonly NewsOptions CodexOnly = new(false, false, false, false, true);
    private const string Automatic = """
        {"postId":"123456","url":"https://x.com/i/status/123456","postedAt":"2026-12-29T01:00:00Z","resetType":"automatic"}
        """;

    private static byte[] Feed(string rows, string site = ResetPost.CodexSite) => Encoding.UTF8.GetBytes($$"""
        {"source":"{{site}}","generatedAt":"2026-12-29T03:59:59Z","resets":[{{rows}}]}
        """);

    [Theory]
    [InlineData("automatic", PostKind.Automatic, true)]
    [InlineData("both", PostKind.Both, true)]
    [InlineData("banked", PostKind.Banked, false)]
    [InlineData("future-value", PostKind.Unknown, false)]
    [InlineData("", PostKind.Unknown, false)]
    public void Announcement_kind_is_explicit_and_mirrors_only_count_once(string input, PostKind expected, bool automatic)
    {
        var row = Automatic.Replace("automatic", input);
        var p = Assert.Single(ResetPost.Parse("codex", Feed(row + "," + row), Now)!);
        Assert.Equal(expected, p.Kind);
        Assert.Equal(automatic, p.Automatic);
        Assert.False(p.Visible(p.Posted.AddDays(90)));
        Assert.False(p.Visible(p.Posted.AddSeconds(-1)));
    }

    [Fact]
    public void Missing_contradictory_and_invalid_types_never_count_as_automatic()
    {
        foreach (var row in new[] { Automatic.Replace(",\"resetType\":\"automatic\"", ""),
            Automatic.Replace("\"automatic\"", "null"), Automatic.Replace("\"automatic\"", "42"),
            Automatic + "," + Automatic.Replace("automatic", "banked") })
            Assert.False(Assert.Single(ResetPost.Parse("codex", Feed(row), Now)!).Automatic);
    }

    [Fact]
    public void Validate_source_url_id_clock_and_size_before_caching()
    {
        foreach (var row in new[] { Automatic.Replace("x.com", "x.com.invalid"), Automatic.Replace("https:", "http:"),
            Automatic.Replace("i/status", "other/status"), Automatic.Replace("123456", "1234x6"),
            Automatic.Replace("/123456", "/654321"), Automatic.Replace("01:00:00Z", "01:00:00"),
            Automatic.Replace("01:00:00Z", "05:00:00Z"), Automatic.Replace("\"postId\":", "\"postId\":\"123456\",\"postId\":") })
            Assert.Null(ResetPost.Parse("codex", Feed(row), Now));
        Assert.Null(ResetPost.Parse("antigravity", Feed(Automatic), Now));
        Assert.Null(ResetPost.Parse("other", Feed(Automatic), Now));
        Assert.Null(ResetPost.Parse("codex", Feed(Automatic), Now.AddMinutes(-3)));
        Assert.Null(ResetPost.Parse("codex", Feed(Automatic), Now.AddHours(2)));
        Assert.Null(ResetPost.Parse("codex", new byte[262145], Now));
        Assert.Null(ResetPost.Parse("codex", [255, 255], Now));
        Assert.Empty(ResetPost.Parse("codex", Feed(""), Now)!);
        Assert.Empty(ResetPost.Parse("codex", Feed(Automatic.Replace("2026-12-29", "2026-08-01")), Now)!);
        Assert.Single(ResetPost.Parse("antigravity", Feed(Automatic, ResetPost.AntigravitySite), Now)!);
    }

    [Fact]
    public async Task Manual_cooldown_retry_reclassification_offline_restart_and_expiry()
    {
        var calls = 0;
        byte[]? response = null;
        PublicNews Service() => new(_cache, (url, ct) =>
        {
            calls++;
            Assert.Equal(ResetPost.CodexFeed, url);
            return Task.FromResult(response);
        });
        var service = Service();
        Task<NewsView> Refresh(int minutes, bool manual = false) =>
            service.RefreshAsync(CodexOnly, Now.AddMinutes(minutes), default, manual);
        Assert.Null(Assert.Single((await Refresh(0)).Checks).Success);
        response = Feed(Automatic);
        Assert.Empty((await Refresh(14)).Posts);
        Assert.True(Assert.Single((await Refresh(15)).Posts).Automatic);
        Assert.True(Assert.Single((await Refresh(15, true)).Posts).Automatic);
        Assert.Equal(2, calls);
        response = Feed(Automatic.Replace("automatic", "banked"));
        Assert.False(Assert.Single((await Refresh(16, true)).Posts).Automatic);
        Assert.Equal(3, calls);
        response = null;
        var offline = await Service().RefreshAsync(CodexOnly, Now.AddMinutes(32), default);
        Assert.Equal(PostKind.Banked, Assert.Single(offline.Posts).Kind);
        Assert.Equal(Now.AddMinutes(16), Assert.Single(offline.Checks).Success);
        Assert.Equal(Now.AddMinutes(32), Assert.Single(offline.Checks).Attempt);
        Assert.Empty(offline.Filter(default, Now).Posts);
        Assert.Empty(offline.Filter(CodexOnly, Now.AddDays(90)).Posts);
        Assert.Empty((await Service().RefreshAsync(CodexOnly, Now.AddDays(90), default)).Posts);
    }

    [Fact]
    public async Task Toggles_and_snooze_never_send_identifiers_or_load_unrelated_feeds()
    {
        var settings = new AppSettings
        {
            Subscriptions = [new() { Provider = "codex", Account = "fake-account" },
                new() { Provider = "antigravity", Account = "fake-work", Profile = Profiles.Work }]
        };
        Assert.Equal(default, NewsOptions.From(settings, Now));
        settings.ResetAnnouncements = true;
        var work = NewsOptions.From(settings, Now, Profiles.Work);
        Assert.Equal(CodexOnly, NewsOptions.From(settings, Now, Profiles.Personal));
        Assert.True(work.AntigravityPosts);
        var calls = 0;
        var service = new PublicNews(_cache, (url, ct) =>
        {
            Assert.Equal(ResetPost.AntigravityFeed, url);
            calls++;
            return Task.FromResult<byte[]?>(Feed(Automatic, ResetPost.AntigravitySite));
        });
        Assert.Single((await service.RefreshAsync(work, Now, default)).Posts);
        Assert.DoesNotContain("fake-", File.ReadAllText(_cache));
        settings.NewsSnoozedUntil = Now.AddHours(1);
        var disabled = NewsOptions.From(settings, Now);
        Assert.Equal(default, disabled);
        Assert.Empty((await service.RefreshAsync(disabled, Now, default, true)).Posts);
        Assert.Equal(1, calls);
    }
}
