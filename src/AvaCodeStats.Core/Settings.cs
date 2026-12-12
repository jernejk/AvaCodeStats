using System.Text.Json;
using System.Text.Json.Serialization;
using AvaCodeStats.Core.Providers.Antigravity;
using AvaCodeStats.Core.Providers.GitHubCopilot;
using AvaCodeStats.Core.Tokens;

namespace AvaCodeStats.Core;

public static class Profiles
{
    public const string Work = "work";
    public const string Personal = "personal";
    /// <summary>Everything, regardless of profile.</summary>
    public const string Unified = "unified";

    public static readonly string[] All = [Work, Personal, Unified];

    public static string Label(string profile) => profile switch
    {
        Work => "Work",
        Personal => "Personal",
        _ => "Unified",
    };
}

public sealed class SubscriptionConfig
{
    /// <summary>"github-copilot", "claude-code" or "codex".</summary>
    public string Provider { get; set; } = "github-copilot";

    /// <summary>Account at the provider (a GitHub login), or a label for local tools.</summary>
    public string Account { get; set; } = "";

    /// <summary>"work" or "personal".</summary>
    public string Profile { get; set; } = Profiles.Personal;

    /// <summary>GitHub Copilot: "gh" (GitHub CLI) or "env:VARIABLE_NAME".</summary>
    public string TokenSource { get; set; } = "gh";

    /// <summary>Claude Code / Codex / GitHub Copilot: their home folder. Empty = the default (~/.claude, ~/.codex, ~/.copilot).</summary>
    public string? Path { get; set; }

    public bool Enabled { get; set; } = true;

    /// <summary>Also track unlimited quotas / quotas with no entitlement.</summary>
    public bool IncludeUnlimited { get; set; }

    [JsonIgnore]
    public string Source => $"{Provider}:{Account}";
}

public sealed class AppSettings
{
    public int PollMinutes { get; set; } = 5;

    /// <summary>Profile shown in the tray and dashboard: "work", "personal" or "unified".</summary>
    public string ActiveProfile { get; set; } = Profiles.Work;

    /// <summary>Profile the tray ring and the summary popup follow ("work", "personal" or "unified").</summary>
    public string TrayProfile { get; set; } = Profiles.Work;

    /// <summary>"system", "light" or "dark".</summary>
    public string ThemeMode { get; set; } = "system";

    /// <summary>"default" or "avanade" (accent, chart palette and signature details).</summary>
    public string Brand { get; set; } = "default";

    /// <summary>Subscriptions to track. Empty = discover GitHub CLI accounts, Claude Code and Codex on startup.</summary>
    public List<SubscriptionConfig> Subscriptions { get; set; } = [];

    /// <summary>Quota shown in the tray per profile, "provider:account:metric". Missing = the one most over pace.</summary>
    public Dictionary<string, string> TrayKeys { get; set; } = [];

    /// <summary>Subscriptions ("provider:account") folded to their most pressing quota on the Limits page.</summary>
    public List<string> CollapsedGroups { get; set; } = [];

    /// <summary>The same for the tray summary popup, which is folded separately.</summary>
    public List<string> CollapsedTrayGroups { get; set; } = [];

    /// <summary>Extra or replacement model prices (USD per million tokens) for the cost estimate.</summary>
    public List<ModelPrice> Pricing { get; set; } = [];

    public double OnPaceDays { get; set; } = 0.5;
    public double FarOverDays { get; set; } = 2.0;

    /// <summary>Notify once per period when a quota's use crosses this percentage.</summary>
    public int WarnAtPercent { get; set; } = 75;

    /// <summary>Notify once per period when a quota's use crosses this percentage.</summary>
    public int CriticalAtPercent { get; set; } = 90;

    public bool NotifyWhenFarOverPace { get; set; } = true;

    /// <summary>Last dashboard size (device-independent pixels) and state; null = fit to the screen.</summary>
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>Ask Codex's own usage endpoint for live limits (falls back to its logs).</summary>
    public bool CodexLiveUsage { get; set; } = true;

    /// <summary>Start with Windows (installed copy only). On by default; turning it off in Settings sticks.</summary>
    public bool StartWithWindows { get; set; } = true;

    /// <summary>Hide short (sub-weekly, e.g. 5-hour/daily) quotas on Burn and Pace to reduce chart noise.</summary>
    public bool HideShortWindows { get; set; }

    /// <summary>
    /// GitHub login of the Copilot subscription that the Copilot logs on this PC (~/.copilot) count under on the Cost
    /// and Tokens pages. Null = the account the Copilot app here is signed in with, or the only Copilot subscription.
    /// </summary>
    public string? CopilotLogsAccount { get; set; }

    /// <summary>The account the Copilot app on this PC is signed in with, looked up at startup.</summary>
    [JsonIgnore]
    public string? CopilotSignedIn { get; set; }

    [JsonIgnore]
    public PaceThresholds Thresholds => new(OnPaceDays, FarOverDays);

    /// <summary>Profile a provider account belongs to (accounts not in settings count as personal).</summary>
    public string ProfileOf(string providerId, string accountId) =>
        Subscriptions.FirstOrDefault(s => s.Provider == providerId && s.Account == accountId)?.Profile ?? Profiles.Personal;

    public bool InProfile(string profile, string providerId, string accountId) =>
        profile == Profiles.Unified || ProfileOf(providerId, accountId) == profile;

    public bool InActiveProfile(string providerId, string accountId) => InProfile(ActiveProfile, providerId, accountId);

    /// <summary>Token log sources ("provider:account") visible in <paramref name="profile"/> (default: the active one).</summary>
    public IReadOnlySet<string> ActiveSources(string? profile = null)
    {
        var sources = Subscriptions.Where(s => s.Enabled && InProfile(profile ?? ActiveProfile, s.Provider, s.Account)).Select(s => s.Source).ToHashSet();
        // The Copilot logs and Antigravity conversations on this PC count with the subscription they belong to.
        if (CopilotLogs.Account(this, CopilotSignedIn) is { } login && sources.Contains($"{CopilotQuotaParser.ProviderId}:{login}"))
            sources.Add(CopilotLogs.Source);
        if (AntigravityLogs.Account(this) is { } antigravity && sources.Contains($"{AntigravityProvider.Id}:{antigravity}"))
            sources.Add(AntigravityLogs.Source);
        return sources;
    }

    public static string DataDirectory =>
        Environment.GetEnvironmentVariable("AVACODESTATS_DATA")
        ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AvaCodeStats");

    public static string SettingsPath => System.IO.Path.Combine(DataDirectory, "settings.json");
    public static string DatabasePath => System.IO.Path.Combine(DataDirectory, "usage.db");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Json) ?? new AppSettings();
        }
        catch (JsonException)
        {
            // Keep running on a broken file; the user can fix it via "Open settings".
        }
        return new AppSettings();
    }

    /// <summary>Edits stay in memory and <see cref="Save"/> does nothing (screenshot mode).</summary>
    [JsonIgnore]
    public bool ReadOnly { get; set; }

    public void Save()
    {
        if (ReadOnly) return;
        Directory.CreateDirectory(DataDirectory);
        // Write aside and swap in, so a crash or a concurrent save never leaves a half-written file.
        var tmp = $"{SettingsPath}.tmp.{Environment.ProcessId}.{Environment.CurrentManagedThreadId}";
        try
        {
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, SettingsPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }
}
