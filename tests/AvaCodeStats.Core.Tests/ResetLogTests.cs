using AvaCodeStats.Core.News;
using AvaCodeStats.Core.Storage;
using static AvaCodeStats.Core.Tests.ResetScenarioTests;

namespace AvaCodeStats.Core.Tests;

public sealed class ResetLogTests
{
    private static UsageSnapshot Week(double used, int due, int read) => new("codex", "sample", "weekly", "Weekly",
        used, 100, false, Now.AddHours(due - 168), Now.AddHours(due), Now.AddHours(read), "Pro");

    [Fact]
    public void Window_start_distinguishes_an_early_reset_during_sleep_from_a_scheduled_one()
    {
        var before = Week(75, -2, -12);
        var after = Week(14, 160, -1);
        var early = Assert.Single(ResetLog.Read([before, after], Now));
        Assert.True(early.Early);
        Assert.Equal(Now.AddHours(-8), early.At);
        Assert.Equal(.61, early.Returned, 6);
        Assert.Null(early.Left);
        var scheduled = Assert.Single(ResetLog.Read([before, Week(80, 166, -1)], Now));
        Assert.False(scheduled.Early);
        Assert.Equal(before.PeriodEndUtc, scheduled.At);
        Assert.Equal(.25, scheduled.Left);
        Assert.Null(Assert.Single(ResetLog.Read([Week(75, -2, -24), Week(22, 166, 0)], Now)).Left);
    }

    [Fact]
    public void Ignore_other_plans_limits_idle_periods_noisy_or_incomparable_readings()
    {
        var a = Week(50, 20, -9);
        var b = Week(1, 164, -1);
        foreach (var changed in new[]
        {
            b with { AccountId = "second" }, b with { ProviderId = "other" }, b with { MetricId = "other" },
            b with { PlanName = "Plus" }, b with { Entitlement = 200 }, b with { Used = double.NaN },
            b with { Used = -1 }, b with { Used = 51 }, b with { Unlimited = true },
            b with { TimestampUtc = a.TimestampUtc }, b with { TimestampUtc = Now.AddSeconds(1) },
            b with { PeriodStartUtc = b.PeriodEndUtc }, b with { PeriodEndUtc = b.PeriodEndUtc.AddDays(2) },
            Week(4, 10, -1), Week(41, 20, -1),
        }) Assert.Empty(ResetLog.Read([a, changed], Now));
        Assert.Empty(ResetLog.Read([a with { Used = 0 }, b], Now));
        Assert.Empty(ResetLog.Read([a, b, b with { Used = 60 }], Now));
        Assert.Empty(ResetLog.Read([a, b, Week(49, 20, 0)], Now));
        Assert.Empty(ResetLog.Read([Week(10, -200, -201), b], Now));
    }

    [Fact]
    public void A_drop_without_a_new_deadline_needs_a_second_reading_and_rejects_a_rebound()
    {
        var a = Week(88, 144, -3);
        var b = Week(9, 144, -1);
        Assert.Empty(ResetLog.Read([a, b], Now));
        Assert.Empty(ResetLog.Read([a, b, Week(87, 144, 0)], Now));
        var reset = Assert.Single(ResetLog.Read([a, b, Week(11, 144, 0)], Now));
        Assert.True(reset.Early);
        Assert.Equal(b.TimestampUtc, reset.At);
        Assert.Empty(ResetLog.Read([a, b, Week(11, 144, 0)], Now.AddMinutes(-1)));
    }

    [Theory]
    [InlineData("codex")]
    [InlineData("grok-bot")]
    public void Rolled_forward_zeros_alone_do_not_confirm_a_reset(string provider)
    {
        var a = Week(88, -8, -9) with { ProviderId = provider };
        var b = Week(0, 160, -5) with { ProviderId = provider };
        var c = Week(0, 160, -2) with { ProviderId = provider };
        Assert.Empty(ResetLog.Read([a, b, c], Now));
        var reset = Assert.Single(ResetLog.Read([a, b, c, Week(12, 160, 0) with { ProviderId = provider }], Now));
        Assert.False(reset.Early);
        Assert.Equal(a.PeriodEndUtc, reset.At);
        Assert.Equal(12, reset.After.Used);
    }

    [Fact]
    public void Only_a_nearby_automatic_announcement_from_the_same_provider_can_explain_an_observation()
    {
        var early = Assert.Single(ResetLog.Read([Week(75, 24, -8), Week(12, 164, -1)], Now));
        var automatic = new ResetPost("codex", "123456", "https://x.com/i/status/123456", Now.AddHours(-5), PostKind.Automatic);
        var both = automatic with { Posted = Now.AddHours(-4), Kind = PostKind.Both };
        Assert.Equal(both, early.Nearby([automatic, both], Now));
        Assert.Null(early.Nearby([automatic with { Kind = PostKind.Banked }, both with { Kind = PostKind.Unknown },
            both with { Provider = "antigravity" }, both with { Posted = Now.AddDays(-3) }], Now));
        Assert.Null((early with { Early = false }).Nearby([automatic], Now));
        Assert.Null(early.Nearby([automatic], Now.AddDays(90)));
        Assert.Equal(.63, early.Returned, 6);
    }

    [Fact]
    public async Task Cached_history_tracks_other_connections_rechecks_the_tail_and_respects_clock_changes()
    {
        var path = Path.Combine(Path.GetTempPath(), $"reset-test-{Guid.NewGuid():N}.db");
        try
        {
            var writer = new UsageStore(path);
            var first = Week(88, -8, -9);
            writer.Add(first);
            writer.Add(Week(0, 160, -6));
            var history = new ResetHistory(new UsageStore(path));
            Assert.Empty(await history.ReadAsync([first.Key], Now.AddHours(-5)));
            Assert.Empty(await history.ReadAsync([first.Key], Now.AddHours(-5)));
            Assert.Equal(1, history.Loads);
            writer.Add(Week(0, 160, -4));
            Assert.Empty(await history.ReadAsync([first.Key], Now.AddHours(-3)));
            writer.Add(Week(11, 160, -2));
            var rows = await history.ReadAsync([first.Key, first.Key], Now);
            var scheduled = Assert.Single(rows);
            Assert.False(scheduled.Early);
            Assert.Equal(11, scheduled.After.Used);
            Assert.Equal(3, history.Loads);
            Assert.Empty(await history.ReadAsync([first.Key], Now.AddHours(-4)));
            Assert.Single(await history.ReadAsync([first.Key], Now));
            Assert.Empty(await history.ReadAsync([first.Key], Now.AddDays(91)));
            Assert.Equal(4, writer.GetSamples(first.Key, Now.AddDays(-1), Now).Count);
        }
        finally
        {
            using var db = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = path }.ToString());
            Microsoft.Data.Sqlite.SqliteConnection.ClearPool(db);
            File.Delete(path);
        }
    }
}
