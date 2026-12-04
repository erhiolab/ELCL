using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;

using ErhioLab.Craft.Launcher.Bedrock;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;

namespace ErhioLab.Craft.Launcher.Views.Launch;

/// <summary>显示账户管理入口和游戏版本入口.</summary>
public partial class LaunchSidebarView
{
    private bool _downloadVisible = true;
    private BedrockInstalledPackage? _bedrockSelection;
    private bool _bedrockLaunchPending;

    /// <summary>初始化启动页侧栏.</summary>
    public LaunchSidebarView()
    {
        InitializeComponent();
        App.Accounts.Changed += (_, _) => RefreshAccount();
        App.Skins.AvatarChanged += uuid =>
        {
            if (App.Accounts.SelectedUuid == uuid) RefreshAccount();
        };
        LocalizationManager.Changed += (_, _) =>
        {
            RefreshAccount();
            RefreshLaunchState();
        };
        RefreshAccount();
        RefreshLaunchState();
    }

    private void RefreshAccount()
    {
        var account = App.Accounts.SelectedAccount;
        var avatar = account?.IsMicrosoft == true ? App.Skins.GetAvatar(account.Uuid) : null;
        AccountAvatarFaceImage.Source = avatar?.Face;
        AccountAvatarHatImage.Source = avatar?.Hat;
        AccountNameText.Text = account?.UserName ?? LocalizationManager.Get("launch.notSignedIn");
        AccountDescriptionText.Text = account is null ? LocalizationManager.Get("launch.manageAccounts")
            : account.IsMicrosoft ? LocalizationManager.Get("launch.microsoftAccount") : LocalizationManager.Get("launch.offlineAccount");
    }

    internal void ShowSelectedBedrockVersion(BedrockInstalledPackage? package)
    {
        _bedrockSelection = package;
        RefreshLaunchState();
    }

    internal void RefreshLaunchState()
    {
        if (App.Settings.IsBedrockSelected)
        {
            var bedrock = _bedrockSelection;
            MainActionTitle.Text = bedrock is null ? LocalizationManager.Get("bedrock.title")
                : string.Format(LocalizationManager.Get("bedrock.launchTitle"), bedrock.PackageVersion);
            MainActionDescription.Text = bedrock is null ? LocalizationManager.Get("bedrock.noLaunchSelection")
                : string.Format(LocalizationManager.Get("bedrock.clickToLaunch"), bedrock.Channel);
            MainActionButton.Visibility = Visibility.Visible;
            MainActionButton.IsEnabled = bedrock is not null && !_bedrockLaunchPending;
            VersionSettingsButton.IsEnabled = false;
            return;
        }

        _bedrockSelection = null;
        MainActionTitle.Text = App.Settings.SelectedVersionId ?? LocalizationManager.Get("launch.downloadVersion");
        MainActionButton.IsEnabled = true;
        VersionSettingsButton.IsEnabled = App.Settings.SelectedVersionPath is not null;
        MainActionButton.Visibility = _downloadVisible || App.Settings.SelectedVersionId is not null ? Visibility.Visible : Visibility.Collapsed;
        MainActionDescription.Text = LocalizationManager.Get(App.Settings.SelectedVersionId is not null
            ? "gameLaunch.clickToLaunch" : "launch.noInstance");
    }

    internal void ApplyFeatureVisibility(bool downloadVisible, bool versionManagementVisible)
    {
        _downloadVisible = downloadVisible;
        VersionSettingsButton.Visibility = versionManagementVisible ? Visibility.Visible : Visibility.Collapsed;
        VersionManagementGap.Width = new GridLength(versionManagementVisible ? 10 : 0);
        VersionManagementColumn.Width = versionManagementVisible ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        RefreshLaunchState();
    }

    private void AccountManagement_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow window)
        {
            window.OpenAccountManagement();
        }
    }

    private async void DownloadVersion_Click(object sender, RoutedEventArgs e)
    {
        if (App.Settings.IsBedrockSelected)
        {
            if (_bedrockSelection is { } bedrock) await StartBedrockAsync(bedrock);
            return;
        }

        if (App.Settings.SelectedVersionId is not null)
        {
            await App.GameLauncher.StartAsync();
            return;
        }

        App.Logger.Information("Launch", "点击下载游戏版本入口.");
        if (Application.Current.MainWindow is MainWindow window)
        {
            window.OpenDownloadPage();
        }
    }

    private async Task StartBedrockAsync(BedrockInstalledPackage selected)
    {
        if (_bedrockLaunchPending) return;
        if (BedrockWindows.IsUninstalling)
        {
            LauncherToasts.Information(LocalizationManager.Get("bedrock.packageOperationBusy"));
            return;
        }
        _bedrockLaunchPending = true;
        RefreshLaunchState();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            App.Logger.Information("Bedrock", $"检查准备启动的基岩版: {selected.Name}, 包版本={selected.PackageVersion}.");
            var installed = await BedrockWindows.ListAsync(timeout.Token);
            if (!App.Settings.IsBedrockSelected || _bedrockSelection?.Name != selected.Name) return;
            if (BedrockWindows.IsUninstalling)
            {
                LauncherToasts.Information(LocalizationManager.Get("bedrock.packageOperationBusy"));
                return;
            }
            var package = installed.FirstOrDefault(item => item.Name == selected.Name && item.CanLaunch);
            if (package is null)
            {
                App.Logger.Warning("Bedrock", $"未找到可启动的基岩版: {selected.Name}.");
                LauncherToasts.Error(LocalizationManager.Get("bedrock.selectionUnavailable"));
                return;
            }

            _bedrockSelection = package;
            BedrockWindows.Launch(package);
            App.Logger.Information("Bedrock", $"已向 Windows 提交基岩版启动请求: {package.Name}, 包版本={package.PackageVersion}.");
            LauncherToasts.Information(LocalizationManager.Get("bedrock.launchRequested"));
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception or JsonException or OperationCanceledException)
        {
            App.Logger.Error("Bedrock", "基岩版启动请求失败.", error);
            LauncherToasts.Error(LocalizationManager.Get("bedrock.launchFailed"));
        }
        finally
        {
            _bedrockLaunchPending = false;
            RefreshLaunchState();
        }
    }

    private void VersionSelection_Click(object sender, RoutedEventArgs e)
    {
        App.Logger.Information("Launch", "点击版本选择入口.");
        if (Application.Current.MainWindow is MainWindow window)
        {
            window.OpenVersionSelection();
        }
    }

    private async void VersionSettings_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow window) await window.OpenSelectedVersionSettingsAsync();
    }
}
