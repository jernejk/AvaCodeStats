using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using AvaCodeStats.Core.Providers.Antigravity;
using AvaCodeStats.Core.Providers.GitHubCopilot;
using AvaCodeStats.Core.Tokens;

namespace AvaCodeStats.Core;

public static class Profiles
{
    /// <summary>The quotas with a star (<see cref="AppSettings.Starred"/>), from any subscription.</summary>
    public const string Starred = "starred";
    public const string Work = "work";
    public const string Personal = "personal";
    /// <summary>Everything, regardless of profile.</summary>
    public const string Unified = "unified";

    public static readonly string[] All = [Starred, Work, Personal, Unified];

    public static string Label(string profile) => profile switch
    {
        Starred => "Starred",
        Work => "Work",
        Personal => "Personal",
        _ => "All",
    };

    /// <summary>" in the Work profile", to go into a sentence; nothing for All.</summary>
    public static string In(string profile) => profile is Starred or Work or Personal ? $" in the {Label(profile)} profile" : "";

    /// <summary>Whether a profile can hold work and personal subscriptions side by side.</summary>
    public static bool IsMixed(string profile) => profile is not (Work or Personal);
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

    /// <summary>Optional subscription fee in USD. Never inferred from usage.</summary>
    public double? MonthlyUsd { get; set; }

    [JsonIgnore]
    public string Source => $"{Provider}:{Account}";
}

/// <summary>The settings, as in settings.json. A list that is null there is an empty one.</summary>
public sealed class AppSettings
{
    public int PollMinutes { get; set; } = 5;

    /// <summary>Profile shown in the dashboard: "starred", "work", "personal" or "unified".</summary>
    public string ActiveProfile { get; set; } = Profiles.Work;

    /// <summary>Profile the tray ring and the summary popup follow ("starred", "work", "personal" or "unified").</summary>
    public string TrayProfile { get; set; } = Profiles.Work;

    /// <summary>"system", "light" or "dark".</summary>
    public string ThemeMode { get; set; } = "system";

    /// <summary>"default" or "avanade" (accent, chart palette and signature details).</summary>
    public string Brand { get; set; } = "default";

    /// <summary>Subscriptions to track. Empty = discover GitHub CLI accounts, Claude Code and Codex on startup.</summary>
    public List<SubscriptionConfig> Subscriptions { get; set => field = value ?? []; } = [];

    /// <summary>Quotas with a star, "provider:account:metric": what the Starred profile shows.</summary>
    public List<string> Starred { get; set => field = value ?? []; } = [];

    /// <summary>Quota shown in the tray per profile, "provider:account:metric". Missing = the one most over pace.</summary>
    public Dictionary<string, string> TrayKeys { get; set => field = value ?? []; } = [];

    /// <summary>Subscriptions ("provider:account") folded to their most pressing quota on the Limits page.</summary>
    public List<string> CollapsedGroups { get; set => field = value ?? []; } = [];

    /// <summary>The same for the tray summary popup, which is folded separately.</summary>
    public List<string> CollapsedTrayGroups { get; set => field = value ?? []; } = [];

    /// <summary>Extra or replacement model prices (USD per million tokens) for the cost estimate.</summary>
    public List<ModelPrice> Pricing { get; set => field = value ?? []; } = [];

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

    public bool ResetForecasts { get; set; }
    public bool ResetAnnouncements { get; set; }
    public bool LabNews { get; set; }
    public DateTimeOffset? NewsSnoozedUntil { get; set; }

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

    /// <summary>Whether a subscription is in a profile. Starred has those with a starred quota.</summary>
    public bool InProfile(string profile, string providerId, string accountId) => profile switch
    {
        Profiles.Unified => true,
        Profiles.Starred => Starred.Any(quota => quota.StartsWith($"{providerId}:{accountId}:", StringComparison.Ordinal)),
        _ => ProfileOf(providerId, accountId) == profile,
    };

    /// <summary>Whether a profile shows a quota: a limited one, of a subscription that is switched on.</summary>
    public bool Shows(string profile, UsageSnapshot quota) =>
        !quota.Unlimited && quota.Entitlement > 0
        && Subscriptions.Any(s => s.Enabled && s.Provider == quota.ProviderId && s.Account == quota.AccountId)
        && (profile == Profiles.Starred ? IsStarred(quota.Key) : InProfile(profile, quota.ProviderId, quota.AccountId));

