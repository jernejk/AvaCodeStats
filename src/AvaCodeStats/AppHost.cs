using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using AvaCodeStats.Core;
using AvaCodeStats.Core.News;
using AvaCodeStats.Core.Providers.Codex;
using AvaCodeStats.Core.Providers.Antigravity;
using AvaCodeStats.Core.Providers.GitHubCopilot;
using AvaCodeStats.Core.Storage;
using AvaCodeStats.Core.Tokens;
using AvaCodeStats.Theming;
using AvaCodeStats.Tray;
using AvaCodeStats.Views;
using Microsoft.Win32;

namespace AvaCodeStats;

/// <summary>Owns settings, polling, alerts, the tray icon and the windows.</summary>
internal sealed class AppHost : IDisposable
{
    private readonly DispatcherTimer _poll = new();
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMinutes(1) };
    private TrayIcon? _tray;
    private MainWindow? _main;
    private SummaryPopup? _summary;
    private DateTime _summaryHiddenAt;

    private readonly PublicNews _public = new(Path.Combine(AppSettings.DataDirectory, "public-news.json"));
    private CancellationTokenSource? _refreshNews;
    private NewsOptions _requested;
    private NewsView _news = NewsView.Empty;
    private readonly ResetObservations _observations = new();
    private readonly HashSet<SubscriptionKey> _checkedHistory = [];
    private IReadOnlyList<UsageSnapshot>? _sampleReadings;
    public AppSettings Settings { get; private set; }
    public UsageCollector Collector { get; }
    public ReportReader Reports { get; }
    public ResetHistory Resets { get; }

    /// <summary>New data, a settings change, or the minute tick (countdowns and pace move with time).</summary>
    public event Action? Changed;

    public AppHost() : this(AppSettings.Load(), AppSettings.DatabasePath) { }

    internal AppHost(AppSettings settings, string database)
    {
        Settings = settings;
        Collector = new UsageCollector(new UsageStore(database), new TokenStore(database));
        Collector.LoadFromHistory();
        _observations.Observe(Collector.Latest.Values);
        Reports = new(Collector.Tokens);
        Resets = new(Collector.Store);
        Collector.Updated += (_, _) => Application.Current?.Dispatcher.BeginInvoke(OnCollected); // null once the app has closed
    }

    public void Start()
    {
        ThemeService.Initialise(Settings);
        _tray = new TrayIcon(this);
        _poll.Tick += async (_, _) => await RefreshAsync();
        _tick.Tick += (_, _) => { RefreshNews(); RaiseChanged(); };
        _tick.Start();
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        _ = ApplySettingsAsync();
        PrepareSummary();
    }

    /// <summary>Screenshot mode: theme only. No tray, no polling, and settings are never written.</summary>
    public void StartReadOnly(NewsView? sample = null)
    {
        ReadOnly = true;
        Settings.ReadOnly = true;
        if (sample != null)
        {
            _news = sample;
            _sampleReadings = Collector.Latest.Values.ToList();
        }
        else Settings.CopilotSignedIn = CopilotLogs.SignedInLogin(CopilotLogs.DefaultHome);
        ThemeService.Initialise(Settings);
    }

    internal NewsView News(DateTimeOffset now) =>
        _news.Filter(NewsOptions.From(Settings, now, Settings.ActiveProfile), now);

    internal bool Superseded(UsageSnapshot item, ResetSignal signal) =>
        (!ReadOnly && !_checkedHistory.Contains(item.Key)) || _observations.Superseded(item.Key, signal);

    internal IReadOnlyList<UsageSnapshot> Confirmed(UsageSnapshot item)
    {
        if (item.ProviderId != CodexProvider.Id || !Settings.CodexLiveUsage ||
            Collector.Errors.ContainsKey($"codex:{item.AccountId}")) return [];
        return _sampleReadings ?? Collector.Providers.OfType<CodexProvider>()
            .FirstOrDefault(p => p.AccountId == item.AccountId)?.Confirmed ?? [];
    }

    // Runs independently of account refreshes and never raises an account collection event.
    internal async void RefreshNews(bool manual = false)
    {
        if (ReadOnly) return;
        var now = DateTimeOffset.UtcNow;
        var options = NewsOptions.From(Settings, now);
        if (options == _requested && (_refreshNews != null || options == default)) return;
        _refreshNews?.Cancel();
        _requested = options;
        using var request = _refreshNews = new CancellationTokenSource();
        try
        {
            var next = await Task.Run(() => _public.RefreshAsync(options, now, request.Token, manual));
            var restored = false;
            if (next.Signal is { } signal && !request.IsCancellationRequested)
            {
                foreach (var s in Collector.Latest.Values.Where(s => !_checkedHistory.Contains(s.Key)
                    && Settings.Shows(Profiles.Unified, s) && ResetScenario.Applicable(s, signal, now)))
                {
                    var history = await Task.Run(() => Collector.Store.GetSamples(s.Key, s.PeriodStartUtc, now.AddSeconds(1)));
                    if (request.IsCancellationRequested) return;
                    _observations.Restore(history);
                    _checkedHistory.Add(s.Key);
                    restored = true;
                }
            }
            if (request.IsCancellationRequested || (!restored && _news.Signal == next.Signal && _news.Items.SequenceEqual(next.Items)
                && _news.Posts.SequenceEqual(next.Posts) && _news.Checks.SequenceEqual(next.Checks))) return;
            _news = next;
            if (_main?.CurrentPage is LimitsPage or BurnPage or ResetsPage or NewsPage) _main.CurrentPage.Refresh();
        }
        catch (OperationCanceledException) { }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // A busy history store cannot confirm whether the announcement still applies.
            _news = _news with { Signal = null };
            if (_main?.CurrentPage is LimitsPage or BurnPage or ResetsPage or NewsPage) _main.CurrentPage.Refresh();
        }
        finally { if (_refreshNews == request) _refreshNews = null; }
    }

    /// <summary>Settings edits stay in memory (screenshot mode).</summary>
    public bool ReadOnly { get; private set; }

    internal MainWindow? Dashboard => _main;

    public async Task RefreshAsync()
    {
        if (ReadOnly) return;
        var reading = Collector.CollectAsync();
        _main?.UpdateStatus();
        try { await reading; }
        finally { _main?.UpdateStatus(); }
    }

    /// <summary>What went wrong when the subscriptions tracked in a profile were last read.</summary>
    public IReadOnlyList<string> Errors(string profile) =>
        [.. from s in Settings.Subscriptions
            where s.Enabled && Settings.InProfile(profile, s.Provider, s.Account)
            let error = Collector.Errors.GetValueOrDefault(s.Source)
            where error is not null
            select $"{ProviderFactory.DisplayName(s.Provider)}: {error}"];

    /// <summary>The quota that the tray ring shows: the one chosen for the tray profile, or else its quota furthest over pace.</summary>
    public UsageSnapshot? TrayQuota =>
        Collector.PickTray(Settings.TrayKeys.GetValueOrDefault(Settings.TrayProfile), x => Settings.Shows(Settings.TrayProfile, x), Settings.Thresholds);

    /// <summary>What the Starred profile says while nothing has a star. <paramref name="how"/> is the way to the stars from there.</summary>
    public string? NothingStarred(string profile, string how = "On the Limits page, choose All") => profile == Profiles.Starred && Settings.Starred.Count == 0
        ? $"Nothing is starred yet. {how} and select the star beside each quota you want to follow here."
        : null;

    /// <summary>What a page says when a profile has nothing to show: what went wrong, or else where to choose what to track.</summary>
    public string NothingYet(string what, string profile)
    {
        var errors = Errors(profile);
        return $"No {what}{Profiles.In(profile)} yet." + (errors.Count > 0
            ? "\n" + string.Join('\n', errors)
            : " Choose what to track, and in which profile, in Settings.");
    }

    /// <summary>Saves settings and updates everything that depends on them.</summary>
    public void SaveSettings(bool providersChanged = false, bool themeChanged = false)
    {
        Settings.Save();
        RefreshNews();
        if (themeChanged) ThemeService.Apply(Settings); // everything that listens to Changed listens to the theme's too
        if (providersChanged && !ReadOnly) _ = ApplySettingsAsync();
        else if (!themeChanged) RaiseChanged();
    }

    /// <summary>Reads the settings file again. If that fails, the current settings stay; returns what is wrong with the file.</summary>
    public string? ReloadSettings()
    {
        AppSettings read;
        try { read = AppSettings.Read(); }
        catch (JsonException e) { return $"line {e.LineNumber + 1} of the file has a mistake"; }
        catch (IOException) { return "another program is using the file"; }
        read.CopilotSignedIn = Settings.CopilotSignedIn; // until it is looked up again
        Settings = read;
        StartupRegistration.Sync(Settings.StartWithWindows);
        ThemeService.Apply(Settings);
        _ = ApplySettingsAsync();
        return null;
    }

    private async Task ApplySettingsAsync()
    {
        if (Settings.Subscriptions.Count == 0)
        {
            Settings.Subscriptions = await ProviderFactory.DiscoverAsync(CancellationToken.None);
            if (Settings.Subscriptions.Count > 0) Settings.Save();
        }
        else if (ProviderFactory.AddNewLocalTools(Settings.Subscriptions))
        {
            Settings.Save();
        }

        // Looked up again on every apply, so a Copilot app that switched accounts is followed (the last known login stays
        // when the lookup fails).
        Settings.CopilotSignedIn = await Task.Run(() => CopilotLogs.SignedInLogin(CopilotLogs.DefaultHome)) ?? Settings.CopilotSignedIn;
        var copilotLogsReader = CopilotLogs.Reader(Settings, Settings.CopilotSignedIn);
        var antigravityLogsReader = AntigravityLogs.Account(Settings);
        var providers = new List<Core.Providers.IUsageProvider>();
        foreach (var s in Settings.Subscriptions.Where(s => s.Enabled))
        {
            try { providers.Add(ProviderFactory.Create(s, Collector.Tokens, Settings.CodexLiveUsage, copilotLogsReader, antigravityLogsReader)); }
            catch (NotSupportedException) { /* unknown provider in settings: skip */ }
        }
        Collector.Providers = providers;
        RefreshNews();

        _poll.Interval = TimeSpan.FromMinutes(Math.Max(1, Settings.PollMinutes));
        _poll.Start();
        RaiseChanged();
        await RefreshAsync();
    }

    private void OnCollected()
    {
        _observations.Observe(Collector.Latest.Values);
        if (_news.Signal != null) RefreshNews();
        var enabled = Settings.Subscriptions.Where(s => s.Enabled).Select(s => s.Source).ToHashSet();
        var alerts = AlertRules.Evaluate(
            Collector.Latest.Values.Where(s => enabled.Contains($"{s.ProviderId}:{s.AccountId}")),
            Settings, DateTimeOffset.UtcNow,
            key => Collector.Tokens.GetValue(key),
            (key, value) => Collector.Tokens.SetValue(key, value));
        foreach (var a in alerts.Take(3)) _tray?.Notify(a);
        RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke();

    // ---------- windows ----------

    /// <summary>Opens the dashboard on a page or on one quota's burn; without either, where it was (Limits at first).</summary>
    public void ShowDashboard(string? page = null, SubscriptionKey? quota = null)
    {
        // The tray has a profile of its own: a quota that the dashboard's profile leaves out takes the dashboard to the tray's.
        if (quota is { } q && Collector.Latest.TryGetValue(q, out var asked) && !Settings.Shows(Settings.ActiveProfile, asked))
        {
            Settings.ActiveProfile = Settings.TrayProfile;
            SaveSettings();
        }

        var opening = _main is null;
        if (_main is null)
        {
            _main = new MainWindow(this);
            _main.Closed += (_, _) => _main = null;
        }
        // Picked before the window shows, so no other page is built on the way.
        if (quota is { } key) _main.ShowBurn(key);
        else if (opening || page is not null) _main.Navigate(page ?? "limits");
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
        _summary?.Hide(); // after the dashboard is up, so there is no gap with neither on screen
    }

    public void ToggleSummary()
    {
        if (_summary is { IsVisible: true }) { _summary.Hide(); return; }
        // A tray click that dismissed the popup (by deactivating it) should not reopen it.
        // (The tray waits out the double-click time before a single click lands here.)
        if ((DateTime.UtcNow - _summaryHiddenAt).TotalMilliseconds < System.Windows.Forms.SystemInformation.DoubleClickTime + 400) return;
        ShowSummary();
    }

    public void ShowSummary()
    {
        if (_summary is { IsVisible: true }) _summary.Activate();
        else (_summary ??= NewSummary()).ShowNearTray();
    }

    /// <summary>Builds the popup while nothing else is going on, so that the next click on the tray icon doesn't wait for it.</summary>
    private void PrepareSummary() =>
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => (_summary ??= NewSummary()).Prepare());

    private SummaryPopup NewSummary()
    {
        var popup = new SummaryPopup(this);
        popup.IsVisibleChanged += (_, e) => { if (e.NewValue is false) _summaryHiddenAt = DateTime.UtcNow; };
        popup.Closed += (_, _) => _summary = null;
        return popup;
    }

    public static void OpenSettingsFile()
    {
        if (!File.Exists(AppSettings.SettingsPath)) new AppSettings().Save();
        Process.Start(new ProcessStartInfo(AppSettings.SettingsPath) { UseShellExecute = true });
    }

    public static void OpenDataFolder() =>
        Process.Start(new ProcessStartInfo("explorer.exe", AppSettings.DataDirectory) { UseShellExecute = true });

    public void Exit()
    {
        _summary?.Close();
        _main?.Close();
        Application.Current.Shutdown();
    }

    private void OnTimeChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            TimeZoneInfo.ClearCachedData();
            RefreshNews();
            RaiseChanged();
        });

    private async void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume) return;
        try
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                RefreshNews();
                RaiseChanged();
                return RefreshAsync();
            }).Task.Unwrap();
        }
        catch (Exception ex) { CrashLog.Write(ex); }
    }

    /// <summary>The popup that waits for the next click was laid out for the old screen and scale: a new one takes its place.</summary>
    private void OnDisplayChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _summary?.Close();
            PrepareSummary();
        });

    public void Dispose()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.TimeChanged -= OnTimeChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        ThemeService.Shutdown();
        _poll.Stop();
        _tick.Stop();
        _refreshNews?.Cancel();
        _tray?.Dispose();
    }
}
