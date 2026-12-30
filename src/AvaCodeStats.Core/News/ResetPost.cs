using System.Text.Json;
using System.Text.RegularExpressions;

namespace AvaCodeStats.Core.News;

public enum PostKind { Unknown, Automatic, Banked, Both }

/// <summary>A post can supply context for an observed early reset. It cannot create one.</summary>
public sealed record ResetPost(string Provider, string Id, string Url, DateTimeOffset Posted, PostKind Kind)
{
    public const string CodexFeed = "https://tokenusage.dev/api/resets";
    public const string AntigravityFeed = "https://tokenusage.dev/api/antigravity-resets";
    public const string CodexSite = "https://tokenusage.dev/resets";
    public const string AntigravitySite = "https://tokenusage.dev/antigravity-reset";
    public bool Automatic => Kind is PostKind.Automatic or PostKind.Both;
    public string Title => Kind switch
    {
        PostKind.Automatic => "Automatic reset announced",
        PostKind.Banked => "Manual reset grant",
        PostKind.Both => "Automatic reset and manual grant",
        _ => "Unclassified announcement",
    };

    public bool Visible(DateTimeOffset now) =>
        Provider is "codex" or "antigravity" && (now - Posted).TotalDays is >= 0 and < 90
        && Id != null && Regex.IsMatch(Id, @"\A[0-9]{5,25}\z")
        && (Url == "https://x.com/i/status/" + Id ||
            Url == "https://x.com/" + (Provider == "codex" ? "thsottiaux" : "antigravity") + "/status/" + Id);

    private static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String ? field.GetString() : null;

    private static DateTimeOffset? Time(JsonElement row, string name) =>
        row.TryGetProperty(name, out var field) && field.ValueKind == JsonValueKind.String &&
        field.GetString() is { Length: <= 40 } s && Regex.IsMatch(s, @"T.*(?:Z|[+-]\d\d:\d\d)\z")
        && field.TryGetDateTimeOffset(out var at) ? at : null;

    public static IReadOnlyList<ResetPost>? Parse(string provider, byte[]? bytes, DateTimeOffset now)
    {
        if (bytes is not { Length: > 0 and <= 262144 } || provider is not ("codex" or "antigravity")) return null;
        try
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16, AllowDuplicateProperties = false });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("resets", out var rows)
                || rows.ValueKind != JsonValueKind.Array
                || Text(root, "source") != (provider == "codex" ? CodexSite : AntigravitySite)
                || Time(root, "generatedAt") is not { } stamp || (now - stamp).TotalMinutes is < -2 or > 60) return null;
            var posts = new Dictionary<string, ResetPost>();
            bool validArchive = false;
            foreach (var row in rows.EnumerateArray().Take(100))
            {
                if (row.ValueKind != JsonValueKind.Object || Text(row, "postId") is not { } id
                    || Text(row, "url") is not { } url || Time(row, "postedAt") is not { } at || at > stamp) continue;
                var kind = Text(row, "resetType") switch
                {
                    "automatic" => PostKind.Automatic, "banked" => PostKind.Banked, "both" => PostKind.Both,
                    _ => PostKind.Unknown,
                };
                var post = new ResetPost(provider, id, url, at, kind);
                if (!post.Visible(now))
                {
                    if ((now - at).TotalDays >= 90 && post.Visible(at)) validArchive = true;
                    continue;
                }
                // Ambiguous duplicates cannot explain someone's usage.
                if (posts.TryGetValue(id, out var other) && other != post) post = other with { Kind = PostKind.Unknown };
                posts[id] = post;
            }
            return posts.Count == 0 && !validArchive && rows.GetArrayLength() > 0 ? null : posts.Values.OrderByDescending(p => p.Posted).ToArray();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }
}
