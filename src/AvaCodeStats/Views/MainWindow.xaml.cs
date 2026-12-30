using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Theming;
using AvaCodeStats.Tray;

namespace AvaCodeStats.Views;

/// <summary>A page hosted in the main window.</summary>
internal interface IPage
{
    string Title { get; }
    /// <summary>Whether the profile switch (Starred, Work, Personal, All) applies to this page.</summary>
    bool UsesProfile => true;
    void Refresh();
}

public partial class MainWindow : Window
{
    private readonly AppHost _host;
    private readonly UsageHistory _history;
    private readonly Dictionary<string, IPage> _pages = [];
    private IPage? _current;
    internal IPage? CurrentPage => _current;
    private bool _syncing;
    private bool _openingQuota;

    internal MainWindow(AppHost host)
    {
        _host = host;
        _history = new UsageHistory(host.Collector.Store);
        InitializeComponent();
        NavBurn.Click += (_, _) =>
        {
            if (_current is BurnPage { IsFiltered: true }) Navigate("burn");
        };
        FitToScreen(SystemParameters.WorkArea);
        SizeChanged += (_, _) => FitRail();
        SourceInitialized += (_, _) => ThemeService.ApplyTitleBar(this);
        _host.Changed += OnChanged;
        ThemeService.Changed += OnThemeChanged;
        Closed += (_, _) => { _host.Changed -= OnChanged; ThemeService.Changed -= OnThemeChanged; };
        SyncProfile();
        UpdateIcon();
    }

    /// <summary>
    /// Opens at the last size, or 1240×880, but never bigger than the work area (at 150% scaling a
    /// 1080p screen is only 1280×~800 DIPs).
    /// </summary>
    private void FitToScreen(Rect area)
    {
        var last = _host.Settings;
        var largest = new Size(area.Width * 0.95, area.Height * 0.95);
        MinWidth = Math.Min(MinWidth, largest.Width);
        MinHeight = Math.Min(MinHeight, largest.Height);
        Width = Math.Clamp(last.WindowWidth ?? 1240, MinWidth, largest.Width);
        Height = Math.Clamp(last.WindowHeight ?? 880, MinHeight, largest.Height);
        if (last.WindowMaximized) WindowState = WindowState.Maximized;

        var opened = (Size: new Size(Width, Height), last.WindowMaximized);
        Closing += (_, _) =>
        {
            var size = WindowState == WindowState.Normal ? new Size(Width, Height) : RestoreBounds.Size;
            var maximized = WindowState == WindowState.Maximized;
            // Saved only if it changed: the settings file may have been edited meanwhile.
            if (maximized == opened.WindowMaximized && Math.Abs(size.Width - opened.Size.Width) < 1 && Math.Abs(size.Height - opened.Size.Height) < 1) return;
            var s = _host.Settings;
            s.WindowWidth = Math.Round(size.Width);
            s.WindowHeight = Math.Round(size.Height);
            s.WindowMaximized = maximized;
            s.Save();
        };
    }

