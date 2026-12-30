using AvaCodeStats.Core.Providers.GitHubCopilot;
using AvaCodeStats.Core.Tokens;

namespace AvaCodeStats.Core.Tests;

public sealed class LeverageTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-29T04:00:00Z");

    private static TokenReport Report(params TokenEvent[] events) =>
        TokenReport.Build(events, new PriceTable(), Now.AddHours(-1), Now.AddHours(1), TimeSpan.FromHours(1), TimeZoneInfo.Utc);

    private static TokenEvent Sample(string source) =>
        new(source, source, Now, "session", "gpt-6.2-sol", 100000, 500000, 10000, 5000, 30000, "fast");

    [Fact]
    public void Counts_new_input_including_writes_and_output_once_and_reconciles_cost()
    {
        var totals = Report(Sample("codex:one")).Totals;
        Assert.Equal(645000, totals.Total);
        Assert.Equal(145000, totals.Uncached);
        Assert.Equal(500000d / 615000, totals.HitRate);
        Assert.Equal((115000d, 500000d, 30000d), totals.Composition(false));
        var (fresh, cached, output) = totals.Composition(true);
        Assert.Equal(totals.Cost.Input + totals.Cost.CacheWrite, fresh);
        Assert.Equal(totals.Cost.Total, fresh + cached + output, 9);
        Assert.Equal(totals.Cost.Total + 3.8, totals.Cost.WithoutCacheHits, 9);
        Assert.Null(TokenTotals.Zero.HitRate);
    }

    [Fact]
    public void Weighted_cost_includes_unused_fees_and_assigns_the_local_alias_only_once()
    {
        var settings = new AppSettings
        {
            ActiveProfile = Profiles.Personal,
            CopilotLogsAccount = "one",
            Subscriptions =
            [
                new() { Provider = "codex", Account = "one", MonthlyUsd = 100 },
                new() { Provider = "github-copilot", Account = "one", MonthlyUsd = 10 },
                new() { Provider = "github-copilot", Account = "two", MonthlyUsd = 20 },
                new() { Provider = "codex", Account = "three", MonthlyUsd = 40, Profile = Profiles.Work },
                new() { Provider = "codex", Account = "four", MonthlyUsd = 90, Enabled = false },
                new() { Provider = "codex", Account = "five" },
            ],
        };
        var report = Report(Sample("codex:one"), Sample(CopilotLogs.Source), Sample("codex:five"));
        var estimate = Leverage.For(report, settings, 7);
        Assert.Equal(3, estimate.Plans.Count);
        Assert.Equal(130 * 7 / 30.44, estimate.Fees, 9);
        Assert.Equal(report.Totals.Cost.Total * 2 / 3 / estimate.Fees, estimate.Multiple!.Value, 9);
        Assert.Null(estimate.Plans.Single(p => p.Account == "two").Multiple);
        Assert.Equal(10, estimate.Plans[0].Multiple!.Value / estimate.Plans[1].Multiple!.Value, 9);
        settings.ActiveProfile = Profiles.Starred;
        Assert.Null(Leverage.For(report, settings, 30).Multiple);
        settings.Starred = ["codex:one:secondary_10080"];
        var unpriced = Leverage.For(Report(Sample("codex:one") with { Model = "unknown" }), settings, 7);
        Assert.True(Assert.Single(unpriced.Plans).Unpriced);
        Assert.Null(unpriced.Multiple);
    }
}
