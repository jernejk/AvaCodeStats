using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.Tokens;
using AvaCodeStats.Theming;

namespace AvaCodeStats.Views;

/// <summary>Cost and token usage of local AI tools (Claude Code, Codex, GitHub Copilot, Antigravity), read from their logs.</summary>
public partial class AnalyticsPage : UserControl, IPage
{
    public const string CostMode = "cost";
    public const string TokensMode = "tokens";

    private readonly AppHost _host;
    private readonly string _mode;
    private string _range = "30d";
    private ReportReader.Request? _request;
    private TokenReport? _report;
    private TimeSpan _bucket;
    private Palette? _palette;

    internal AnalyticsPage(AppHost host, string mode)
    {
        _host = host;
        _mode = mode;
        InitializeComponent();
        Range30.IsChecked = true;
        Unloaded += (_, _) => ReleaseReport();
        Intro.Text = IsCost
            ? "Claude Code, Codex, GitHub Copilot and Antigravity, read from their logs on this PC.\nCost is an API list-price estimate of the same usage."
            : "Claude Code, Codex, GitHub Copilot and Antigravity, read from their logs on this PC.";
        Sub.Text = "Loading…";
        if (!IsCost)
        {
            SpeedCard.Visibility = Visibility.Collapsed;
            Leverage.Visibility = Visibility.Collapsed;
            SpeedColumn.Width = new GridLength(0);
        }
    }

    public string Title => IsCost ? "Cost" : "Tokens";
    private bool IsCost => _mode == CostMode;
    private double Value(TokenTotals t) => IsCost ? t.Cost.Total : t.Total;
    private string Show(double v) => IsCost ? Fmt.Money(v) : Fmt.Tokens(v);

