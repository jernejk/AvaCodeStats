using System.Text;
using AvaCodeStats.Core.News;

namespace AvaCodeStats.Core.Tests;

public sealed class ResetScenarioTests
{
    internal static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-29T04:00:00Z");
    internal const string Forecast = """
        {"mode":"announced","updated_at":"2026-12-29T03:59:00Z","official_signal":{"tweet_id":"123456",
        "url":"https://x.com/thsottiaux/status/123456","signal_type":"dated_commitment","at":"2026-12-29T01:00:00Z",
        "summary":"Reset tomorrow","score":{"value":93},"window":{"target_kind":"deadline","end_at":"2026-12-30T08:00:00Z"}}}
        """;
    internal const string Status = """
        {"meta":{"generated_at":"2026-12-29T03:57:00Z"},"data":{"scheduled_reset":{"id":"123456",
        "status":"scheduled","reset_type":"regular","source":{"author":"thsottiaux","url":"https://x.com/thsottiaux/status/123456"},
        "announced_at":"2026-12-29T01:00:00Z","scheduled_for":"2026-12-30T08:00:00Z"}}}
        """;

    private static ResetSignal? Resolve(string? a = Forecast, string? b = Status) => ResetSignal.Resolve(
        a == null ? null : Encoding.UTF8.GetBytes(a), b == null ? null : Encoding.UTF8.GetBytes(b), Now);
    private static readonly UsageSnapshot Week = new("codex", "sample", "secondary_10080", "Weekly",
        9, 100, false, Now.AddHours(-4), Now.AddHours(164), Now);

    [Fact]
    public void One_announcement_two_budgets_no_change_to_the_real_limit()
    {
        var signal = Assert.IsType<ResetSignal>(Resolve());
        Assert.Equal(Tracker.Both, signal.Source);
        Assert.Equal(93, signal.Score);
        var pace = PaceCalculator.Calculate(Week, Now);
        var p = Assert.IsType<ResetScenario>(ResetScenario.Create(Week, [Week], signal, Now));
        Assert.Equal(.55, p.ScheduledRate, 2);
        Assert.Equal(3.25, p.EarlyRate, 2);
        Assert.Equal(5.86, p.Multiplier, 2);
        Assert.Equal(15.5, p.NormalSpend, 1);
        Assert.Equal(75.5, p.AtRisk, 1);
        Assert.Equal(136, p.ScheduledHours - p.EarlyHours);
        Assert.Equal(11.12, p.ScheduledLead, 2);
        Assert.Equal(-1.12, p.EarlyLead, 2);
        Assert.Null(p.ObservedRate);
        Assert.Equal(0, p.Plan(1).Daily);
        Assert.Equal(p.ScheduledRate * 24, p.Plan(0).Daily, 9);
        Assert.Equal(p.AtRisk / 2, p.Plan(.5).Reserve, 9);
        Assert.Equal(91, p.Plan(.5).Spend + p.Plan(.5).Reserve, 9);
        Assert.Equal(pace, PaceCalculator.Calculate(Week, Now));
        Assert.Equal(Now.AddHours(164), Week.PeriodEndUtc);
    }

    [Fact]
    public void Observed_uses_the_reading_time_and_normal_grace_even_when_the_early_window_is_short()
    {
        var s = Week with { PeriodStartUtc = Now.AddHours(-6), PeriodEndUtc = Now.AddHours(162) };
        var p = ResetScenario.Create(s, [s], Resolve(), Now.AddMinutes(30))!;
        Assert.Equal(1.5, p.ObservedRate);
        Assert.Null(ResetScenario.Observed(Week, Now.AddHours(2)));
        var shortLimit = s with { MetricId = "primary_300", Used = 100, PeriodStartUtc = Now.AddHours(-4), PeriodEndUtc = Now.AddHours(1) };
        var caps = ResetScenario.Create(s, [s, shortLimit, shortLimit with { AccountId = "other" },
            shortLimit with { TimestampUtc = Now.AddHours(-2) }], Resolve(), Now)!.ShortLimits;
        Assert.Equal(0, Assert.Single(caps).Remaining);
    }

    [Theory]
    [InlineData("x.com/", "x.com.example/")]
    [InlineData("dated_commitment", "hint")]
    [InlineData("Reset tomorrow", "Banked reset")]
    [InlineData("Reset tomorrow", "Manual reset credit")]
    [InlineData("Reset tomorrow", "No reset")]
    [InlineData("Reset tomorrow", "Reset cancelled")]
    [InlineData("announced", "prediction")]
    [InlineData("2026-12-30", "2027-01-30")]
    [InlineData("03:59:00Z", "02:59:00Z")]
    [InlineData("03:59:00Z", "04:03:00Z")]
    [InlineData("03:59:00Z", "03:59:00")]
    public void Rejects_invalid_forecast(string old, string replacement) =>
        Assert.Null(Resolve(Forecast.Replace(old, replacement), null));

