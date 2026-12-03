using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Controls;

using ErhioLab.Craft.Launcher.Bedrock;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;

namespace ErhioLab.Craft.Launcher.Views.Launch;

public partial class BedrockSelectionView
{
    private CancellationTokenSource? _refresh;
    private IReadOnlyList<BedrockInstalledPackage> _installed = [];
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
        if (_refresh is { IsCancellationRequested: false }) return;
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

    private void ApplyInstalledPackages(IReadOnlyList<BedrockInstalledPackage> installed)
    {
        _installed = installed;
        var remembered = App.Settings.LastBedrockPackageName;
        var selected = installed.FirstOrDefault(item => item.CanLaunch && item.Name == remembered) ?? installed.FirstOrDefault(item => item.CanLaunch);
        if (!TryApplySelection(selected)) ApplySelection(null);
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
        if (InstalledList.SelectedItem is not BedrockVersionRow { Package: { CanLaunch: true } package }) return;
        InstalledList.SelectedItem = null;
        if (TryApplySelection(package)) VersionChosen?.Invoke(package);
    }

    internal sealed record BedrockVersionRow(BedrockInstalledPackage Package, bool IsSelected);
}