    private void OnRange(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string r }) { _range = r; if (IsLoaded) Refresh(); }
    }

    private void OnBreakdown(object sender, RoutedEventArgs e)
    {
        if (IsLoaded) FillRows();
    }

    private void ReleaseReport()
    {
        _request?.Release();
        _request = null;
    }

    internal Task Ready { get; private set; } = Task.CompletedTask;
    public void Refresh()
    {
        var settings = _host.Settings;
        var nothing = _host.NothingStarred(settings.ActiveProfile);
        Empty.Text = nothing;
        foreach (UIElement part in Parts.Children)
            part.Visibility = (part == Empty) == (nothing is not null) ? Visibility.Visible : Visibility.Collapsed;
        if (nothing != null) { ReleaseReport(); return; }
        var request = _host.Reports.Read(settings, _range, _request);
        if (_request == request)
        {
            if (!Ready.IsCompleted) { Results.Visibility = Visibility.Collapsed; return; }
            if (_palette != ThemeService.Current) Render();
            if (IsCost && request.Work.IsCompletedSuccessfully) Leverage.Show(settings, request.Work.Result);
            return;
        }
        _request = request;
        Ready = ReadAsync(request);
    }

    private async Task ReadAsync(ReportReader.Request request)
    {
        if (!request.Work.IsCompleted)
        {
            LoadStatus.Text = "Loading local activity…";
            Results.Visibility = Visibility.Collapsed;
        }
        try
        {
            var result = await request.Work;
            if (request != _request) return;
            _report = result.Report;
            _bucket = result.Bucket;
            Render();
            if (IsCost) Leverage.Show(_host.Settings, result);
            LoadStatus.Text = _report.Totals.Total == 0 ? "No local activity in this range." : "Local activity ready";
            Results.Visibility = Visibility.Visible;
        }
        catch (Exception)
        {
            if (request != _request) return;
            ReleaseReport();
            LoadStatus.Text = "Local activity unavailable. Refresh to retry.";
            Results.Visibility = Visibility.Collapsed;
        }
    }

    private sealed record ProviderRow(string Name, string Sessions, string Value, string Detail, Brush Dot);
    private sealed record Stat(string Label, string Value);
    private sealed record LegendEntry(string Label, string Value, Brush Swatch);

    /// <param name="Tool">" · Tool" after a model that another tool used too, shown in secondary text; else empty.</param>
    private sealed record Row(int Rank, string Name, string Tool, string Cost, string Share, string Tokens, Brush Dot, Visibility DotVisibility, Brush Bar, double ShareValue)
    {
        public GridLength ShareLength => new(Math.Max(0.002, ShareValue), GridUnitType.Star);
        public GridLength RestLength => new(Math.Max(0, 1 - ShareValue), GridUnitType.Star);
    }

    private void Render()
    {
        if (_report is not { } rep) return;
        var p = _palette = ThemeService.Current;
        var total = Math.Max(1e-9, Value(rep.Totals));

        Total.Text = Show(Value(rep.Totals));
        Sub.Text = IsCost ? $"Estimated API cost · {Fmt.Count(rep.Sessions, "session")}"
            : $"{Fmt.Tokens(rep.Totals.Uncached)} uncached incl. output · {Fmt.Count(rep.Sessions, "session")}\n{Fmt.Money(rep.Totals.Cost.Total)} at API prices";
        Unpriced.Text = IsCost && rep.UnpricedModels.Count > 0
            ? $"{string.Join(", ", rep.UnpricedModels)} {(rep.UnpricedModels.Count == 1 ? "has" : "have")} no price yet, so {(rep.UnpricedModels.Count == 1 ? "it counts" : "they count")} as $0. Add prices under \"pricing\" in the settings file."
            : "";
        UnpricedNote.Visibility = Unpriced.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        InPlace.SetItems(Providers, rep.ByProvider.OrderByDescending(g => Value(g.Totals)).Select(g => new ProviderRow(
            ProviderFactory.DisplayName(g.Key), Fmt.Count(g.Sessions, "session"), Show(Value(g.Totals)),
            IsCost ? $"{Value(g.Totals) / total:P1} of cost · {Fmt.Tokens(g.Totals.Total)} tokens"
                   : $"{Value(g.Totals) / total:P1} of tokens · {Fmt.Money(g.Totals.Cost.Total)}",
            ThemeService.Brush(p.ForProviderChart(g.Key)))).ToList());

        var t = rep.Totals;
        InPlace.SetItems(Totals, new[]
        {
            new Stat("Processed tokens", Fmt.Tokens(t.Total)), new Stat("Cached input", Fmt.Tokens(t.CacheRead)),
            new Stat("Cache writes", Fmt.Tokens(t.CacheWrite)), new Stat("Other input", Fmt.Tokens(t.Input)),
            new Stat("Output", Fmt.Tokens(t.Output)), new Stat("Cache savings", Fmt.Money(t.Cost.CacheSavings)),
        });

        TypeTitle.Text = IsCost ? "Cost by type" : "Tokens by type";
        DrawMix(t);
        var shades = p.TypeShades;
        var types = IsCost
            ? new[] { ("Input", t.Cost.Input), ("Cache read", t.Cost.CacheRead), ("Cache write", t.Cost.CacheWrite), ("Output", t.Cost.Output) }
            : new[] { ("Input", (double)t.Input), ("Cache read", (double)t.CacheRead), ("Cache write", (double)t.CacheWrite), ("Output", (double)t.Output) };
        TypeBar.SetParts(types.Select((x, i) => (x.Item2, shades[i])).ToList());
        InPlace.SetItems(TypeLegend, types.Select((x, i) => new LegendEntry(x.Item1, Show(x.Item2), ThemeService.Brush(shades[i]))).ToList());

        if (IsCost)
        {
            var speed = new[] { ("Standard", rep.StandardSpeed.Total, shades[1]), ("Fast", rep.FastSpeed.Total, shades[3]) };
            SpeedBar.SetParts(speed.Select(x => (x.Item2, x.Item3)).ToList());
            InPlace.SetItems(SpeedLegend, speed.Select(x => new LegendEntry(x.Item1, Fmt.Money(x.Item2), ThemeService.Brush(x.Item3))).ToList());
            FastPremium.Text = $"Fast premium {Fmt.Money(rep.FastSpeed.FastPremium)}";
        }

        DrawChart(rep);
        FillRows();
    }

    private void DrawMix(TokenTotals t)
    {
        var mix = t.Composition(IsCost);
        var dark = ThemeService.Current.IsDark;
        var parts = new[]
        {
            ("Uncached input", mix.Fresh, dark ? "#79AAFF" : "#386FE0"),
            ("Cached input", mix.Cached, dark ? "#42DCBD" : "#00866D"),
            ("Output", mix.Output, dark ? "#BC99FF" : "#8054C4"),
        };
        var total = Value(t);
        var entries = parts.Select(x => new LegendEntry(x.Item1,
            Show(x.Item2) + (total > 0 ? $"  ·  {x.Item2 / total:P1}" : ""),
            ThemeService.Brush((Color)ColorConverter.ConvertFromString(x.Item3)))).ToList();
        MixTitle.Text = IsCost ? "Estimated cost by type" : "Processed tokens";
        InPlace.SetItems(MixParts, entries);
        Mix.SetParts(parts.Select((x, i) => (x.Item2, entries[i].Swatch)).ToList(),
            MixTitle.Text + ". " + string.Join(", ", entries.Select(x => x.Label + " " + x.Value)));
        var baseline = t.Cost.WithoutCacheHits;
        var ratio = IsCost ? (baseline > 0 ? t.Cost.CacheSavings / baseline : (double?)null) : t.HitRate;
        CenterValue.Text = ratio is { } r ? $"{r:P0}" : "–";
        CenterLabel.Text = IsCost ? "saved" : "hit rate";
        Baseline.Text = IsCost ? $"{Fmt.Money(baseline)} without cache hits" : $"{Fmt.Tokens(t.Uncached)} uncached tokens";
        MixNote.Text = IsCost
            ? $"{Fmt.Money(t.Cost.CacheSavings)} saved by cache reads at API prices. Uncached input includes writes."
            : "Uncached includes new input, cache writes and output. Hit rate is the cached share of all input.";
    }

    private void DrawChart(TokenReport rep)
    {
        var p = ThemeService.Current;
        var hourly = _bucket < TimeSpan.FromDays(1);
        ChartTitle.Text = (hourly ? "Hourly " : "Daily ") + (IsCost ? "cost" : "processed tokens");
        var xs = rep.Buckets.Select(b => b.StartUtc.LocalDateTime.ToOADate()).ToArray();
        var m = new ChartModel
        {
            XKind = hourly ? XAxisKind.Hours : XAxisKind.Days,
            XMin = xs.Length > 0 ? xs[0] : 0, XMax = xs.Length > 1 ? xs[^1] : 1,
            FormatY = v => IsCost ? (v == 0 ? "$0" : $"${v:0.##}") : Fmt.Tokens(v),
            FormatValue = v => IsCost ? Fmt.Money(v) : Fmt.Tokens(v),
            EmptyText = "No Claude Code, Codex, Copilot or Antigravity activity in this range.",
        };
        foreach (var provider in rep.ByProvider.OrderByDescending(g => Value(g.Totals)).Select(g => g.Key))
        {
            m.Series.Add(new ChartSeries
            {
                Name = ProviderFactory.DisplayName(provider), Color = p.ForProviderChart(provider), Kind = SeriesKind.Area, Smooth = true, Thickness = 2.25,
                Dashed = !Palette.HasChartColour(provider), // grey: dashed to stand apart from the $0 line too
                X = xs, Y = rep.Buckets.Select(b => b.ByProvider.TryGetValue(provider, out var v) ? Value(v) : 0).ToArray(),
            });
        }
        Chart.Model = m;
    }

    /// <summary>
    /// " · Tool" when another tool used the same model, else empty. Tools write versions with dots or dashes
    /// ("claude-opus-5.5", "claude-opus-5-5"), so those count as the same.
    /// </summary>
    private static string ToolSuffix(TokenReport rep, GroupTotals m) =>
        rep.ByModel.Count(x => string.Equals(x.Key.Replace('.', '-'), m.Key.Replace('.', '-'), StringComparison.OrdinalIgnoreCase)) > 1
            ? $" · {ProviderFactory.DisplayName(m.ProviderId)}"
            : "";

    private void FillRows()
    {
        if (_report is not { } rep) return;
        var p = ThemeService.Current;
        var total = Math.Max(1e-9, Value(rep.Totals));
        var byModel = ByModel.IsChecked == true;
        NameHeader.Text = byModel ? "Model" : "Day";

        IEnumerable<(string name, string tool, string provider, TokenTotals t)> source = byModel
            ? rep.ByModel.OrderByDescending(m => Value(m.Totals)).ThenByDescending(m => m.Totals.Total)
                .Select(m => (m.Key, ToolSuffix(rep, m), m.ProviderId, m.Totals))
            : rep.Buckets.GroupBy(b => b.StartUtc.LocalDateTime.Date)
                .Select(d => (d.Key.ToString("ddd d MMM"), "", "", d.SelectMany(b => b.ByProvider.Values)
                    .Aggregate(TokenTotals.Zero, (a, b) => new TokenTotals(a.Input + b.Input, a.CacheRead + b.CacheRead, a.CacheWrite + b.CacheWrite, a.Output + b.Output, a.Cost + b.Cost))))
                .Where(x => x.Item4.Total > 0)
                .Reverse();

        InPlace.SetItems(Rows, source.Select((x, i) =>
        {
            var color = x.provider.Length > 0 ? p.ForProviderChart(x.provider) : p.Series[0];
            var share = Value(x.t) / total;
            var priced = x.t.Cost.Priced || x.t.Cost.Total > 0;
            return new Row(i + 1, x.name, x.tool, priced ? Fmt.Money(x.t.Cost.Total) : "–", $"{share:P1}", Fmt.Tokens(x.t.Total),
                ThemeService.Brush(color), x.provider.Length > 0 ? Visibility.Visible : Visibility.Collapsed,
                ThemeService.Brush(color, 200), share);
        }).ToList());
    }
}
