using System.Windows;
using System.Windows.Controls;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.Tokens;
using AvaCodeStats.Theming;

namespace AvaCodeStats.Views;

public partial class WorkPanel : UserControl
{
    public WorkPanel()
    {
        InitializeComponent();
        Unloaded += (_, _) => ReleaseReport();
    }

    private void ReleaseReport()
    {
        _request?.Release();
        _request = null;
    }

    private MainWindow? _window;
    private ReportReader.Request? _request;
    internal Task Ready { get; private set; } = Task.CompletedTask;

    internal void Refresh(AppHost host, MainWindow window)
    {
        _window = window;
        Visibility = host.Settings.ActiveSources().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (Visibility != Visibility.Visible) { ReleaseReport(); return; }
        var next = host.Reports.Read(host.Settings, "30d", _request);
        if (next == _request && !next.Work.IsCompleted) return;
        _request = next;
        Ready = LoadAsync(host, next);
    }

    private async Task LoadAsync(AppHost host, ReportReader.Request request)
    {
        if (!request.Work.IsCompleted)
        {
            Data.Visibility = Visibility.Collapsed;
            Loading.Visibility = Visibility.Visible;
            Loading.Text = "Reading local activity…";
        }
        try
        {
            var result = await request.Work;
            if (_request == request) Show(host.Settings, result);
        }
        catch (Exception)
        {
            if (_request != request) return;
            Data.Visibility = Visibility.Collapsed;
            Loading.Visibility = Visibility.Visible;
            Loading.Text = "Local activity unavailable. Refresh to retry.";
        }
    }

    internal void Show(AppSettings settings, ReportReader.Result data)
    {
        var overview = _window != null;
        var report = data.Report;
        var leverage = Leverage.For(report, settings, data.Days);
        var sum = report.Totals.Cost.Total;
        Loading.Visibility = Visibility.Collapsed;
        Data.Visibility = Visibility.Visible;
        Work.Visibility = OpenCost.Visibility = overview ? Visibility.Visible : Visibility.Collapsed;
        Range.Text = $"Estimated API value · {(data.Days == 1 ? "24 hours" : $"{data.Days} days")}";
        if (overview)
        {
            InPlace.SetItems(Work, report.ByProvider.Select(g =>
            {
                var share = sum > 0 ? g.Totals.Cost.Total / sum : 0;
                return new
                {
                    Name = ProviderFactory.DisplayName(g.Key),
                    Ink = ThemeService.Brush(ThemeService.Current.ForProviderChart(g.Key)),
                    Length = new GridLength(share, GridUnitType.Star),
                    Rest = new GridLength(Math.Max(0, 1 - share), GridUnitType.Star),
                    Value = $"{Fmt.Tokens(g.Totals.Total)} tokens · {Fmt.Money(g.Totals.Cost.Total)} · {share:P0}"
                };
            }).ToList());
        }
        else Title.Text = "Subscription leverage";
        var prefix = overview ? "Subscription leverage  ·  " : "";
        Combined.Text = leverage.Multiple is { } x
            ? $"{prefix}{Factor(x)}  ·  {Fmt.Money(leverage.Value!.Value)} in usage / {Fmt.Money(leverage.Fees)} in fees"
            : prefix + (leverage.Plans.Count == 0 ? "Add monthly fees in Settings" : "No priced local activity");
        InPlace.SetItems(Plans, leverage.Plans.Select(p => new
        {
            Name = ProviderFactory.DisplayName(p.Provider) + Privacy.Suffix(settings, p.Provider, p.Account),
            Factor = p.Multiple is { } m ? Factor(m) : "—",
            Detail = (p.Value is { } v ? Fmt.Money(v) + (p.Unpriced ? " (partial)" : "") : p.Unpriced ? "Unpriced" : "No local logs")
                + "  /  " + Fmt.Money(p.Fee),
        }).ToList());
        Caveat.Text = (report.UnpricedModels.Count > 0 ? "Some models have no price. " : "")
            + "Priced usage on this PC divided by prorated USD fees. All selected paid plans count, even without logs. API value is an estimate.";
    }

    private static string Factor(double x) => x is > 0 and < .01 ? "<0.01×" : $"{x:0.##}×";
    private void OnCost(object sender, RoutedEventArgs e) => _window?.ShowCost();
}