    /// <summary>A narrow window keeps its width for the page: the navigation rail shows only its icons, as in Windows' own apps.</summary>
    private void FitRail()
    {
        var narrow = ActualWidth < 1100;
        RailColumn.Width = new GridLength(narrow ? 68 : 210);
        AppName.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Keep the original shortcuts, including Ctrl+6 for Settings.</summary>
    private (string Page, RadioButton Button)[] Rail =>
        [("limits", NavLimits), ("burn", NavBurn), ("pace", NavPace), ("cost", NavCost), ("tokens", NavTokens),
            ("settings", NavSettings), ("resets", NavResets), ("news", NavNews)];

    internal void Navigate(string page)
    {
        var (name, button) = Rail.FirstOrDefault(r => r.Page == page, Rail[0]);
        if (button.IsChecked == true) Show(name); else button.IsChecked = true;
    }

    /// <summary>Opens one quota's burn. From the Limits page, Back returns to the quota's row there.</summary>
    internal void ShowBurn(SubscriptionKey key, bool fromLimits = false)
    {
        var burn = (BurnPage)Page("burn");
        burn.Select(key, fromLimits ? () => BackToLimits(key) : _current is ResetsPage ? () => Navigate("resets") : null);
        _openingQuota = true;
        try { Navigate("burn"); }
        finally { _openingQuota = false; }
        UpdateLayout(); // puts the page in the window: only there can its controls have the keyboard
        burn.Back.Focus();
    }

    private void BackToLimits(SubscriptionKey key)
    {
        Navigate("limits");
        UpdateLayout();
        Host.FocusRow(key.ToString());
    }

    internal async void ShowCost()
    {
        var cost = (AnalyticsPage)Page("cost");
        cost.Range30.IsChecked = true;
        Navigate("cost");
        await cost.Ready;
        if (cost != CurrentPage) return;
        UpdateLayout();
        cost.Leverage.BringIntoView();
    }

    private void OnNav(object sender, RoutedEventArgs e) => Show(Rail.First(r => r.Button == sender).Page);

    private void OnCanGoBack(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = _current is BurnPage { CanGoBack: true };
    private void OnGoBack(object sender, ExecutedRoutedEventArgs e) => (_current as BurnPage)?.GoBack();

    /// <summary>Ctrl+1 to Ctrl+8 open the pages.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.Control) return;
        var number = e.Key is >= Key.D1 and <= Key.D9 ? e.Key - Key.D1 : e.Key is >= Key.NumPad1 and <= Key.NumPad9 ? e.Key - Key.NumPad1 : -1;
        if (number < 0 || number >= Rail.Length) return;
        var (page, button) = Rail[number];
        Navigate(page);
        button.Focus();
        e.Handled = true;
    }

    private IPage Page(string name)
    {
        if (_pages.TryGetValue(name, out var page)) return page;
        return _pages[name] = name switch
        {
            "burn" => new BurnPage(_host, history: _history),
            "pace" => new BurnPage(_host, pace: true, history: _history),
            "cost" => new AnalyticsPage(_host, AnalyticsPage.CostMode),
            "tokens" => new AnalyticsPage(_host, AnalyticsPage.TokensMode),
            "settings" => new SettingsPage(_host),
            "resets" => new ResetsPage(_host, this),
            "news" => new NewsPage(_host, this),
            _ => new LimitsPage(_host, this),
        };
    }

    private void Show(string name)
    {
        var page = _current = Page(name);
        if (name == "burn" && !_openingQuota) ((BurnPage)page).ShowAll();
        Host.Content = page;
        PageTitle.Text = page.Title;
        ProfileSwitch.Visibility = page.UsesProfile ? Visibility.Visible : Visibility.Hidden;
        page.Refresh();
        UpdateStatus();
    }

    private void OnChanged()
    {
        SyncProfile();
        _current?.Refresh();
        UpdateStatus();
        UpdateIcon();
    }

    private void OnThemeChanged()
    {
        // Hidden pages pick up the palette on navigation without starting background queries.
        OnChanged();
    }

    private void SyncProfile()
    {
        _syncing = true;
        (_host.Settings.ActiveProfile switch
        {
            Profiles.Starred => ProfileStarred,
            Profiles.Personal => ProfilePersonal,
            Profiles.Unified => ProfileUnified,
            _ => ProfileWork,
        }).IsChecked = true;
        _syncing = false;
    }

    private void OnProfile(object sender, RoutedEventArgs e)
    {
        if (_syncing || sender is not RadioButton { Tag: string profile } || _host.Settings.ActiveProfile == profile) return;
        _host.Settings.ActiveProfile = profile;
        if (_current is BurnPage burn) burn.ShowAll();
        _host.SaveSettings();
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (_current is NewsPage news) { news.CheckSources(); return; }
        if (!_host.Collector.IsCollecting) await _host.RefreshAsync();
    }

    internal void UpdateStatus()
    {
        var errors = _host.Errors(_current?.UsesProfile == true ? _host.Settings.ActiveProfile : Profiles.Unified);
        var loading = _host.Collector.IsCollecting;
        RefreshButton.Opacity = loading ? 0.4 : 1; // dimming keeps the keyboard on the button
        var updated = !loading && _host.Collector.LastCollectedUtc is { } t ? $"Updated {t.ToLocalTime():HH:mm}" : "Refreshing…";
        ProgressStrip.Width = loading || _host.Collector.LastCollectedUtc == null ? 96 : 0;
        Status.Text = errors.Count > 0 ? $"{updated}  ·  {string.Join("  ·  ", errors)}" : updated;
        Status.ToolTip = errors.Count > 0 ? string.Join('\n', errors) : null; // in full: the line may be cut short
        Status.Foreground = errors.Count > 0
            ? (System.Windows.Media.Brush)FindResource("StatusWarnBrush")
            : (System.Windows.Media.Brush)FindResource("TextFillColorSecondaryBrush");
    }

    /// <summary>Window and taskbar icon: the ring of the tray profile's quota.</summary>
    private void UpdateIcon()
    {
        var s = _host.Settings;
        var snap = _host.TrayQuota;
        var pace = snap is null ? null : PaceCalculator.Calculate(snap, DateTimeOffset.UtcNow, s.Thresholds);
        using var icon = RingRenderer.CreateIcon(64, snap?.UsedFraction ?? 0, pace?.PaceFraction ?? 0, pace?.Status ?? PaceStatus.Unknown, ThemeService.Current.IsDark);
        var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        source.Freeze();
        Icon = source;
        AppIcon.Source = source;
    }
}
