using AvaCodeStats.Core;
using AvaCodeStats.Core.Tokens;

namespace AvaCodeStats;

/// <summary>Entirely synthetic histories. No providers, discovery, sign-in or copied database.</summary>
internal static class DemoFixture
{
    public static AppSettings Settings() => new()
    {
        ReadOnly = true, ThemeMode = "dark", ActiveProfile = Profiles.Unified, TrayProfile = Profiles.Unified,
        Subscriptions =
        [
            new() { Provider = "codex", Account = "default", Profile = Profiles.Work },
            new() { Provider = "github-copilot", Account = "studio", Profile = Profiles.Work },
            new() { Provider = "claude-code", Account = "default" },
            new() { Provider = "antigravity", Account = "default" },
            new() { Provider = "grok-bot", Account = "default" },
        ]
    };

    public static void Seed(UsageCollector collector, DateTimeOffset now)
    {
        var random = new Random(42);
        void Window(string provider, string metric, string plan, int hours, double elapsedHours, double used,
            int ageMinutes = 2, int quota = 100)
        {
            var account = provider == "github-copilot" ? "studio" : "default";
            var start = now.AddHours(-elapsedHours);
            var last = now.AddMinutes(-ageMinutes);
            for (int period = hours < 24 ? 1 : 4; period >= 0; period--)
            {
                var from = start.AddHours(-hours * period);
                var end = from.AddHours(hours);
                var until = period == 0 ? last : end.AddMinutes(-1);
                var total = period == 0 ? used : quota * (0.5 + random.NextDouble() * 0.45);
                var weights = Enumerable.Range(0, 48).Select(_ => Math.Pow(random.NextDouble(), 3)).ToArray();
                var sum = weights.Sum();
                double cumulative = 0;
                for (int i = 0; i < weights.Length; i++)
                {
                    cumulative += weights[i];
                    var at = from + (until - from) * ((i + 1d) / weights.Length);
                    collector.Store.Add(new(provider, account, metric, metric, Math.Round(total * cumulative / sum, 1),
                        quota, false, from, end, at, plan));
                }
            }
        }
        Window("codex", "Weekly", "ChatGPT Pro", 168, 92, 84);
        Window("codex", "5-hour", "ChatGPT Pro", 5, 3.75, 46);
        Window("github-copilot", "Premium requests", "Business", 720, 390, 216, quota: 300);
        Window("claude-code", "Weekly", "Max", 168, 112, 41);
        Window("claude-code", "5-hour", "Max", 5, 4.5, 100);
        Window("antigravity", "Gemini · Weekly", "Ultra", 168, 68, 37, 163);
        Window("antigravity", "Claude & GPT · Weekly", "Ultra", 168, 169, 79, 85);
        collector.Tokens.Upsert(Enumerable.Range(1, 240).Select(i => new TokenEvent(
            i % 2 == 0 ? "codex:default" : "claude-code:default", $"demo-{i}", now.AddHours(-3 * i),
            $"session-{i / 4}", i % 2 == 0 ? "gpt-6-astra" : "claude-opus-5-5",
            random.Next(2000, 50000), random.Next(10000, 150000), 0, 0, random.Next(200, 9000))).ToList());
    }
}
