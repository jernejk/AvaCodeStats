using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Core.News;
using AvaCodeStats.Core.Providers.GitHubCopilot;
using AvaCodeStats.Theming;

namespace AvaCodeStats.Views;

/// <summary>
/// Burn of every quota in the profile, of one subscription's quotas (both in shares of each quota, over a
/// chosen range), or of one quota in detail (its current period). As the Pace page it shows the same scopes as
/// how far each quota is ahead of (+) or behind (−) an even pace over time.
/// </summary>
public partial class BurnPage : UserControl, IPage
{
    private const string AllScope = "all";
    private const string QuotaPrefix = "quota:";

    private readonly AppHost _host;
    private readonly bool _pace;
    /// <summary>"all", "sub:provider:account" or "quota:provider:account:metric".</summary>
    private string _scope = AllScope;
    /// <summary>What Back shows: the scope with several quotas seen last, and how far down it was.</summary>
    private string _overview = AllScope;
    private double _overviewOffset;
    /// <summary>Where Back goes instead when the quota was opened from another page.</summary>
    private Action? _return;
    /// <summary>A quota without a star that Starred shows until something else is picked: it was opened, or lost its star here.</summary>
    private SubscriptionKey? _kept;
    private string _range = "30d";
    private UsageSnapshot? _quota;
    private bool _filling;
    private int _version;
    /// <summary>The overview being filled in, which reads the history in the background.</summary>
    private Task _drawing = Task.CompletedTask;
    private (string Range, string Scope, long Minute, TimeZoneInfo Zone, DateTimeOffset? Collected, Palette Palette, string Profile,
        bool Weekly, string Keys, PaceThresholds Thresholds)? _overviewKey;
    private sealed record History(DateTimeOffset? Collected, DateTimeOffset From, DateTimeOffset Through,
        SubscriptionKey[] Keys, Task<List<IReadOnlyList<UsageSnapshot>>> Rows);
    private History? _historyRows;
    private (UsageSnapshot Snapshot, Task<IReadOnlyList<UsageSnapshot>> Samples)? _detail;
    private (UsageSnapshot Snapshot, Task<IReadOnlyList<PeriodSummary>> Periods)? _periods;
    internal bool IsFiltered => _scope != AllScope;
    internal Task Drawing => _drawing;

    internal BurnPage(AppHost host, bool pace = false)
    {
        _host = host;
        _pace = pace;
        InitializeComponent();
        Range30.IsChecked = true;
        Unloaded += (_, _) => _kept = null;
    }

    public string Title => _pace ? "Pace" : "Burn";

    internal void ShowAll()
    {
        _scope = _overview = AllScope;
        _return = null;
        _kept = null;
        _overviewOffset = 0;
        Scroller.ScrollToTop();
    }

    /// <summary>
    /// Picks the quota that the next refresh shows, from the top of the page. <paramref name="cameFrom"/> takes Back to
    /// the page it was opened from; without it, Back goes to this page's overview.
    /// </summary>
    internal void Select(SubscriptionKey key, Action? cameFrom = null)
    {
        if (IsGroup(_scope)) _overviewOffset = Scroller.VerticalOffset;
        _return = cameFrom;
        _scope = QuotaScope(key);
        _kept = key;
        Scroller.ScrollToTop();
        if (_host.Settings.HideShortWindows
            && _host.Collector.Latest.TryGetValue(key, out var snap)
            && !IsLongWindow(snap))
        {
            _host.Settings.HideShortWindows = false;
            _host.SaveSettings();
        }
    }

    /// <summary>A weekly or longer quota: the ones Weekly+ keeps.</summary>
    internal static bool IsLongWindow(UsageSnapshot s) => s.PeriodEndUtc - s.PeriodStartUtc >= TimeSpan.FromDays(6);

    private IReadOnlyList<LimitItem> FilteredItems(out int totalCount)
    {
        var profile = _host.Settings.ActiveProfile;
        if (profile != Profiles.Starred || _kept is not { } q || QuotaScope(q) != _scope) _kept = null;
        var all = LimitItem.For(_host, profile, _kept is { } kept ? [kept] : null);
        totalCount = all.Count;
        return _host.Settings.HideShortWindows ? all.Where(i => IsLongWindow(i.Snapshot)).ToList() : all;
    }

    /// <summary>Shows a scope by id: "all", "sub:provider:account" or "quota:provider:account:metric".</summary>
    internal void ShowScope(string id)
    {
        _scope = id;
        Refresh();
    }

    /// <summary>Picks a range: "24h", "7d", "30d" or "90d".</summary>
    internal void SetRange(string range)
    {
        foreach (var r in ((Panel)RangeHost.Child).Children.OfType<RadioButton>())
            if ((string)r.Tag == range) r.IsChecked = true;
    }

    private static string QuotaScope(SubscriptionKey key) => QuotaPrefix + key;
    private static bool IsGroup(string scope) => !scope.StartsWith(QuotaPrefix);

    private sealed record Scope(string Id, string Label, bool IsGroup, int Level) : IKeyedRow
    {
        public object RowKey => Id;
        public FontWeight Weight => IsGroup ? FontWeights.SemiBold : FontWeights.Normal;
        public Thickness Indent => new(Level * 18, 0, 0, 0);
        public override string ToString() => Label;
    }

