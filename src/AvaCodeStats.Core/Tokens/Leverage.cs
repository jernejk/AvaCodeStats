using AvaCodeStats.Core.Providers.Antigravity;
using AvaCodeStats.Core.Providers.GitHubCopilot;

namespace AvaCodeStats.Core.Tokens;

public sealed record PlanValue(string Provider, string Account, double Fee, double? Value, bool Unpriced)
{
    public double? Multiple => Fee > 0 ? Value / Fee : null;
}

public sealed record Leverage(IReadOnlyList<PlanValue> Plans)
{
    public double Fees => Plans.Sum(p => p.Fee);
    public double? Value => Plans.Any(p => p.Value != null) ? Plans.Sum(p => p.Value) : null;
    public double? Multiple => Fees > 0 ? Value / Fees : null;

    public static Leverage For(TokenReport report, AppSettings settings, int days)
    {
        var copilot = CopilotLogs.Account(settings, settings.CopilotSignedIn);
        var antigravity = AntigravityLogs.Account(settings);
        var plans = new List<PlanValue>();
        foreach (var s in settings.Subscriptions.Where(s => s.Enabled && s.MonthlyUsd is > 0
            && double.IsFinite(s.MonthlyUsd.Value) && settings.InProfile(settings.ActiveProfile, s.Provider, s.Account))
            .DistinctBy(s => s.Source))
        {
            var alias = s.Provider switch
            {
                CopilotQuotaParser.ProviderId when s.Account == copilot => CopilotLogs.Source,
                AntigravityProvider.Id when s.Account == antigravity => AntigravityLogs.Source,
                _ => null,
            };
            var parts = report.CostBySource.Where(x => x.Key == s.Source || x.Key == alias).Select(x => x.Value).ToList();
            // Keep the fee even if usage is missing. Never present unpriced-only work as a measured zero.
            var priced = parts.Where(p => p.Priced || p.Total > 0).ToList();
            plans.Add(new(s.Provider, s.Account, s.MonthlyUsd!.Value * days / 30.44,
                priced.Count > 0 ? priced.Sum(p => p.Total) : null, parts.Any(p => !p.Priced)));
        }
        return new(plans.OrderByDescending(p => p.Multiple).ToList());
    }
}
