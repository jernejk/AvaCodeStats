using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AvaCodeStats.Core.News;

public enum NewsKind { Launch, Feature, Boost }

public sealed record LabUpdate(string Provider, NewsKind Kind, string Title, string Detail, string Url,
    DateTimeOffset Published, DateTimeOffset Expires)
{
    public bool Visible(DateTimeOffset now) => Published <= now && now < Expires && Url != null &&
        (Provider switch
        {
            "codex" => ReleaseFeed.OpenAiLink.IsMatch(Url),
            "claude-code" => Url is ReleaseFeed.ClaudeNotes or ReleaseFeed.ClaudeBoost,
            "grok-bot" => Url == ReleaseFeed.GrokBoost,
            _ => false,
        });

    // A revised headline, a mirror or a regrouped launch must not replay the same model.
    public IEnumerable<string> Ids => Kind == NewsKind.Launch
        ? Detail.Split(" · ").Select(model => Provider + "/" + model) : [Url];
}

public static class ReleaseFeed
{
    public const string OpenAi = "https://openai.com/news/rss.xml";
    public const string ClaudeNotes = "https://platform.claude.com/docs/en/release-notes/overview";
    public const string Claude = ClaudeNotes + ".md";
    internal const string ClaudeBoost = "https://support.claude.com/en/articles/19096155-holiday-2026-usage-promotion";
    internal const string GrokBoost = "https://x.com/bot/status/2135511441415491678";

    // Curated public announcements only. These dates never enter a usage calculation.
    public static IReadOnlyList<LabUpdate> Offers { get; } =
    [
        new("claude-code", NewsKind.Boost, "Claude · 2× usage", "Eligible paid plans · 5-hour and weekly limits",
            ClaudeBoost, new(2026, 12, 21, 19, 0, 0, TimeSpan.Zero), new(2027, 1, 4, 0, 0, 0, TimeSpan.Zero)),
        new("grok-bot", NewsKind.Boost, "Grok Bot · 2× weekly limits", "Individual plans · through 4 Jan, cutoff unspecified",
            GrokBoost, new(2026, 12, 22, 0, 0, 0, TimeSpan.Zero), new(2027, 1, 5, 0, 0, 0, TimeSpan.Zero)),
    ];

    private static Regex Pattern(string pattern) => new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    internal static readonly Regex OpenAiLink = Pattern(@"\Ahttps://openai\.com/index/[a-z0-9-]{1,120}/?\z");
    private static readonly Regex Gpt = Pattern(
        @"\A(?:Introducing |Meet )?GPT-([0-9]{1,2}(?:\.[0-9]{1,2})?) ((?:Luna|Terra|Sol|Astra)(?:(?:, | and |, and | & )(?:Luna|Terra|Sol|Astra))*)\z");
    private static readonly Regex Launch = Pattern(@"^[*-] (?:We[’']ve launched|We launched|Introducing) (?=Claude )");
    private static readonly Regex ClaudeName = Pattern(@"\GClaude ((?:Haiku|Sonnet|Opus|Fable) [0-9]{1,2}(?:\.[0-9]{1,2})?)\b(?!\.[0-9]|-)(?:, and |, | and )?");
    private static readonly Regex MarkdownLink = Pattern(@"\[([^\]]+)\]\([^)]+\)");

    /// <summary>Null means the feed was unusable. Only a successful parse can seed first sync.</summary>
    public static IReadOnlyList<LabUpdate>? Parse(string provider, byte[] bytes, DateTimeOffset now)
    {
        if (bytes.Length is 0 or > 2097152) return null;
        try
        {
            var text = new UTF8Encoding(false, true).GetString(bytes);
            var entries = provider switch
            {
                "codex" => ParseRss(text),
                "claude-code" => ParseNotes(text),
                _ => null,
            };
            if (entries == null) return null;
            var seen = new HashSet<string>();
            return entries.Where(x => x.Visible(now)).OrderByDescending(x => x.Published)
                .GroupBy(x => (x.Kind, x.Published.UtcDateTime.Date))
                .Select(group =>
                {
                    var lead = group.First();
                    if (lead.Kind != NewsKind.Launch) return lead;
                    var names = group.SelectMany(x => x.Detail.Split(" · ")).Where(seen.Add).ToList();
                    return lead with { Detail = string.Join(" · ", names) };
                }).Where(x => x.Detail.Length > 0).Take(24).ToList();
        }
        catch (Exception e) when (e is XmlException or DecoderFallbackException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private static List<LabUpdate>? ParseRss(string text)
    {
        using var reader = XmlReader.Create(new StringReader(text), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2097152
        });
        var root = XDocument.Load(reader).Root;
        if (root?.Name != "rss" || root.Element("channel") is not { } channel) return null;
        var entries = new List<LabUpdate>();
        var valid = false;
        foreach (var item in channel.Elements("item").Take(100))
        {
            var title = item.Element("title")?.Value.Trim().Replace('‑', '-');
            var url = item.Element("link")?.Value.Trim();
            if (title is not { Length: > 0 and <= 240 } || url == null || !OpenAiLink.IsMatch(url)
                || !DateTimeOffset.TryParseExact(item.Element("pubDate")?.Value.Trim().Replace("+0000", "GMT"),
                    ["r", "ddd, d MMM yyyy HH:mm:ss 'GMT'"], CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var date)
                || date.Year >= 9999) continue;
            valid = true;
            if (title == "Meet Skydive" && url.TrimEnd('/') == "https://openai.com/index/meet-skydive")
                entries.Add(new("codex", NewsKind.Feature, title, "Control your Mac with ChatGPT", url, date, date.AddDays(7)));
            if (Gpt.Match(title) is not { Success: true } match) continue;
            var names = new[] { "Luna", "Terra", "Sol", "Astra" }.Where(match.Groups[2].Value.Contains)
                .Select(name => name + " " + match.Groups[1].Value);
            entries.Add(new("codex", NewsKind.Launch, "Codex models", string.Join(" · ", names), url, date, date.AddDays(14)));
        }
        return valid ? entries : null;
    }

    private static List<LabUpdate>? ParseNotes(string text)
    {
        if (!text.Contains("Claude") || text.TrimStart().StartsWith('<')) return null;
        var entries = new List<LabUpdate>();
        var date = default(DateTimeOffset);
        var valid = false;
        using var lines = new StringReader(text);
        while (lines.ReadLine() is { } line)
        {
            if (line.StartsWith("### "))
            {
                if (!DateTimeOffset.TryParseExact(line[4..].Trim(), "MMMM d, yyyy", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out date) || date.Year >= 9999) date = default;
                else valid = true;
                continue;
            }
            if (date == default || line.Length is < 14 or > 8192 || line[0] is not ('*' or '-')) continue;
            var clean = MarkdownLink.Replace(line[..Math.Min(600, line.Length)], "$1").Replace("**", "");
            if (Launch.Match(clean) is not { Success: true } prefix) continue;
            var names = new List<string>();
            for (var m = ClaudeName.Match(clean, prefix.Length); m.Success; m = m.NextMatch()) names.Add(m.Groups[1].Value);
            if (names.Count > 0) entries.Add(new("claude-code", NewsKind.Launch, "Claude models",
                string.Join(" · ", names), ClaudeNotes, date, date.AddDays(14)));
        }
        return valid ? entries : null;
    }
}