    public bool IsStarred(SubscriptionKey quota) => Starred.Contains(quota.ToString());

    /// <summary>Gives a quota a star, or takes it away.</summary>
    public void Star(SubscriptionKey quota, bool on)
    {
        Starred.RemoveAll(q => q == quota.ToString());
        if (on) Starred.Add(quota.ToString());
    }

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

    public static string DataDirectory { get; } =
        Environment.GetEnvironmentVariable("AVACODESTATS_DATA")
        ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AvaCodeStats");

    public static string SettingsPath => System.IO.Path.Combine(DataDirectory, "settings.json");
    public static string DatabasePath => System.IO.Path.Combine(DataDirectory, "usage.db");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // People edit the file by hand, and the README's example has comments.
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>These settings as they were last read or saved: whatever differs from it was changed in the app.</summary>
    private JsonObject? _last;

    private JsonObject ToJson() => JsonSerializer.SerializeToNode(this, Json)!.AsObject();

    private static AppSettings Remember(AppSettings read)
    {
        read._last = read.ToJson();
        return read;
    }

    /// <summary>The settings to start with: the file's, or the defaults when there is none or it has a mistake in it.</summary>
    public static AppSettings Load(string? path = null)
    {
        path ??= SettingsPath;
        try
        {
            return Read(path);
        }
        catch (JsonException)
        {
            return Remember(new AppSettings()); // the next save keeps a copy of the file
        }
    }

    /// <summary>The settings in the file, or the defaults when there is none. A mistake in it throws a <see cref="JsonException"/>.</summary>
    public static AppSettings Read(string? path = null)
    {
        path ??= SettingsPath;
        var read = File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) : null;
        return Remember(read ?? new AppSettings());
    }

    /// <summary>Edits stay in memory and <see cref="Save"/> does nothing (screenshot mode).</summary>
    [JsonIgnore]
    public bool ReadOnly { get; set; }

    /// <summary>Writes what the app has changed. Edits of the file that were not reloaded yet stay in it.</summary>
    public void Save(string? path = null)
    {
        if (ReadOnly) return;
        path ??= SettingsPath;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var now = ToJson();
        var merged = Merge(now, path);
        // Write aside and swap in, so a crash or a concurrent save never leaves a half-written file.
        var tmp = $"{path}.tmp.{Environment.ProcessId}.{Environment.CurrentManagedThreadId}";
        try
        {
            File.WriteAllText(tmp, merged.ToJsonString(Json));
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
        _last = now;
    }

    /// <summary>
    /// What to write: the settings that the app has changed, and for the others what the file says now. A file with a mistake
    /// in it can't be read for that, so it is copied to "settings.json.broken" before it is replaced.
    /// </summary>
    private JsonObject Merge(JsonObject now, string path)
    {
        try
        {
            if (!File.Exists(path)) return now;
            JsonObject file;
            try { file = Read(path).ToJson(); }
            catch (JsonException) { File.Copy(path, path + ".broken", overwrite: true); return now; }
            if (_last is null) return now;

            var merged = new JsonObject();
            foreach (var name in now.Concat(file).Select(p => p.Key).Distinct())
            {
                var changed = !JsonNode.DeepEquals(now[name], _last[name]);
                var value = changed ? MergeNames(now[name], _last[name], file[name]) : file[name];
                if (value is not null) merged[name] = value.DeepClone();
            }
            return merged;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return now; } // saving matters more
    }

    /// <summary>
    /// A setting that the app has changed. A list of names, such as the starred quotas, takes over what the app added and
    /// removed, so that names added to the file by hand stay in it; anything else is as the app has it.
    /// </summary>
    private static JsonNode? MergeNames(JsonNode? now, JsonNode? last, JsonNode? file)
    {
        if (Names(now) is not { } mine || Names(last) is not { } before || Names(file) is not { } theirs) return now;
        return new JsonArray([.. theirs.Except(before.Except(mine)).Union(mine.Except(before)).Select(n => JsonValue.Create(n))]);

        static List<string>? Names(JsonNode? list) =>
            list is JsonArray a && a.All(n => n?.GetValueKind() == JsonValueKind.String) ? [.. a.Select(n => n!.GetValue<string>())] : null;
    }
}
