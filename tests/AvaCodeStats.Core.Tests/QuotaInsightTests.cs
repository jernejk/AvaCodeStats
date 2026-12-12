namespace AvaCodeStats.Core.Tests;

public class QuotaInsightTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private static UsageSnapshot Reading(double used = 75) =>
        new("codex", "work", "weekly", "Weekly", used, 100, false, Now.AddDays(-3.5), Now.AddDays(3.5), Now);

    [Fact]
    public void Sustainable_rate_spreads_only_remaining_quota_and_reaches_reset()
    {
        var result = QuotaInsight.Evaluate(Reading(), Now, new());
        Assert.True(result.AtRisk);
        Assert.False(result.Hourly);
        Assert.Equal(25 / 3.5, result.Budget!.Value, 8);
        Assert.Equal(2d / 3, result.Reduction!.Value, 8);
        Assert.Equal(Now.AddHours(28), result.RunsOut);
    }

    [Fact]
    public void Short_window_can_run_out_inside_normal_day_tolerance()
    {
        var s = Reading(80) with { PeriodStartUtc = Now.AddHours(-2), PeriodEndUtc = Now.AddHours(3) };
        var result = QuotaInsight.Evaluate(s, Now, new());
        Assert.Equal(PaceStatus.OnPace, result.Pace.Status);
        Assert.Equal(PaceStatus.SlightlyOver, result.Status);
        Assert.Equal(Now.AddMinutes(30), result.RunsOut);
        Assert.True(result.Hourly);
        Assert.Equal(20d / 3, result.Budget!.Value, 8);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(50, false)]
    [InlineData(100, true)]
    [InlineData(121, true)]
    public void Exact_pace_idle_and_already_exhausted_have_no_future_runout(double used, bool exhausted)
    {
        var result = QuotaInsight.Evaluate(Reading(used), Now, new());
        Assert.Equal(exhausted, result.AtRisk);
        Assert.Equal(exhausted, result.Exhausted);
        Assert.Null(result.Reduction);
        Assert.Null(result.RunsOut);
        Assert.True(result.Budget >= 0);
    }

    [Theory]
    [InlineData(1, 15, ReadingState.Current)]
    [InlineData(5, 16, ReadingState.Stale)]
    [InlineData(60, 180, ReadingState.Current)]
    [InlineData(60, 181, ReadingState.Stale)]
    [InlineData(5, -5, ReadingState.Invalid)]
    public void Freshness_uses_poll_interval_with_cache_floor(int poll, int age, ReadingState state)
    {
        var result = QuotaInsight.Evaluate(Reading() with { TimestampUtc = Now.AddMinutes(-age) }, Now, new() { PollMinutes = poll });
        Assert.Equal(state, result.State);
        Assert.Equal(state == ReadingState.Current, result.AtRisk);
    }

    [Fact]
    public void Failed_refresh_reset_and_invalid_windows_never_offer_advice()
    {
        var s = Reading();
        var failed = QuotaInsight.Evaluate(s, Now, new(), failed: true);
        var expired = QuotaInsight.Evaluate(s, s.PeriodEndUtc, new());
        var invalid = QuotaInsight.Evaluate(s with { PeriodStartUtc = s.PeriodEndUtc }, Now, new());
        Assert.Equal(ReadingState.Failed, failed.State);
        Assert.Equal(ReadingState.ResetPending, expired.State);
        Assert.Equal(ReadingState.Invalid, invalid.State);
        foreach (var result in new[] { failed, expired, invalid })
        {
            Assert.False(result.AtRisk);
            Assert.Null(result.RunsOut);
            Assert.Null(result.Reduction);
            Assert.Null(result.Budget);
            Assert.Equal(PaceStatus.Unknown, result.Status);
        }
    }

    [Fact]
    public void Zero_usage_in_a_cached_log_retains_its_original_observation_time()
    {
        var json = """
            {"ts":"2026-12-10T11:00:00Z","rate_limits":{"primary":{"used_percent":0,"window_minutes":300,"resets_at":RESET}}}
            """.Replace("RESET", Now.AddHours(2).ToUnixTimeSeconds().ToString());
        var s = Assert.Single(AvaCodeStats.Core.Providers.Codex.CodexProvider.ParseLimits(json, "work", Now));
        Assert.Equal(Now.AddHours(-1), s.TimestampUtc);
        Assert.Equal(ReadingState.Stale, QuotaInsight.Evaluate(s, Now, new()).State);
    }

    [Fact]
    public void Missing_matches_both_provider_and_account_and_respects_profile_and_enabled()
    {
        var settings = new AppSettings
        {
            Subscriptions =
            [
                new() { Provider = "codex", Account = "work", Profile = Profiles.Work },
                new() { Provider = "codex", Account = "home" },
                new() { Provider = "other", Account = "work", Profile = Profiles.Work },
                new() { Provider = "off", Account = "home", Enabled = false }
            ]
        };
        string[] Missing(string profile) => QuotaInsight.Missing(settings, profile, [Reading()]).Select(c => c.Source).ToArray();
        Assert.Equal(["other:work"], Missing(Profiles.Work));
        Assert.Equal(["codex:home"], Missing(Profiles.Personal));
        Assert.Equal(["codex:home", "other:work"], Missing(Profiles.Unified));
    }
}
