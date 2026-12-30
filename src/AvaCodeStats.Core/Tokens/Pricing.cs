using System.Collections.Concurrent;

namespace AvaCodeStats.Core.Tokens;

/// <summary>USD per million tokens. Cache writes default to 1.25× (5 min) and 2× (1 h) input.</summary>
public sealed class ModelPrice
{
    /// <summary>Model id prefix, e.g. "claude-opus-5-5". The longest matching prefix wins.</summary>
    public string Model { get; set; } = "";
    public double Input { get; set; }
    public double Output { get; set; }
    public double CacheRead { get; set; }
    public double? CacheWrite5m { get; set; }
    public double? CacheWrite1h { get; set; }
    /// <summary>Price multiplier when the call ran in fast mode.</summary>
    public double FastMultiplier { get; set; } = 2;

    /// <summary>
    /// Input tokens (cached and cache writes included) above which the whole call is billed at long-context rates,
    /// such as GPT-6's 272K; null = no long-context rate.
    /// </summary>
    public long? LongContextAbove { get; set; }
    /// <summary>Long-context multiplier of the input, cache read and cache write prices.</summary>
    public double LongContextInputMultiplier { get; set; } = 2;
    /// <summary>Long-context multiplier of the output price.</summary>
    public double LongContextOutputMultiplier { get; set; } = 1.5;

    public double Write5m => CacheWrite5m ?? Input * 1.25;
    public double Write1h => CacheWrite1h ?? Input * 2;
}

/// <param name="FastPremium">The part of the other figures that is the fast-mode surcharge (already included in <see cref="Total"/>).</param>
public sealed record CostParts(double Input, double CacheRead, double CacheWrite, double Output, double CacheSavings, bool Priced,
    double FastPremium = 0)
{
    public double Total => Input + CacheRead + CacheWrite + Output;
    public double WithoutCacheHits => Total + CacheSavings;
    public static CostParts Zero { get; } = new(0, 0, 0, 0, 0, true);

    public static CostParts operator +(CostParts a, CostParts b) =>
        new(a.Input + b.Input, a.CacheRead + b.CacheRead, a.CacheWrite + b.CacheWrite, a.Output + b.Output,
            a.CacheSavings + b.CacheSavings, a.Priced && b.Priced, a.FastPremium + b.FastPremium);
}

/// <summary>
/// API list prices used to put a dollar figure on subscription usage ("API estimate"). Built in: Anthropic's Claude
/// (Nov 2026), OpenAI's GPT-6 and Google's Gemini 4 (Dec 2026) list prices. Add other models, or replace these,
/// under "pricing" in settings.json.
/// </summary>
public sealed class PriceTable
{
    public static IReadOnlyList<ModelPrice> Defaults { get; } =
    [
        P("claude-fable-5-2", 8, 40, 0.20), P("claude-mythos-5-2", 8, 40, 0.20),
        P("claude-fable-5-1", 10, 50, 1.00), P("claude-mythos-5-1", 10, 50, 1.00),
        P("claude-fable-5", 10, 50, 1.00), P("claude-mythos-5", 10, 50, 1.00),
        P("claude-opus-5-5", 4, 20, 0.20), P("claude-opus-5", 5, 25, 0.50),
        P("claude-opus-4-8", 5, 25, 0.50), P("claude-opus-4-7", 5, 25, 0.50),
        P("claude-opus-4-6", 5, 25, 0.50), P("claude-opus-4-5", 5, 25, 0.50),
        P("claude-opus-4", 15, 75, 1.50),
        P("claude-sonnet-5-5", 2, 10, 0.10), P("claude-sonnet-5", 2, 10, 0.20),
        P("claude-sonnet-4", 3, 15, 0.30),
        P("claude-haiku-5-5", 0.10, 0.50, 0.01), P("claude-haiku-4-5", 1, 5, 0.10),

        // OpenAI, standard tier (developers.openai.com/api/docs/pricing). Cache writes cost 1.25× input; a call over
        // 272K input tokens costs 2× the input and cache prices and 1.5× the output price.
        Gpt("gpt-6.2-astra", 8, 40, 0.40), Gpt("gpt-6.2-sol", 2, 10, 0.10),
        Gpt("gpt-6.1-sol", 2, 10, 0.10), Gpt("gpt-6.1-terra", 1, 5, 0.05),
        Gpt("gpt-6-astra", 10, 50, 1.00), Gpt("gpt-6-sol", 2, 10, 0.20), Gpt("gpt-6-luna", 0.10, 0.50, 0.01),

        // Google, standard tier (aistudio.google.com/docs/pricing). Caching is implicit, with no write fee.
        NoWriteFee("gemini-4-carbon", 4, 20, 0.20), NoWriteFee("gemini-4-neon", 3, 15, 0.15),
        NoWriteFee("gemini-4-hydrogen", 1.50, 7.50, 0.075),

        // Microsoft's coding model in GitHub Copilot, at the price Copilot logs with each call.
        NoWriteFee("mai-code-2-flash", 0.10, 0.50, 0.01),
    ];

