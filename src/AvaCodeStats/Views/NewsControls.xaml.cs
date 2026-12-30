using System.Windows;
using System.Windows.Controls;

namespace AvaCodeStats.Views;

public partial class NewsControls : UserControl
{
    private AppHost? _host;
    public NewsControls() => InitializeComponent();

    internal void Refresh(AppHost host)
    {
        _host = null;
        var s = host.Settings;
        ResetAnnouncements.IsChecked = s.ResetAnnouncements;
        ResetForecasts.IsChecked = s.ResetForecasts;
        LabNews.IsChecked = s.LabNews;
        Snooze.Content = s.NewsSnoozedUntil is { } until && until > DateTimeOffset.UtcNow
            ? $"Resume now (paused until {until.ToLocalTime():HH:mm})" : "Pause news for 1 hour";
        Snooze.IsEnabled = s.LabNews || s.ResetForecasts || s.ResetAnnouncements || s.NewsSnoozedUntil > DateTimeOffset.UtcNow;
        _host = host;
    }

    private void OnNews(object sender, RoutedEventArgs e)
    {
        if (_host == null) return;
        var s = _host.Settings;
        s.ResetAnnouncements = ResetAnnouncements.IsChecked == true;
        s.ResetForecasts = ResetForecasts.IsChecked == true;
        s.LabNews = LabNews.IsChecked == true;
        if (sender == Snooze)
            s.NewsSnoozedUntil = s.NewsSnoozedUntil > DateTimeOffset.UtcNow ? null : DateTimeOffset.UtcNow.AddHours(1);
        _host.SaveSettings();
    }
}