    [Fact]
    public void Disagreement_and_withdrawals_are_different_from_an_outage()
    {
        Assert.False(Resolve(Forecast, Status.Replace("08:00:00", "08:00:01"))!.Conflict);
        Assert.Equal(Tracker.Status, Resolve(null)!.Source);
        Assert.Equal(Tracker.Forecast, Resolve(Forecast, null)!.Source);
        Assert.Null(Resolve(Forecast, Status.Replace("\"scheduled\"", "\"cancelled\"")));
        Assert.Null(Resolve(Forecast, Status.Replace("\"scheduled_reset\":", "\"latest_reset\":{\"announced_at\":\"2026-12-29T02:00:00Z\"},\"scheduled_reset\":")));
        Assert.Null(Resolve(null, Status.Replace("regular", "unknown")));
        Assert.Null(Resolve(null, Status.Replace("regular", "banked")));
        Assert.Null(Resolve("{", "<html>"));
        foreach (var other in new[] { Status.Replace("08:00", "09:00"), Status.Replace("123456", "654321"),
            """{"data":{"scheduled_reset":null},"meta":{"generated_at":"2026-12-29T03:57:00Z"}}""" })
        {
            var conflict = Resolve(Forecast, other);
            Assert.True(conflict!.Conflict);
            Assert.Null(ResetScenario.Create(Week, [Week], conflict, Now));
        }
    }

    [Fact]
    public void Suppress_ineligible_usage_including_local_reset_and_wrong_account()
    {
        var signal = Resolve()!;
        Assert.Null(ResetScenario.Create(Week, [], signal, Now));
        Assert.Null(ResetScenario.Create(Week, [Week with { AccountId = "other" }], signal, Now));
        Assert.Null(ResetScenario.Create(Week, [Week], signal, Now.AddMinutes(46)));
        Assert.Null(ResetScenario.Create(Week, [Week], signal, Now.AddHours(28)));
        foreach (var s in new[] { Week with { Used = 100 }, Week with { Used = double.NaN },
            Week with { Unlimited = true }, Week with { ProviderId = "other" }, Week with { MetricId = "other" },
            Week with { TimestampUtc = Now.AddHours(-2) }, Week with { TimestampUtc = Now.AddMinutes(1) },
            Week with { PeriodStartUtc = Now.AddHours(-1), PeriodEndUtc = Now.AddHours(167) },
            Week with { PeriodStartUtc = Now.AddHours(-141), PeriodEndUtc = Now.AddHours(27) } })
            Assert.Null(ResetScenario.Create(s, [s], signal, Now));
    }

    [Fact]
    public void Missing_live_percent_cannot_confirm_a_plan_and_unknown_post_kinds_never_qualify()
    {
        const string input = """
            {"rate_limit":{"secondary_window":{"limit_window_seconds":604800,"reset_at":1799107200}}}
            """;
        var before = Providers.Codex.CodexProvider.ParseLive(input, "sample", Now, out var confirmed);
        Assert.Equal(0, Assert.Single(before).Used);
        Assert.Empty(confirmed);
        Assert.Null(Resolve(Forecast.Replace("\"signal_type\":", "\"kind\":\"unknown\",\"signal_type\":"), null));
        Assert.Null(Resolve(Forecast.Replace("\"signal_type\":", "\"kind\":42,\"signal_type\":"), null));
        Assert.Null(Resolve(Forecast.Replace("Reset tomorrow", "Reset \\ud800"), null));
        Assert.Null(Resolve(null, Status.Replace("\"regular\",", "\"regular\",\"text\":\"Banked reset only\",")));
        Assert.Null(Resolve(null, Status.Replace("\"regular\",", "\"regular\",\"text\":\"We won't reset\",")));
    }

    [Fact]
    public void Same_deadline_drop_invalidates_only_the_affected_account_and_earlier_announcements()
    {
        var observations = new ResetObservations();
        var signal = Resolve()!;
        var other = Week with { AccountId = "second" };
        observations.Observe([Week, other]);
        var drop = Week with { TimestampUtc = Now.AddMinutes(2), Used = 0 };
        observations.Observe([drop]);
        observations.Observe([drop with { Used = 2, TimestampUtc = Now.AddMinutes(3) }]);
        Assert.True(observations.Superseded(Week.Key, signal));
        Assert.False(observations.Superseded(other.Key, signal));
        Assert.False(observations.Superseded(Week.Key, signal with { Posted = Now.AddMinutes(4) }));
        var restart = new ResetObservations();
        restart.Restore([Week, drop, drop with { Used = 2, TimestampUtc = Now.AddMinutes(3) }]);
        Assert.True(restart.Superseded(Week.Key, signal));
    }

    [Fact]
    public void Across_spring_forward_elapsed_hours_use_instants_and_daily_budget_cannot_exceed_reserve()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var now = DateTimeOffset.Parse("2026-03-08T01:00:00-05:00");
        var end = TimeZoneInfo.ConvertTime(now.AddHours(3), zone);
        Assert.Equal(5, end.Hour);
        var s = Week with { PeriodEndUtc = now.AddHours(12), PeriodStartUtc = now.AddHours(-156), TimestampUtc = now };
        var signal = Resolve()! with { Posted = now.AddHours(-1), Checked = now, Deadline = end };
        var p = ResetScenario.Create(s, [s], signal, now)!;
        Assert.Equal(3, p.EarlyHours);
        Assert.Equal(p.Plan(0).Reserve, p.Plan(0).Daily);
    }
}