    private string QuotaLabel(LimitItem i) =>
        $"{i.Provider} · {i.Title}" + (i.Snapshot.AccountId == "default" ? "" : $"  ({Privacy.Account(_host.Settings, i.Snapshot.ProviderId, i.Snapshot.AccountId)})");

    private sealed record Kpi(string Label, string Value, string Note, Brush Brush);

    public void Refresh()
    {
        var s = _host.Settings;
        var items = FilteredItems(out var totalCount);
        var groups = LimitGroup.From(items, s, false, null);

        // All quotas, then each subscription with its quotas under it (a single-quota subscription is just the quota).
        var scopes = new List<Scope>();
        if (items.Count > 0) scopes.Add(new(AllScope, $"All quotas ({items.Count})", true, 0));
        foreach (var g in groups)
        {
            if (g.Items.Count > 1)
            {
                scopes.Add(new($"sub:{g.Key}", $"{g.Name} · all {g.Items.Count}", true, 0));
                scopes.AddRange(g.Items.Select(i => new Scope(QuotaScope(i.Key), QuotaLabel(i), false, 1)));
            }
            else
            {
                scopes.Add(new(QuotaScope(g.Items[0].Key), QuotaLabel(g.Items[0]), false, 0));
            }
        }

        _filling = true;
        (s.HideShortWindows ? WindowWeekly : WindowAll).IsChecked = true;
        InPlace.SetItems(Picker, scopes);
        Picker.Visibility = scopes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var index = scopes.FindIndex(x => x.Id == _scope);
        if (index < 0) _return = null; // the quota that was opened isn't in this profile, so Back doesn't lead to it
        Picker.SelectedIndex = scopes.Count == 0 ? -1 : Math.Max(0, index);
        _filling = false;

        if (Picker.SelectedItem is Scope scope) Show(scope.Id, items);
        else
        {
            _version++;
            _overviewKey = null;
            HistoryStatus.Text = "";
            InPlace.SetItems(Forecasts, Array.Empty<ForecastRow>());
            Back.Visibility = Star.Visibility = Body.Visibility = Overview.Visibility = RangeHost.Visibility = Visibility.Collapsed;
            WindowFilterHost.Visibility = totalCount > 0 ? Visibility.Visible : Visibility.Collapsed;
            Empty.Visibility = Visibility.Visible;
            Empty.Text = totalCount > 0 && s.HideShortWindows
                ? $"No weekly or monthly quotas{Profiles.In(s.ActiveProfile)}. Switch from Weekly+ to All to see shorter windows."
                : _host.NothingStarred(s.ActiveProfile) ?? _host.NothingYet("quotas", s.ActiveProfile);
            Plan.Text = "";
        }
    }

    private void Show(string scope, IReadOnlyList<LimitItem> items)
    {
        _scope = scope;
        if (IsGroup(scope)) _overview = scope;
        Back.Visibility = !IsGroup(scope) ? Visibility.Visible : Visibility.Collapsed;
        var now = DateTimeOffset.UtcNow;
        var selected = items.Where(i => scope == AllScope || $"sub:{i.Snapshot.ProviderId}:{i.Snapshot.AccountId}" == scope || QuotaScope(i.Key) == scope).ToList();
        if (!_pace) InPlace.SetItems(Forecasts, selected.Select(i => ForecastRow.For(_host, i, now)).OfType<ForecastRow>().ToList());
        var one = items.FirstOrDefault(i => QuotaScope(i.Key) == scope);
        Star.DataContext = one;
        Star.Visibility = one is not null ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = Visibility.Collapsed;
        if (!_pace && one is not null)
        {
            _version++; // drop an overview still loading
            _overviewKey = null;
            _quota = one.Snapshot;
            Overview.Visibility = RangeHost.Visibility = WindowFilterHost.Visibility = Visibility.Collapsed;
            Plan.Visibility = Visibility.Visible;
            _drawing = DrawDetailAsync(one.Snapshot);
            return;
        }

        _quota = null;
        if (selected.Count == 0) selected = items.ToList();
        Body.Visibility = Plan.Visibility = Visibility.Collapsed;
        RangeHost.Visibility = WindowFilterHost.Visibility = Visibility.Visible;
        var settings = _host.Settings;
        var key = (_range, scope, now.UtcTicks / TimeSpan.TicksPerMinute, TimeZoneInfo.Local, _host.Collector.LastCollectedUtc,
            ThemeService.Current, settings.ActiveProfile, settings.HideShortWindows,
            System.Text.Json.JsonSerializer.Serialize(selected.Select(i => i.Key)), settings.Thresholds);
        if (_overviewKey == key) return;
        _overviewKey = key;
        _drawing = DrawOverviewAsync(selected, single: scope != AllScope);
    }

    private void OnPick(object sender, SelectionChangedEventArgs e)
    {
        if (_filling || Picker.SelectedItem is not Scope scope) return;
        _return = null;
        _overviewOffset = 0;
        ShowScope(scope.Id);
    }

