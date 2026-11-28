using System.Windows;

namespace ErhioLab.Craft.Launcher.Views.Settings;

public partial class LauncherSettingsPage
{
    public LauncherSettingsPage() => InitializeComponent();

    private void Page_Loaded(object sender, RoutedEventArgs e) => RefreshOptions();

    private void RefreshOptions()
    {
        ReleaseNoticeBox.IsChecked = App.Settings.NotifyGameReleases;
        PreviewNoticeBox.IsChecked = App.Settings.NotifyGamePreviews;
    }

    private void UpdateNotice_Click(object sender, RoutedEventArgs e)
    {
        var settings = App.Settings with
        {
            NotifyGameReleases = ReleaseNoticeBox.IsChecked == true,
            NotifyGamePreviews = PreviewNoticeBox.IsChecked == true
        };
        if (!App.UpdateSettings(settings)) RefreshOptions();
        else App.Logger.Information("Settings", $"已保存游戏更新提示: 正式版={settings.NotifyGameReleases}, 快照版={settings.NotifyGamePreviews}.");
    }
}
