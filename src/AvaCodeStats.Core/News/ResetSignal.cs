using System.Text.Json;
using System.Text.RegularExpressions;

namespace AvaCodeStats.Core.News;

public enum Tracker { Forecast, Status, Both }

/// <summary>One public statement, possibly mirrored. No account data enters this type.</summary>
public sealed record ResetSignal(Tracker Source, string Post, DateTimeOffset Posted, DateTimeOffset Deadline,
    DateTimeOffset Checked, int? Score, bool Conflict = false)
{
    public const string ForecastUrl = "https://codex-reset.com/api/forecast";
    public const string StatusUrl = "https://codex-resets.com/api/v1/status";

    private static bool Fresh(DateTimeOffset stamp, DateTimeOffset now) =>
        (now - stamp).TotalMinutes is >= -2 and <= 45;

    public bool Active(DateTimeOffset now) =>
        Post is not null && Regex.IsMatch(Post, @"\Ahttps://x\.com/thsottiaux/status/[0-9]{5,25}\z")
        && Fresh(Checked, now) && (Posted - Checked).TotalMinutes <= 2 && (Posted - now).TotalMinutes <= 2
        && Deadline > now && (Deadline - Posted).TotalHours is > 0 and <= 72;

    private static JsonElement Field(JsonElement obj, string key) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value) ? value : default;
    private static string? Str(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
    private static DateTimeOffset? Date(JsonElement obj, string key) =>
        Field(obj, key) is { ValueKind: JsonValueKind.String } v && v.GetString()!.Length <= 40
        && Regex.IsMatch(v.GetString()!, @"T.*(?:Z|[+-][0-9]{2}:[0-9]{2})\z")
        && v.TryGetDateTimeOffset(out var stamp) ? stamp : null;

    private static JsonElement Parse(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 and <= 262144 }) return default;
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            return doc.RootElement.Clone();
        }
        catch (JsonException) { return default; }
    }

    public static bool HasFreshResponse(byte[]? forecast, byte[]? status, DateTimeOffset now)
    {
        try
        {
            return Date(Parse(forecast), "updated_at") is { } a && Fresh(a, now)
                || Date(Field(Parse(status), "meta"), "generated_at") is { } b && Fresh(b, now);
        }
        catch (InvalidOperationException) { return false; }
    }

    public static ResetSignal? Resolve(byte[]? forecast, byte[]? status, DateTimeOffset now)
    {
        // JsonDocument defers unescaping strings until property access.
        try { return Resolve(Parse(forecast), Parse(status), now); }
        catch (InvalidOperationException) { return null; }
    }

    private static ResetSignal? Resolve(JsonElement a, JsonElement b, DateTimeOffset now)
    {
        var data = Field(b, "data");
        var row = Field(data, "scheduled_reset");
        var info = Field(row, "source");
        var signal = Field(a, "official_signal");
        var window = Field(signal, "window");
        var aTime = Date(a, "updated_at");
        var bTime = Date(Field(b, "meta"), "generated_at");
        var latest = Field(data, "latest_reset");
        var last = new[] { Date(a, "last_reset_at"), Str(latest, "reset_type") is null or "regular" ? Date(latest, "announced_at") : null }.Max();
        var mode = Str(a, "mode");
        var summary = Str(signal, "summary");
        var state = Str(row, "status");
        static bool Excluded(string? text) => text != null && Regex.IsMatch(text,
            @"\b(bank\w*|manual\w*|redeem\w*|credits?|cancel\w*|postpon\w*|delay\w*|no|not|won['’]t|might|maybe|unlikely|isn['’]t|cannot|skip\w*)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var excluded = Excluded(summary) || Str(signal, "status") is "cancelled" or "canceled" or "withdrawn";
        var statusExcluded = Excluded(Str(row, "text"));
        var score = Field(Field(signal, "score"), "value");
        ResetSignal? Candidate(Tracker source, string? id, string? url, DateTimeOffset? stamp,
            DateTimeOffset? posted, DateTimeOffset? deadline, int? points = null)
        {
            if (url != "https://x.com/thsottiaux/status/" + id || stamp == null || posted == null
                || deadline == null || last >= posted) return null;
            var item = new ResetSignal(source, url, posted.Value, deadline.Value, stamp.Value, points);
            return item.Active(now) ? item : null;
        }

        var first = mode == "announced" && Str(signal, "signal_type") == "dated_commitment"
            && (Field(signal, "kind").ValueKind == JsonValueKind.Undefined || Str(signal, "kind") == "signal")
            && Str(window, "target_kind") == "deadline"
            && summary != null && Regex.IsMatch(summary, @"\bresets?\b", RegexOptions.IgnoreCase) && !excluded
            ? Candidate(Tracker.Forecast, Str(signal, "tweet_id"), Str(signal, "url"), aTime, Date(signal, "at"),
                Date(window, "end_at"), score.ValueKind == JsonValueKind.Number && score.TryGetInt32(out var n)
                    && n is >= 0 and <= 100 ? n : null) : null;
        var second = state == "scheduled" && !statusExcluded && Str(row, "reset_type") == "regular"
            && Str(info, "author") == "thsottiaux" && Str(info, "type") is null or "x_post"
            ? Candidate(Tracker.Status, Str(row, "id"), Str(info, "url"), bTime, Date(row, "announced_at"),
                Date(row, "scheduled_for")) : null;

        if (first != null && second != null)
            return first with
            {
                Source = Tracker.Both,
                Conflict = first.Post != second.Post || (first.Deadline - second.Deadline).Duration().TotalSeconds > 60,
                Deadline = first.Deadline > second.Deadline ? first.Deadline : second.Deadline,
                Checked = first.Checked < second.Checked ? first.Checked : second.Checked,
                Posted = first.Posted < second.Posted ? first.Posted : second.Posted,
            };

        // An explicit withdrawal supersedes a mirror. An unreachable feed casts no vote.
        if ((first ?? second) is not { } only) return null;
        var other = first == null ? aTime : bTime;
        if (other is not { } stamp || !Fresh(stamp, now) || stamp < only.Posted) return only;
        if (first != null ? statusExcluded || state is "cancelled" or "canceled" or "completed" or "postponed" or "withdrawn"
            : excluded || mode is "cancelled" or "canceled") return null;
        var disagrees = first != null ? row.ValueKind is JsonValueKind.Null or JsonValueKind.Object : mode != null;
        return disagrees ? only with { Conflict = true, Checked = stamp < only.Checked ? stamp : only.Checked } : only;
    }
}
