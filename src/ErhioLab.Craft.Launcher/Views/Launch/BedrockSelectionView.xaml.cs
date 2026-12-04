using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

using ErhioLab.Craft.Launcher.Bedrock;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Settings;

namespace ErhioLab.Craft.Launcher.Views.Launch;

public partial class BedrockSelectionView
{
    private CancellationTokenSource? _refresh;
    private IReadOnlyList<BedrockInstalledPackage> _installed = [];
    private bool _removalInProgress;
    internal event Action<BedrockInstalledPackage?>? SelectionChanged;
    internal event Action<BedrockInstalledPackage>? VersionChosen;

    public BedrockSelectionView() => InitializeComponent();

    private static string L(string key) => LocalizationManager.Get("bedrock." + key);

    internal void CancelRefresh() => _refresh?.Cancel();

    internal void RestoreKnownSelection()
    {
        if (_installed.FirstOrDefault(item => item.CanLaunch && item.Name == App.Settings.LastBedrockPackageName) is { } selected)
            ApplySelection(selected);
    }

    internal async Task RefreshAsync()
    {
        if (BedrockWindows.IsUninstalling || _refresh is { IsCancellationRequested: false }) return;
        using var request = new CancellationTokenSource();
        _refresh = request;
        StatusText.Text = "";
        App.Logger.Information("Bedrock", "开始扫描当前 Windows 用户的基岩版.");
        try
        {
            var installed = await BedrockWindows.ListAsync(request.Token);
            request.Token.ThrowIfCancellationRequested();
            ApplyInstalledPackages(installed);
            App.Logger.Information("Bedrock", $"基岩版扫描完成, 数量={installed.Count}.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or JsonException or Win32Exception or UnauthorizedAccessException)
        {
            if (!request.IsCancellationRequested)
            {
                App.Logger.Error("Bedrock", "扫描基岩版安装失败.", error);
                StatusText.Text = L("readFailed");
                LauncherToasts.Error(StatusText.Text);
            }
        }
        finally
        {
            if (ReferenceEquals(_refresh, request))
            {
                _refresh = null;
            }
        }
    }

    private void ApplyInstalledPackages(IReadOnlyList<BedrockInstalledPackage> installed, bool rememberSelection = true)
    {
        _installed = installed;
        var remembered = App.Settings.LastBedrockPackageName;
        var selected = installed.FirstOrDefault(item => item.CanLaunch && item.Name == remembered) ?? installed.FirstOrDefault(item => item.CanLaunch);
        if (!rememberSelection && App.Settings.IsBedrockSelected) ApplySelection(selected);
        else if (!TryApplySelection(selected)) ApplySelection(null);
        StatusText.Text = installed.Count == 0 ? L("emptyInstalled") : "";
    }

    private bool TryApplySelection(BedrockInstalledPackage? selected)
    {
        if (!App.Settings.IsBedrockSelected) return false;
        if (selected is not null && App.Settings.LastBedrockPackageName != selected.Name &&
            !App.UpdateSettings(App.Settings with { LastBedrockPackageName = selected.Name })) return false;

        ApplySelection(selected);
        return true;
    }

    private void ApplySelection(BedrockInstalledPackage? selected)
    {
        InstalledList.ItemsSource = _installed.Select(item => new BedrockVersionRow(item, item == selected)).ToArray();
        SelectionChanged?.Invoke(selected);
    }

    private void Version_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (InstalledList.SelectedItem is not BedrockVersionRow row) return;
        InstalledList.SelectedItem = null;
        if (!_removalInProgress && row.Package.CanLaunch && TryApplySelection(row.Package)) VersionChosen?.Invoke(row.Package);
    }

    private async void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        if (_removalInProgress || App.FeatureVisibility.IsHidden(LauncherHiddenFeatures.VersionManagement) ||
            sender is not Button { DataContext: BedrockVersionRow { Package: { CanUninstall: true } package } }) return;

        if (BedrockInstall.Busy)
        {
            LauncherToasts.Information(L("packageOperationBusy"));
            return;
        }

        _removalInProgress = true;
        try
        {
            if (!await LauncherDialogs.ConfirmAsync(L("uninstallTitle"),
                    string.Format(L("uninstallConfirm"), package.PackageVersion, package.Channel), confirmText: L("uninstallAction"))) return;
            if (BedrockInstall.Busy)
            {
                LauncherToasts.Information(L("packageOperationBusy"));
                return;
            }

            CancelRefresh();
            App.Logger.Information("Bedrock", $"开始卸载基岩版: {package.Name}, 包版本={package.PackageVersion}.");
            LauncherToasts.Information(L("uninstalling"));
            var result = await BedrockWindows.UninstallAsync(package);
            App.Logger.Information("Bedrock", $"基岩版卸载结果: {package.Name}, 包版本={package.PackageVersion}, 结果={result}.");
            if (result == BedrockUninstallResult.GameRunning)
            {
                LauncherToasts.Error(L("uninstallGameRunning"));
                return;
            }

            // 先从当前列表撤掉旧条目, 即使稍后的 Windows 扫描失败也不会继续选中它.
            ApplyInstalledPackages(_installed.Where(item => !string.Equals(item.PackageFullName, package.PackageFullName, StringComparison.OrdinalIgnoreCase)).ToArray(),
                rememberSelection: result == BedrockUninstallResult.Removed);
            if (result == BedrockUninstallResult.Removed) LauncherToasts.Success(L("uninstalled"));
            else LauncherToasts.Information(L("uninstallNotFound"));
            await RefreshAsync();
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            App.Logger.Error("Bedrock", $"无法卸载基岩版: {package.Name}, 包版本={package.PackageVersion}.", error);
            LauncherToasts.Error(L("uninstallFailed"));
        }
        finally { _removalInProgress = false; }
    }

    internal sealed record BedrockVersionRow(BedrockInstalledPackage Package, bool IsSelected);
}