    private readonly List<ModelPrice> _prices;
    private readonly ConcurrentDictionary<string, ModelPrice?> _found = new();

    public PriceTable(IEnumerable<ModelPrice>? overrides = null)
    {
        // Overrides first so an equal-length prefix from settings beats the default.
        _prices = (overrides ?? []).Concat(Defaults).ToList();
    }

    /// <summary>
    /// The price whose model id is the longest prefix of <paramref name="model"/> that ends at a separator: "gemini-4-neon"
    /// prices "gemini-4-neon-xhigh", but "claude-opus-5-5" doesn't price "claude-opus-5-50". Dots and dashes count as the
    /// same, since tools write versions both ways (Copilot logs "claude-opus-5.5" for Anthropic's "claude-opus-5-5").
    /// </summary>
    public ModelPrice? Find(string model) => _found.GetOrAdd(model, Search);

    private ModelPrice? Search(string model)
    {
        var key = Key(model);
        return _prices
            .Where(p => Prefixes(Key(p.Model), key))
            .OrderByDescending(p => p.Model.Length)
            .FirstOrDefault();
    }

    private static string Key(string model) => model.Replace('.', '-');

    private static bool Prefixes(string prefix, string model) =>
        model.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
        && (model.Length == prefix.Length || prefix.Length == 0 || !char.IsLetterOrDigit(prefix[^1]) || !char.IsLetterOrDigit(model[prefix.Length]));

    public CostParts Cost(TokenEvent e)
    {
        if (Find(e.Model) is not { } p) return CostParts.Zero with { Priced = false };
        var m = e.Speed == "fast" ? p.FastMultiplier : 1;
        var longContext = p.LongContextAbove is { } above && e.Input + e.CacheRead + e.CacheWrite > above;
        var inputRate = longContext ? p.LongContextInputMultiplier : 1;
        var outputRate = longContext ? p.LongContextOutputMultiplier : 1;
        const double M = 1_000_000;
        var input = e.Input * p.Input * inputRate / M;
        var cacheRead = e.CacheRead * p.CacheRead * inputRate / M;
        var cacheWrite = (e.CacheWrite5m * p.Write5m + e.CacheWrite1h * p.Write1h) * inputRate / M;
        var output = e.Output * p.Output * outputRate / M;
        var baseTotal = input + cacheRead + cacheWrite + output;
        return new CostParts(
            input * m, cacheRead * m, cacheWrite * m, output * m,
            e.CacheRead * (p.Input - p.CacheRead) * inputRate * m / M,
            true,
            m > 1 ? baseTotal * (m - 1) : 0);
    }

    private static ModelPrice P(string model, double input, double output, double cacheRead) =>
        new() { Model = model, Input = input, Output = output, CacheRead = cacheRead };

    private static ModelPrice Gpt(string model, double input, double output, double cacheRead) =>
        new() { Model = model, Input = input, Output = output, CacheRead = cacheRead, LongContextAbove = 272_000 };

    private static ModelPrice NoWriteFee(string model, double input, double output, double cacheRead) =>
        new() { Model = model, Input = input, Output = output, CacheRead = cacheRead, CacheWrite5m = 0, CacheWrite1h = 0 };
}
