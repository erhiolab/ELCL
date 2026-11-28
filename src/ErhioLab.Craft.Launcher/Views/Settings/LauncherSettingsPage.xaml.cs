using System.Windows;
using System.Windows.Controls;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Settings;

namespace ErhioLab.Craft.Launcher.Views.Settings;

public partial class LauncherSettingsPage
{
    private bool _refreshingUpdateOptions;

    public LauncherSettingsPage() => InitializeComponent();

    private void Page_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshOptions();
        RefreshLauncherUpdateOptions();
        AnonymousAnalyticsBox.IsChecked = App.AnonymousAnalyticsEnabled;
    }

    private void RefreshLauncherUpdateOptions()
    {
        _refreshingUpdateOptions = true;
        LauncherUpdateModeBox.SelectedIndex = (int)App.Settings.LauncherUpdates;
        LauncherPreviewBox.IsChecked = App.Settings.ReceiveLauncherPreviews;
        _refreshingUpdateOptions = false;
    }

    private async void LauncherUpdateMode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _refreshingUpdateOptions || LauncherUpdateModeBox.SelectedIndex < 0) return;
        var mode = (LauncherUpdateMode)LauncherUpdateModeBox.SelectedIndex;
        if (mode == App.Settings.LauncherUpdates) return;
        if (mode == LauncherUpdateMode.Disabled)
        {
            LauncherUpdateModeBox.IsEnabled = false;
            try
            {
                if (!await LauncherDialogs.ConfirmAsync(LocalizationManager.Get("launcherUpdate.disableTitle"),
                    LocalizationManager.Get("launcherUpdate.disableWarning"), LauncherDialogLevel.Warning,
                    LocalizationManager.Get("launcherUpdate.disableConfirm")))
                {
                    RefreshLauncherUpdateOptions();
                    return;
                }
            }
            finally { LauncherUpdateModeBox.IsEnabled = true; }
        }
        if (App.UpdateSettings(App.Settings with { LauncherUpdates = mode }))
            App.Logger.Information("LauncherUpdate", $"已保存启动器更新模式: {mode}.");
        else RefreshLauncherUpdateOptions();
    }

    private void LauncherPreview_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = LauncherPreviewBox.IsChecked == true;
        if (App.UpdateSettings(App.Settings with { ReceiveLauncherPreviews = enabled }))
            App.Logger.Information("LauncherUpdate", $"已保存测试版更新偏好: {enabled}.");
        else RefreshLauncherUpdateOptions();
    }

    private async void CheckLauncherUpdate_Click(object sender, RoutedEventArgs e) => await App.CheckLauncherUpdatesAsync(manual: true);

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

    private void AnonymousAnalytics_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = AnonymousAnalyticsBox.IsChecked == true;
        if (enabled == App.AnonymousAnalyticsEnabled) return;
        App.Logger.Information("Privacy", $"开始保存匿名统计偏好: enabled={enabled}.");
        if (!App.UpdateAnalyticsConsent(enabled)) AnonymousAnalyticsBox.IsChecked = App.AnonymousAnalyticsEnabled;
        else App.Logger.Information("Privacy", $"匿名统计偏好已保存: enabled={enabled}.");
    }
}
