using System.IO;
using System.Windows;

using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Navigation;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.Versions;
using ErhioLab.Craft.Launcher.Views.Launch;

namespace ErhioLab.Craft.Launcher;

public partial class MainWindow
{
    private bool _versionSettingsFromSelector;

    private void InitializeVersionSettings()
    {
        LocalizationManager.Changed += (_, _) => RefreshVersionSettingsTitle();
        VersionManagementService.Changed += async (oldPath, replacement) =>
        {
            bool selecting = IsSelectingVersion;
            if (IsEditingVersion
                && VersionManagementService.SamePath(VersionEditor.Version?.FolderPath, oldPath))
            {
                if (replacement is null) CloseVersionSettings();
                else
                {
                    VersionEditor.SetVersion(GameDirectoryOf(replacement), replacement);
                    RefreshVersionSettingsTitle();
                }
            }

            if (selecting) await VersionSelector.ReloadAsync();
            if (_routes[ShellSection.Launch].Value.Sidebar is LaunchSidebarView sidebar)
            {
                sidebar.RefreshLaunchState();
            }
        };
    }

    internal async Task OpenSelectedVersionSettingsAsync()
    {
        string? path = App.Settings.SelectedVersionPath;
        string? game = App.Settings.SelectedGameFolderPath;
        if (App.Settings.IsBedrockSelected || path is null || game is null || App.FeatureVisibility.IsHidden(LauncherHiddenFeatures.VersionManagement)
            || !ReferenceEquals(_activeRoute, _routes[ShellSection.Launch].Value)) return;
        int routeVersion = _routeVersion;
        try
        {
            var versions = await Task.Run(() => LocalMinecraftVersionScanner.Scan(game, includeInvalidVersions: true));
            if (routeVersion != _routeVersion || !PrimaryPageLayer.IsVisible || DialogOverlay.IsVisible
                || !VersionManagementService.SamePath(path, App.Settings.SelectedVersionPath)) return;
            var version = versions.FirstOrDefault(item => VersionManagementService.SamePath(item.FolderPath, path))
                          ?? throw new DirectoryNotFoundException(LocalizationManager.Get("versionSelector.directoryChanged"));
            OpenVersionSettings(version);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            App.Logger.Error("Versions", $"打开版本设置失败: {path}.", error);
            if (routeVersion == _routeVersion) LauncherToasts.Error(LocalizationManager.Get("versionSelector.readVersionsFailed"));
        }
    }

    internal void OpenVersionSettings(LocalMinecraftVersion version)
    {
        if (IsEditingVersion || App.FeatureVisibility.IsHidden(LauncherHiddenFeatures.VersionManagement)) return;
        _versionSettingsFromSelector = IsSelectingVersion;
        VersionEditor.SetVersion(GameDirectoryOf(version), version);
        RefreshVersionSettingsTitle();
        ApplyShellRoute(_versionSettingsRoute.Value);
        App.Logger.Information("Navigation", "打开版本设置.");
    }

    private static string GameDirectoryOf(LocalMinecraftVersion version) => Path.GetDirectoryName(Path.GetDirectoryName(version.FolderPath))!;

    private void RefreshVersionSettingsTitle()
    {
        if (_versionSettingsRoute.IsValueCreated && VersionEditor.Version is { } version)
            VersionSettingsTitleText.Text = string.Format(LocalizationManager.Get("versionSettings.title"), version.Id);
    }

    private void CloseVersionSettings_Click(object sender, RoutedEventArgs e) => BackFromVersionSettings();

    private void BackFromVersionSettings()
    {
        if (!VersionEditor.TryGoBack()) CloseVersionSettings();
    }

    private void CloseVersionSettings()
    {
        if (!IsEditingVersion) return;
        if (_versionSettingsFromSelector) ShowVersionSelection();
        else ApplyShellRoute(_routes[ShellSection.Launch].Value);
        App.Logger.Information("Navigation", "关闭版本设置.");
    }
}