    private void OnStar(object sender, RoutedEventArgs e)
    {
        if (Star.DataContext is not LimitItem item || Star.IsChecked == item.Starred) return; // only filled in
        _kept = item.Key;
        _host.Settings.Star(item.Key, !item.Starred);
        _host.SaveSettings();
    }

    private void OnBack(object sender, RoutedEventArgs e) => GoBack();

    internal bool CanGoBack => Back.IsVisible;

    /// <summary>From one quota to where it was opened: the overview as it was, with the keyboard on the quota's row, or another page.</summary>
    internal async void GoBack()
    {
        var quota = _scope[QuotaPrefix.Length..];
        _scope = _overview;
        if (_return is { } cameFrom)
        {
            _return = null;
            cameFrom();
            return;
        }
        Refresh();
        Restore(); // at once on Burn, whose table is still there; Pace fills its table in again first
        UpdateLayout();
        var restored = Place();
        await _drawing;
        if (IsGroup(_scope) && Place() == restored) Restore(); // else the user has moved on

        (IInputElement?, double) Place() => (Keyboard.FocusedElement, Scroller.VerticalOffset);

        void Restore()
        {
            UpdateLayout();
            Scroller.ScrollToVerticalOffset(_overviewOffset);
            if (!OvRows.FocusRow(quota)) Picker.Focus();
        }
    }

    private void OnWindowFilter(object sender, RoutedEventArgs e)
    {
        if (_filling || sender is not RadioButton { Tag: string tag }) return;
        var hideShort = tag == "weekly";
        if (_host.Settings.HideShortWindows == hideShort) return;
        _host.Settings.HideShortWindows = hideShort;
        _host.SaveSettings();
    }

