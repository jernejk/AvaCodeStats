using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AvaCodeStats.Controls;
using AvaCodeStats.Core;
using AvaCodeStats.Theming;

namespace AvaCodeStats.Views;

public partial class SettingsPage : UserControl, IPage
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _thresholdSave = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private bool _loading;

    internal SettingsPage(AppHost host)
    {
        _host = host;
        InitializeComponent();
        _thresholdSave.Tick += (_, _) => { _thresholdSave.Stop(); _host.Settings.Save(); };
        Unloaded += (_, _) =>
        {
            if (_thresholdSave.IsEnabled) { _thresholdSave.Stop(); _host.Settings.Save(); }
            ReloadResult.Text = "";
        };
    }

    public string Title => "Settings";
    public bool UsesProfile => false;

    private sealed record Choice(string Label, object Value)
    {
        public override string ToString() => Label;
    }

    /// <summary>Editable view of one subscription; edits save immediately.</summary>
    private sealed record SubscriptionRow(SubscriptionConfig Config, AppHost Host, Color Colour)
    {
        private static readonly string[] Choices = ["Work", "Personal"];

        public string Name => ProviderFactory.DisplayName(Config.Provider) + Privacy.Suffix(Host.Settings, Config.Provider, Config.Account);
        public string Source => Config.Provider + ":" + Privacy.Account(Host.Settings, Config.Provider, Config.Account);
        public Brush Dot => ThemeService.Brush(Colour);
        public string[] ProfileChoices => Choices;

        public string Fee
        {
            get => Config.MonthlyUsd?.ToString("0.##") ?? "";
            set
            {
                if (string.IsNullOrWhiteSpace(value)) Config.MonthlyUsd = null;
                else if (double.TryParse(value, System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.CurrentCulture, out var fee) && fee is > 0 and <= 1000000)
                    Config.MonthlyUsd = fee;
                else throw new FormatException("Enter a positive monthly price in USD or leave blank.");
                Host.SaveSettings();
            }
        }

        public string Profile
        {
            get => Profiles.Label(Config.Profile);
            set { Config.Profile = value == "Work" ? Profiles.Work : Profiles.Personal; Host.SaveSettings(); }
        }

        public bool Enabled
        {
            get => Config.Enabled;
            set { Config.Enabled = value; Host.SaveSettings(providersChanged: true); }
        }
    }

    /// <summary>Also runs while a control here is in use: it changes only what differs from the settings.</summary>
    public void Refresh()
    {
        _loading = true;
        var s = _host.Settings;

        (s.ThemeMode switch { "light" => ThemeLight, "dark" => ThemeDark, _ => ThemeSystem }).IsChecked = true;
        (s.Brand == "avanade" ? BrandAvanade : BrandDefault).IsChecked = true;
        (s.TrayProfile switch { Profiles.Starred => TrayStarred, Profiles.Personal => TrayPersonal, Profiles.Unified => TrayUnified, _ => TrayWork }).IsChecked = true;

        var quotas = new List<Choice> { new("Automatic (most over pace)", "") };
        quotas.AddRange(_host.Collector.Latest.Values
            .Where(x => s.Shows(s.TrayProfile, x))
            .OrderBy(x => x.ProviderId).ThenBy(x => x.AccountId).ThenBy(x => x.MetricName)
            .Select(x => new Choice($"{ProviderFactory.DisplayName(x.ProviderId)} · {x.MetricName}" + (x.AccountId == "default" ? "" : $" ({Privacy.Account(s, x.ProviderId, x.AccountId)})"), x.Key.ToString())));
        InPlace.SetItems(TrayQuota, quotas);
        var chosen = s.TrayKeys.GetValueOrDefault(s.TrayProfile) ?? "";
        TrayQuota.SelectedItem = quotas.FirstOrDefault(q => (string)q.Value == chosen) ?? quotas[0];
        StartWithWindows.IsChecked = _host.ReadOnly ? s.StartWithWindows : StartupRegistration.IsEnabled;

        WarnSlider.Value = s.WarnAtPercent;
        CriticalSlider.Value = s.CriticalAtPercent;
        WarnValue.Text = Percent(s.WarnAtPercent);
        CriticalValue.Text = Percent(s.CriticalAtPercent);
        FarOverPace.IsChecked = s.NotifyWhenFarOverPace;

        InPlace.SetItems(Subscriptions, s.Subscriptions.Select(c => new SubscriptionRow(c, _host, ThemeService.Current.ForProvider(c.Provider))).ToList());

        // The settings file can have an interval that isn't one of the usual ones.
        var interval = Math.Max(1, s.PollMinutes);
        var intervals = new[] { 1, 2, 5, 10, 15, 30, 60 }.Union([interval]).Order().Select(m => new Choice(Fmt.Count(m, "minute"), m)).ToList();
        InPlace.SetItems(PollMinutes, intervals);
        PollMinutes.SelectedItem = intervals.First(c => c.Value.Equals(interval));
        CodexLive.IsChecked = s.CodexLiveUsage;
        ResetForecasts.IsChecked = s.ResetForecasts;
        LabNews.IsChecked = s.LabNews;
        Snooze.Content = s.NewsSnoozedUntil is { } until && until > DateTimeOffset.UtcNow
            ? $"Resume now (paused until {until.ToLocalTime():HH:mm})" : "Pause news for 1 hour";
        Snooze.IsEnabled = s.LabNews || s.ResetForecasts;
        _loading = false;
    }

    private void OnNews(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = _host.Settings;
        s.ResetForecasts = ResetForecasts.IsChecked == true;
        s.LabNews = LabNews.IsChecked == true;
        if (sender == Snooze)
            s.NewsSnoozedUntil = s.NewsSnoozedUntil > DateTimeOffset.UtcNow ? null : DateTimeOffset.UtcNow.AddHours(1);
        _host.SaveSettings();
    }

    private static string Percent(int v) => v == 0 ? "Off" : $"{v}%";

    private void OnTheme(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string mode }) return;
        _host.Settings.ThemeMode = mode;
        _host.SaveSettings(themeChanged: true);
    }

    private void OnBrand(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string brand }) return;
        _host.Settings.Brand = brand;
        _host.SaveSettings(themeChanged: true);
    }

    private void OnTrayProfile(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string profile }) return;
        _host.Settings.TrayProfile = profile;
        _host.SaveSettings();
    }

    private void OnTrayQuota(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TrayQuota.SelectedItem is not Choice { Value: string key }) return;
        var s = _host.Settings;
        if (key.Length == 0) s.TrayKeys.Remove(s.TrayProfile); else s.TrayKeys[s.TrayProfile] = key;
        _host.SaveSettings();
    }

    // Check boxes use Checked and Unchecked, because a screen reader's toggle raises no Click.
    private void OnStartWithWindows(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var on = StartWithWindows.IsChecked == true;
        if (!_host.ReadOnly) StartupRegistration.Set(on);
        _host.Settings.StartWithWindows = on;
        _host.SaveSettings();
    }

    private void OnThreshold(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var s = _host.Settings;
        s.WarnAtPercent = (int)WarnSlider.Value;
        s.CriticalAtPercent = (int)CriticalSlider.Value;
        WarnValue.Text = Percent(s.WarnAtPercent);
        CriticalValue.Text = Percent(s.CriticalAtPercent);
        _thresholdSave.Stop();
        _thresholdSave.Start(); // debounce writes while dragging
    }

    private void OnFarOverPace(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _host.Settings.NotifyWhenFarOverPace = FarOverPace.IsChecked == true;
        _host.Settings.Save();
    }

    private void OnPoll(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PollMinutes.SelectedItem is not Choice { Value: int minutes }) return;
        _host.Settings.PollMinutes = minutes;
        _host.SaveSettings(providersChanged: true);
    }

    private void OnCodexLive(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _host.Settings.CodexLiveUsage = CodexLive.IsChecked == true;
        _host.SaveSettings(providersChanged: true);
    }

    private void OnOpenSettings(object sender, RoutedEventArgs e) => AppHost.OpenSettingsFile();

    private void OnReload(object sender, RoutedEventArgs e)
    {
        var problem = _host.ReloadSettings();
        ReloadResult.Text = problem is null ? $"Reloaded at {DateTime.Now:HH:mm:ss}" : $"Not reloaded: {problem}. Your settings are as they were.";
        ReloadResult.SetResourceReference(TextBlock.ForegroundProperty, problem is null ? "TextFillColorSecondaryBrush" : "StatusWarnBrush");
        UIElementAutomationPeer.CreatePeerForElement(ReloadResult).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void OnOpenData(object sender, RoutedEventArgs e) => AppHost.OpenDataFolder();
}
