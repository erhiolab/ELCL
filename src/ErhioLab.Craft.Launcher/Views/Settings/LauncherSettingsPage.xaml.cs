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

    private async void CheckLauncherUpdate_Click(object sender, RoutedEventArgs e) => await App.CheckLauncherUpdatesAsync(manual: true);

    private CheckBox Notice(string key) => Notices.Options.OfType<CheckBox>().Single(box => Equals(box.Tag, key));

    private CheckBox JavaReleaseNoticeBox => Notice(nameof(JavaReleaseNoticeBox));
    private CheckBox JavaSnapshotNoticeBox => Notice(nameof(JavaSnapshotNoticeBox));
    private CheckBox BedrockReleaseNoticeBox => Notice(nameof(BedrockReleaseNoticeBox));
    private CheckBox BedrockPreviewNoticeBox => Notice(nameof(BedrockPreviewNoticeBox));

    private void RefreshOptions()
    {
        JavaReleaseNoticeBox.IsChecked = App.Settings.NotifyGameReleases;
        JavaSnapshotNoticeBox.IsChecked = App.Settings.NotifyGamePreviews;
        BedrockReleaseNoticeBox.IsChecked = App.Settings.NotifyBedrockReleases;
        BedrockPreviewNoticeBox.IsChecked = App.Settings.NotifyBedrockPreviews;
        Notices.RefreshSummary();
    }

    private void UpdateNotice_Click(object sender, RoutedEventArgs e)
    {
        var settings = App.Settings with
        {
            NotifyGameReleases = JavaReleaseNoticeBox.IsChecked == true,
            NotifyGamePreviews = JavaSnapshotNoticeBox.IsChecked == true,
            NotifyBedrockReleases = BedrockReleaseNoticeBox.IsChecked == true,
            NotifyBedrockPreviews = BedrockPreviewNoticeBox.IsChecked == true
        };
        if (!App.UpdateSettings(settings)) RefreshOptions();
        else App.Logger.Information("Settings", $"已保存游戏更新提示: Java 正式版={settings.NotifyGameReleases}, Java 快照版={settings.NotifyGamePreviews}, "
            + $"Bedrock 正式版={settings.NotifyBedrockReleases}, Bedrock 预览版={settings.NotifyBedrockPreviews}.");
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