    private void OnRange(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string r }) return;
        _range = r;
        if (IsLoaded && _quota is null) Refresh();
    }

    private void OnTab(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && _quota is { } q) _drawing = DrawDetailAsync(q);
    }

    private void OnRowClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: QuotaRow row }) return;
        Select(row.Key);
        Refresh();
        Back.Focus();
    }

    // ---------- several quotas ----------

    private sealed record GroupRow(string Name, string Count, string Value, string Detail, Brush Dot, Brush DetailBrush)
    {
        /// <summary>The name shortens to leave room for the count.</summary>
        public double NameWidth => Count.Length > 0 ? 158 : 214;
    }

    /// <summary>A quota in the table. Diverging (Pace): the bar shows <paramref name="Value"/> from -1 to +1 around a centre line.</summary>
    private sealed record QuotaRow(int Rank, string Name, string Sub, Brush Dot, string Left, string PaceGlyph, string Pace, Brush PaceBrush,
        string Burned, string Resets, string ResetTip, Brush Bar, double Value, bool Diverging, SubscriptionKey Key, string Description) : IKeyedRow
    {
        public object RowKey => Key;
        private static GridLength Star(double v) => new(Math.Max(0.0001, v), GridUnitType.Star);
        public GridLength UsedLength => Star(Math.Max(0.002, Value));
        public GridLength RestLength => Star(1 - Value);
        public GridLength UnderRest => Star(1 - Math.Clamp(-Value, 0, 1));
        public GridLength Under => Star(Math.Clamp(-Value, 0, 1));
        public GridLength Over => Star(Math.Clamp(Value, 0, 1));
        public GridLength OverRest => Star(1 - Math.Clamp(Value, 0, 1));
        public Visibility UsedBar => Diverging ? Visibility.Collapsed : Visibility.Visible;
        public Visibility PaceBar => Diverging ? Visibility.Visible : Visibility.Collapsed;
        public string Tip => Diverging ? "Show only this quota" : "Open this quota's burn";
    }

    private static (DateTimeOffset from, DateTimeOffset to, bool hourly, string label) Window(string range)
    {
        var now = DateTimeOffset.Now;
        if (range == "24h") return (now.AddHours(-24), now, true, "24 hours");
        var days = range switch { "7d" => 7, "90d" => 90, _ => 30 };
        return (new DateTimeOffset(now.Date.AddDays(-(days - 1))), now, false, $"{days} days");
    }

    private static bool IsOver(PaceStatus s) => s is PaceStatus.SlightlyOver or PaceStatus.FarOver or PaceStatus.Exhausted;

    private async Task DrawOverviewAsync(List<LimitItem> items, bool single)
    {
        var version = ++_version;
        HistoryStatus.Text = "Loading history…";
        try
        {
            await DrawOverviewCoreAsync(items, single, version);
            if (version != _version) return;
            HistoryStatus.Text = "History ready · " + Fmt.Count(items.Count, "quota");
            Overview.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            if (version == _version)
            {
                _overviewKey = null;
                HistoryStatus.Text = "History unavailable. Refresh to retry.";
            }
            CrashLog.Write(ex);
        }
    }

    private async Task DrawOverviewCoreAsync(List<LimitItem> items, bool single, int version)
    {
        var (from, to, hourly, rangeLabel) = Window(_range);
        var store = _host.Collector.Store;
        // Minute ticks, news updates and theme changes reuse the same readings until collection.
        var keys = items.Select(i => i.Key).ToArray();
        var collected = _host.Collector.LastCollectedUtc;
        if (_historyRows is not { } history || history.Collected != collected || history.Rows.IsFaulted
            || history.From != from || history.Through > to || !keys.SequenceEqual(history.Keys))
        {
            if (_historyRows == null || !keys.SequenceEqual(_historyRows.Keys)) Overview.Visibility = Visibility.Collapsed;
            _historyRows = new History(collected, from, to, keys,
                Task.Run(() => keys.Select(key => store.GetSamples(key, from.AddHours(-2), to.AddMinutes(1))).ToList()));
        }
        var samples = await _historyRows.Rows;
        if (version != _version) return;

        var p = ThemeService.Current;
        var s = _host.Settings;
        var text = (Brush)FindResource("TextFillColorPrimaryBrush");
        // Pace: share used minus share of the period gone, now and over the range. A quota whose period ended
        // without a newer reading has reset; where it stands in the new period is unknown until the next reading.
        var nowUtc = DateTimeOffset.UtcNow;
        bool Ended(int i) => items[i].HasReset;
        double Ahead(int i) => Ended(i) ? 0 : Math.Clamp(items[i].Snapshot.UsedFraction, 0, 1) - items[i].Pace.ElapsedFraction;
        string AheadText(int i) => Ended(i) ? "reset" : Fmt.Signed(Ahead(i));
        List<IReadOnlyList<(DateTimeOffset At, double Delta)>> paceLines = _pace
            ? Enumerable.Range(0, items.Count).Select(i => UsageAnalytics.PaceOverTime(samples[i], items[i].Snapshot, nowUtc)).ToList()
            : [];
        var order = (_pace
            ? Enumerable.Range(0, items.Count).OrderBy(Ended).ThenByDescending(Ahead)
            : Enumerable.Range(0, items.Count).OrderByDescending(i => AlertRules.Severity(items[i].Status)).ThenByDescending(i => items[i].Snapshot.UsedFraction)).ToList();
        var color = order.Select((item, n) => (item, c: p.Series[n % p.Series.Length])).ToDictionary(x => x.item, x => x.c);
        double Burned(int i) => UsageAnalytics.BurnedFraction(
            samples[i].Append(items[i].Snapshot).Where(x => x.TimestampUtc <= to.AddMinutes(1)).DistinctBy(x => x.TimestampUtc), from, to.AddMinutes(1));
        var burned = Enumerable.Range(0, items.Count).Select(Burned).ToList();
        string Name(LimitItem i) => single ? i.Title : $"{i.Provider} · {i.Title}" + Privacy.Suffix(s, i.Snapshot.ProviderId, i.Snapshot.AccountId, " (") + (i.Snapshot.AccountId == "default" ? "" : ")");

        // Hero: how many are over pace.
        var over = items.Count(i => IsOver(i.Status));
        var worst = LimitGroup.Worst(items);
        OvHero.Text = over == 0 ? "On pace" : $"{over} over pace";
        OvHero.Foreground = worst.StatusBrush;
        var groups = LimitGroup.From(order.Select(i => items[i]), s, false, null);
        OvSub.Text = Fmt.Count(items.Count, "quota") + (single ? $" · {groups[0].Meta}".TrimEnd(' ', '·') : $" · {Fmt.Count(groups.Count, "subscription")}");

        InPlace.SetItems(OvGroups, groups.Select(g =>
        {
            // Pace: the quota furthest ahead of pace; Burn: the most pressing one. The dot has the colour of its line in the chart.
            var w = _pace ? g.Items.MaxBy(x => Ended(Index(x)) ? double.MinValue : Ahead(Index(x)))! : LimitGroup.Worst(g.Items);
            return new GroupRow(g.Name, g.Items.Count > 1 ? Fmt.Count(g.Items.Count, "quota") : "",
                _pace ? AheadText(Index(w)) : $"{w.LeftPercent} left",
                (g.Items.Count > 1 ? $"{w.Title} · " : "") + w.PaceText, ThemeService.Brush(color[Index(w)]), w.StatusBrush);
        }).ToList());
        int Index(LimitItem x) => items.IndexOf(x);

        // Chart: each quota's share used over time (a sawtooth across resets). Starts at the first reading when the
        // history is shorter than the range; with many quotas the coloured dots beside it and in the table are the legend.
        var series = order.Select(i => (i, points: _pace
                ? paceLines[i].Where(x => x.At >= from).Select(x => (x.At, Value: x.Delta)).ToList()
                : UsageAnalytics.UsedOverTime(samples[i].Where(x => x.TimestampUtc >= from),
                    items[i].Snapshot.TimestampUtc >= from ? items[i].Snapshot : null).Select(x => (x.At, Value: x.Fraction)).ToList()))
            .Where(x => x.points.Count > 0).ToList();
        var firstReading = series.Select(x => x.points[0].At).DefaultIfEmpty(from).Min();
        var start = firstReading > from ? firstReading : from;
        var chartTitle = _pace ? "Over or under pace" : "Used over time";
        OvChartTitle.Text = start > from ? $"{chartTitle} · history from {start.ToLocalTime():ddd d MMM}" : chartTitle;
        var m = new ChartModel
        {
            XKind = hourly || to - start < TimeSpan.FromDays(2) ? XAxisKind.Hours : XAxisKind.Days,
            XMin = start.LocalDateTime.ToOADate(), XMax = to.LocalDateTime.ToOADate(),
            // The whole quota (or +100% over pace) is the top, in quarters. A reading past it (Copilot overage) is
            // drawn on the top edge; the tooltip still shows its value.
            YMin = _pace ? -100 : null, YMax = 100, YSteps = 4,
            FormatY = _pace ? v => Fmt.Signed(v / 100) : v => $"{v:0}%",
            FormatValue = _pace ? v => v >= 0 ? $"{v:0.#}% over pace" : $"{-v:0.#}% under pace" : v => $"{v:0.#}% used",
            EmptyText = "No readings in this range yet.",
        };
        if (_pace)
        {
            // Over pace is tinted amber, deepening to red towards +100%, and under pace green, after the status
            // colours the page's text uses. Faint, so the lines and the even-pace label stay readable.
            var tints = p.PaceTints;
            m.Bands.Add(new ChartBand(0, 100, tints.Over, tints.FarOver));
            m.Bands.Add(new ChartBand(0, -100, tints.Under, tints.FarUnder));
        }
        foreach (var (i, points) in series)
        {
            // Over days, a 5-hour window swings between 0 and −100% every few hours: draw those lighter so the
            // longer quotas' trend stays readable (the 24-hour view shows them in full).
            var faint = _pace && !hourly && items[i].Snapshot.PeriodEndUtc - items[i].Snapshot.PeriodStartUtc < TimeSpan.FromDays(1.5);
            m.Series.Add(new ChartSeries
            {
                Name = Name(items[i]), InLegend = series.Count <= 4,
                Color = faint ? Color.FromArgb(110, color[i].R, color[i].G, color[i].B) : color[i], Thickness = faint ? 1.25 : 2,
                X = points.Select(x => x.At.LocalDateTime.ToOADate()).ToArray(),
                Y = points.Select(x => x.Value * 100).ToArray(),
            });
        }
        m.Lines.Add(_pace ? new ReferenceLine(0, "Even pace", p.TextSecondary) : new ReferenceLine(100, "Whole quota", p.Bad));
        OvChart.Model = m;

        // At a glance.
        string Short(LimitItem i) => (single ? i.Title : $"{i.Provider} · {i.Title}").Replace('-', '\u2011'); // "5-hour" stays on one line
        var projections = items.Select(i => (Item: i, Pace: Projection(i.Snapshot, i.Pace, nowUtc))).ToList();
        var runningOut = projections.Where(i => i.Pace?.ProjectedExhaustionUtc != null)
            .OrderBy(i => i.Pace!.ProjectedExhaustionUtc).ToList();
        var waiting = projections.Count(i => i.Pace == null);
        var lowest = items.MinBy(i => i.LeftFraction)!;
        var soonest = items.OrderBy(i => i.HasReset).ThenBy(i => i.Snapshot.PeriodEndUtc).First();
        var most = Enumerable.Range(0, items.Count).MaxBy(i => burned[i]);
        List<double?> average = _pace ? Enumerable.Range(0, items.Count).Select(i => UsageAnalytics.TimeAverage(paceLines[i], from, to)).ToList() : [];
        if (_pace)
        {
            var current = order.Where(i => !Ended(i)).DefaultIfEmpty(order[0]).ToList();
            var ahead = current[0];
            var behind = current[^1];
            var known = average.Where(a => a is not null).Select(a => a!.Value).ToList();
            InPlace.SetItems(OvKpis, new[]
            {
                new Kpi("Over pace", $"{over}", $"of {Fmt.Count(items.Count, "quota")}", over > 0 ? worst.StatusBrush : ThemeService.Brush(p.Good)),
                new Kpi("Furthest over", AheadText(ahead), Short(items[ahead]), items[ahead].StatusBrush),
                new Kpi("Furthest under", AheadText(behind), Short(items[behind]), items[behind].StatusBrush),
                new Kpi("Average now", Fmt.Signed(current.Average(Ahead)), "share used minus time gone", text),
                new Kpi($"Average, {rangeLabel}", known.Count > 0 ? Fmt.Signed(known.Average()) : "–", "over time, these quotas", text),
            });
        }
        else InPlace.SetItems(OvKpis, new[]
        {
            new Kpi("Over pace", $"{over}", $"of {Fmt.Count(items.Count, "quota")}", over > 0 ? worst.StatusBrush : ThemeService.Brush(p.Good)),
            new Kpi("Run out before reset", $"{runningOut.Count}",
                runningOut.Count > 0 ? $"{Short(runningOut[0].Item)} · {runningOut[0].Pace!.ProjectedExhaustionUtc!.Value.ToLocalTime():ddd d MMM HH:mm}"
                    : waiting > 0 ? $"{waiting} awaiting measured usage" : "none at the current pace",
                runningOut.Count > 0 ? (Brush)FindResource("StatusBadBrush") : text),
            new Kpi("Lowest left", lowest.LeftPercent, Short(lowest), lowest.StatusBrush),
            soonest.HasReset ? new Kpi("Soonest reset", "–", "all have reset; waiting for new readings", text)
                : new Kpi("Soonest reset", Fmt.Countdown(soonest.Snapshot.PeriodEndUtc - nowUtc), Short(soonest), text),
            new Kpi($"Most burned, {rangeLabel}", $"{burned[most] * 100:0.#}%", Short(items[most]), text),
        });

        // Every quota, most pressing first.
        LeftHeader.Text = _pace ? "Now" : "Left";
        BurnedHeader.Text = _pace ? $"Average, {rangeLabel}" : $"Burned, {rangeLabel}";
        InPlace.SetItems(OvRows, order.Select((i, n) =>
        {
            var it = items[i];
            return new QuotaRow(n + 1, it.Title, single ? "" : groups.First(g => g.Items.Contains(it)).Name, ThemeService.Brush(color[i]),
                _pace ? AheadText(i) : it.LeftPercent,
                _pace && Ended(i) ? Glyphs.Info : it.StatusGlyph, _pace && Ended(i) ? "Waiting for a reading" : it.PaceText,
                _pace && Ended(i) ? (Brush)FindResource("TextFillColorSecondaryBrush") : it.StatusBrush,
                _pace ? (average[i] is { } a ? Fmt.Signed(a) : "–") : $"{burned[i] * 100:0.#}%",
                Ended(i) ? "Has reset" : Fmt.Countdown(it.Snapshot.PeriodEndUtc - nowUtc), it.ResetTooltip,
                _pace ? it.StatusBrush : ThemeService.Brush(color[i], 200),
                _pace ? Ahead(i) : Math.Clamp(it.Snapshot.UsedFraction, 0, 1), _pace, it.Key, it.Description);
        }).ToList());
    }

    // ---------- one quota ----------

    private static bool IsPercent(UsageSnapshot s) => s.Entitlement == 100 && s.ProviderId != CopilotQuotaParser.ProviderId;
    private static string Amount(UsageSnapshot s, double v) => IsPercent(s) ? $"{v:0.#}%" : $"{v:N0}";

    // A tick changes the budget left, but cannot slow the rate measured at the last observation.
    private PaceInfo? Projection(UsageSnapshot snap, PaceInfo pace, DateTimeOffset now)
    {
        if (snap.ProviderId != "codex") return pace;
        if (!_host.Confirmed(snap).Contains(snap) || ResetScenario.Observed(snap, now) == null) return null;
        var measured = PaceCalculator.Calculate(snap, snap.TimestampUtc, _host.Settings.Thresholds);
        return pace with { ProjectedUsedAtReset = measured.ProjectedUsedAtReset, ProjectedExhaustionUtc = measured.ProjectedExhaustionUtc };
    }

    private async Task DrawDetailAsync(UsageSnapshot snap)
    {
        var version = ++_version;
        try
        {
            var store = _host.Collector.Store;
            if (_detail?.Snapshot != snap)
                _detail = (snap, Task.Run(() => store.GetSamples(snap.Key, snap.PeriodStartUtc, snap.PeriodEndUtc)));
            var history = TabHistory.IsChecked == true;
            if (history && _periods?.Snapshot != snap)
                _periods = (snap, Task.Run(() => store.GetPeriodSummaries(snap.Key)));
            if (!_detail.Value.Samples.IsCompleted || (history && !_periods!.Value.Periods.IsCompleted))
            {
                HistoryStatus.Text = "Loading history…";
                Body.Visibility = Visibility.Collapsed;
            }
            var samples = await _detail.Value.Samples;
            if (version != _version) return;
            var periods = history ? await _periods!.Value.Periods : null;
            if (version != _version) return;
            Draw(snap, samples, periods);
            HistoryStatus.Text = "History ready · " + Fmt.Count(samples.Count, "reading");
        }
        catch (Exception ex)
        {
            if (version != _version) return;
            _detail = null;
            _periods = null;
            HistoryStatus.Text = "History unavailable. Refresh to retry.";
            CrashLog.Write(ex);
        }
    }

    private void Draw(UsageSnapshot snap, IReadOnlyList<UsageSnapshot> samples, IReadOnlyList<PeriodSummary>? periods)
    {
        Body.Visibility = Visibility.Visible;
        Empty.Visibility = Visibility.Collapsed;

        var p = ThemeService.Current;
        var now = DateTimeOffset.UtcNow;
        var pace = PaceCalculator.Calculate(snap, now, _host.Settings.Thresholds);
        var projection = Projection(snap, pace, now);
        var project = projection != null;
        pace = projection ?? pace;
        var last24 = UsageAnalytics.BurnedWithin(samples, snap, TimeSpan.FromHours(24));
        var status = ThemeService.Brush(p.ForStatus(pace.Status));
        var text = (Brush)FindResource("TextFillColorPrimaryBrush");
        var item = new LimitItem(snap, pace, now);

        Ring.Used = snap.UsedFraction;
        Ring.Pace = pace.PaceFraction;
        Ring.Status = pace.Status;
        RingValue.Text = $"{snap.UsedFraction * 100:0}%";
        RingCaption.Text = $"used · pace {pace.PaceFraction * 100:0}%";

        HeadlineGlyph.Text = item.StatusGlyph;
        HeadlineGlyph.Foreground = status;
        Headline.Text = PaceCalculator.Describe(pace);
        Headline.Foreground = status;
        var start = snap.PeriodStartUtc.ToLocalTime();
        var end = snap.PeriodEndUtc.ToLocalTime();
        Period.Text = $"Period {start:ddd d MMM HH:mm} – {end:ddd d MMM HH:mm}";
        Plan.Text = string.Join("  ·  ", new[] { snap.AccountId == "default" ? null : Privacy.Account(_host.Settings, snap.ProviderId, snap.AccountId), Fmt.Plan(snap.PlanName) }.Where(x => !string.IsNullOrEmpty(x)));
        if (snap.ProviderId == "grok-bot") Period.Text += " · Weekly total. See Grok Bot usage for the source split.";

        var shortWindow = (snap.PeriodEndUtc - snap.PeriodStartUtc).TotalDays < 1.5;
        Brush? Warn(bool b) => b ? (Brush)FindResource("StatusWarnBrush") : null;
        InPlace.SetItems(Kpis, new[]
        {
            new Kpi("Used", Amount(snap, snap.Used), IsPercent(snap) ? "of the limit" : $"of {snap.Entitlement:N0}", text),
            new Kpi("Left", Amount(snap, snap.Remaining), $"{1 - snap.UsedFraction:P0} of the quota", text),
            new Kpi("Even pace now", Amount(snap, pace.ExpectedUsed), $"{pace.PaceFraction:P0} of the period gone", text),
            new Kpi("Versus pace", $"{(pace.Delta >= 0 ? "+" : "−")}{Amount(snap, Math.Abs(pace.Delta))}",
                shortWindow ? (pace.Delta >= 0 ? "over" : "in hand")
                : pace.DaysOverPace >= 0 ? $"{pace.DaysOverPace:0.0} days ahead of pace" : $"{-pace.DaysOverPace:0.0} days in hand", status),
            new Kpi("Budget per day", Amount(snap, pace.DailyBudgetLeft), $"even pace is {Amount(snap, pace.DailyAllowance)}",
                Warn(pace.DailyBudgetLeft < pace.DailyAllowance) ?? text),
            !project ? new Kpi("At reset", "–", "waiting for measured usage", text)
            : new Kpi("At reset", $"{pace.ProjectedUsedAtReset / snap.Entitlement:P0}",
                pace.ProjectedExhaustionUtc is { } ex ? $"runs out {ex.ToLocalTime():ddd d MMM HH:mm}" : "at the current average",
                pace.ProjectedExhaustionUtc is null ? text : (Brush)FindResource("StatusBadBrush")),
            new Kpi("Last 24 hours", last24 is { } b ? Amount(snap, b) : "–",
                last24 is { } b2 && pace.DailyAllowance > 0 ? $"{b2 / pace.DailyAllowance:P0} of a day's pace" : "collecting history…",
                Warn(last24 is { } b3 && b3 > pace.DailyBudgetLeft) ?? text),
            item.HasReset ? new Kpi("Has reset", $"{end:HH:mm}", $"{end:ddd d MMM}; waiting for a new reading", text)
                : new Kpi("Resets in", Fmt.Countdown(snap.PeriodEndUtc - now), $"{end:ddd d MMM HH:mm}", text),
        });

        Chart.Model = TabDaily.IsChecked == true ? DailyModel(snap, samples, pace)
            : periods != null ? HistoryModel(snap, periods)
            : PeriodModel(snap, samples, pace, now, project);
    }

    private static ChartModel PeriodModel(UsageSnapshot snap, IReadOnlyList<UsageSnapshot> samples, PaceInfo pace, DateTimeOffset now, bool project)
    {
        var p = ThemeService.Current;
        var start = snap.PeriodStartUtc.LocalDateTime.ToOADate();
        var end = snap.PeriodEndUtc.LocalDateTime.ToOADate();
        var nowX = now.LocalDateTime.ToOADate();
        var status = p.ForStatus(pace.Status);

        // Usage is 0 at the reset; then every reading; then now.
        var xs = new List<double> { start };
        var ys = new List<double> { 0 };
        foreach (var s in samples) { xs.Add(s.TimestampUtc.LocalDateTime.ToOADate()); ys.Add(s.Used); }
        xs.Add(nowX); ys.Add(snap.Used);

        var m = new ChartModel
        {
            XKind = XAxisKind.Days, XMin = start, XMax = end, NowX = nowX,
            // Room for the quota, the projection and every reading (one can be higher than now after a correction).
            YMax = Math.Max(Math.Max(snap.Entitlement, project ? pace.ProjectedUsedAtReset : 0), ys.Max()) * 1.05,
            FormatY = v => Amount(snap, v), FormatValue = v => Amount(snap, v),
        };
        m.Series.Add(new ChartSeries { Name = "Used", Color = status, X = xs.ToArray(), Y = ys.ToArray(), Kind = SeriesKind.Area, Thickness = 2.5 });
        m.Series.Add(new ChartSeries { Name = "Even pace", Color = p.TextSecondary, X = [start, end], Y = [0, snap.Entitlement], Dashed = true, Thickness = 1.5, Straight = true });
        if (project) m.Series.Add(new ChartSeries { Name = "Projection", Color = status, X = [nowX, end], Y = [snap.Used, pace.ProjectedUsedAtReset], Dashed = true, Thickness = 2, InTooltip = false });
        m.Lines.Add(new ReferenceLine(snap.Entitlement, $"Quota {Amount(snap, snap.Entitlement)}", p.Bad));
        return m;
    }

    private static ChartModel DailyModel(UsageSnapshot snap, IReadOnlyList<UsageSnapshot> samples, PaceInfo pace)
    {
        var p = ThemeService.Current;
        var days = UsageAnalytics.DailyBurns(samples.Append(snap).ToList(), snap.PeriodStartUtc, snap.PeriodEndUtc, TimeZoneInfo.Local);
        var first = snap.PeriodStartUtc.LocalDateTime.Date;
        var last = snap.PeriodEndUtc.LocalDateTime.Date;
        var m = new ChartModel
        {
            XKind = XAxisKind.Days, XMin = first.ToOADate(), XMax = last.AddDays(1).ToOADate(), BarWidth = 0.72,
            YMax = Math.Max(Math.Max(pace.DailyAllowance, pace.DailyBudgetLeft) * 1.3, days.Select(d => d.Burned).DefaultIfEmpty(0).Max() * 1.1),
            FormatY = v => Amount(snap, v), FormatValue = v => Amount(snap, v),
        };
        m.Series.Add(new ChartSeries
        {
            Name = "Burned", Color = p.Good, Kind = SeriesKind.Bars,
            X = days.Select(d => d.Day.ToDateTime(new TimeOnly(12, 0)).ToOADate()).ToArray(),
            Y = days.Select(d => d.Burned).ToArray(),
            BarColors = days.Select(d => d.Estimated ? Color.FromArgb(120, p.Neutral.R, p.Neutral.G, p.Neutral.B)
                : d.Burned > pace.DailyAllowance * 1.5 ? p.Bad : d.Burned > pace.DailyAllowance ? p.Warn : p.Good).ToArray(),
            InLegend = false,
        });
        m.LegendExtras.Add(("Under pace", p.Good, true));
        m.LegendExtras.Add(("Over pace", p.Warn, true));
        m.LegendExtras.Add(("Well over", p.Bad, true));
        if (days.Any(d => d.Estimated)) m.LegendExtras.Add(("Estimated (no readings)", Color.FromArgb(120, p.Neutral.R, p.Neutral.G, p.Neutral.B), true));
        m.Lines.Add(new ReferenceLine(pace.DailyAllowance, $"Even pace {Amount(snap, pace.DailyAllowance)}/day", p.TextSecondary));
        m.Lines.Add(new ReferenceLine(pace.DailyBudgetLeft, $"Budget left {Amount(snap, pace.DailyBudgetLeft)}/day", p.Series[0]));
        return m;
    }

    private static ChartModel HistoryModel(UsageSnapshot snap, IReadOnlyList<PeriodSummary> history)
    {
        var p = ThemeService.Current;
        var monthly = (snap.PeriodEndUtc - snap.PeriodStartUtc).TotalDays >= 27;
        var periods = history.TakeLast(12).ToList();
        var labels = periods.Select(x => x.PeriodStartUtc.ToLocalTime().ToString(monthly ? "MMM yyyy" : "d MMM")).ToArray();
        var m = new ChartModel
        {
            XKind = XAxisKind.Categories, Categories = labels, XMin = -0.6, XMax = Math.Max(periods.Count, 4) - 0.4,
            // Headroom for the labels above the bars, including a period that ended past its quota (Copilot overage).
            YMax = Math.Max(110, periods.Select(x => x.UsedFraction * 110).DefaultIfEmpty(0).Max()),
            BarWidth = 0.55, FormatY = v => $"{v:0}%", FormatValue = v => $"{v:0.#}% used",
            EmptyText = "History builds up as periods complete.",
        };
        m.Series.Add(new ChartSeries
        {
            Name = "Used at end of period", Color = p.Series[0], Kind = SeriesKind.Bars,
            X = periods.Select((_, i) => (double)i).ToArray(),
            Y = periods.Select(x => x.UsedFraction * 100).ToArray(),
            BarColors = periods.Select(x => UsageSnapshot.SamePeriod(x.PeriodStartUtc, snap.PeriodStartUtc) ? p.Series[0]
                : x.UsedFraction >= 1 ? p.Bad : x.UsedFraction >= 0.85 ? p.Warn : p.Good).ToArray(),
            BarLabels = periods.Select(x => IsPercent(snap) ? $"{x.UsedFraction * 100:0}%" : $"{x.Used:N0}").ToArray(),
            InLegend = false,
        });
        m.LegendExtras.Add(("This period", p.Series[0], true));
        m.LegendExtras.Add(("Earlier: under 85%", p.Good, true));
        m.LegendExtras.Add(("85% or more", p.Warn, true));
        m.LegendExtras.Add(("Used up", p.Bad, true));
        m.Lines.Add(new ReferenceLine(100, "Whole quota", p.Bad));
        return m;
    }
}
