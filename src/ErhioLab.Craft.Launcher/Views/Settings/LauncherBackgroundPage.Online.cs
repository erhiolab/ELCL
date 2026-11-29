using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using ErhioLab.Craft.Launcher.Controls;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.SystemTools;

namespace ErhioLab.Craft.Launcher.Views.Settings;

public partial class LauncherBackgroundPage
{
    private void RefreshOnlineSelection(LauncherBackgroundSettings options)
    {
        if (!ReferenceEquals(OnlineSourceBox.ItemsSource, options.OnlineSources)) OnlineSourceBox.ItemsSource = options.OnlineSources;
        OnlineSourceBox.SelectedItem = options.SelectedOnlineSource;
    }

    private void UpdateOnlineState(LauncherBackgroundSettings options, LauncherBackgroundFile? current)
    {
        if (!ShowOnline) return;
        var source = options.SelectedOnlineSource;
        var state = _window?.OnlineBackgroundState ?? OnlineBackgroundStatus.Idle;
        OnlineSourceBox.IsEnabled = OnlineRemoveButton.IsEnabled = source is not null;
        OnlineRefreshButton.IsEnabled = options.Enabled && source is not null && state != OnlineBackgroundStatus.Loading;
        OnlineRefreshButton.SetResourceReference(ContentControl.ContentProperty, source?.Kind == OnlineBackgroundKind.RandomImage
            ? "I18n.background.onlineNext"
            : "I18n.background.onlineRefresh");
        var key = source is null ? "onlineEmpty"
            : !options.Enabled ? "onlineDisabled"
            : state == OnlineBackgroundStatus.Loading ? "onlineLoading"
            : state == OnlineBackgroundStatus.Failed ? current is null ? "onlineFailed" : "onlineKept"
            : null;
        OnlineStatusText.Visibility = key is null ? Visibility.Collapsed : Visibility.Visible;
        OnlineStatusText.Text = key is null ? "" : L(key);
    }

    private void OnlineAddress_KeyDown(object sender, KeyEventArgs args)
    {
        if (args.Key != Key.Enter) return;
        args.Handled = true;
        AddOnlineSource();
    }

    private void OnlineAdd_Click(object sender, RoutedEventArgs args) => AddOnlineSource();

    private void AddOnlineSource()
    {
        if (!ShowOnline || _window is null) return;
        var kind = OnlineTypeBox.SelectedIndex == 1 ? OnlineBackgroundKind.RandomImage : OnlineBackgroundKind.FixedImage;
        if (OnlineBackgroundSource.Create(OnlineAddressBox.Text, kind) is not { } source)
        {
            LauncherToasts.Error(L("onlineInvalid"));
            return;
        }

        var options = ReadOptions();
        bool exists = options.OnlineSources.Contains(source);
        if (!exists && options.OnlineSources.Length >= LauncherBackgroundSettings.MaximumOnlineSources)
        {
            LauncherToasts.Error(string.Format(L("onlineLimit"), LauncherBackgroundSettings.MaximumOnlineSources));
            return;
        }

        App.Logger.Information("Background", $"正在保存联网背景来源: 主机={source.Host}, 类型={source.Kind}.");
        if (CommitOptions(options with
            {
                OnlineSources = exists ? options.OnlineSources : [.. options.OnlineSources, source],
                SelectedOnlineKey = source.Key
            }))
        {
            OnlineAddressBox.Clear();
            App.Logger.Information("Background", $"已保存联网背景来源: 主机={source.Host}, 类型={source.Kind}.");
            LauncherToasts.Information(L(exists ? "onlineSelected" : "onlineAdded"));
        }
    }

    private void OnlineSource_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_binding || !ShowOnline || OnlineSourceBox.SelectedItem is not OnlineBackgroundSource source) return;
        CommitOptions(ReadOptions() with { SelectedOnlineKey = source.Key });
    }

    private void OnlineRemove_Click(object sender, RoutedEventArgs args)
    {
        var options = ReadOptions();
        if (!ShowOnline || options.SelectedOnlineSource is not { } source) return;
        App.Logger.Information("Background", $"正在移除联网背景来源: 主机={source.Host}, 类型={source.Kind}.");
        if (CommitOptions(options with { OnlineSources = options.OnlineSources.Where(entry => entry != source).ToArray(), SelectedOnlineKey = null }))
        {
            App.Logger.Information("Background", $"已移除联网背景来源: 主机={source.Host}, 类型={source.Kind}.");
            LauncherToasts.Success(L("onlineRemoved"));
        }
    }

    private async void OnlineRefresh_Click(object sender, RoutedEventArgs args)
    {
        if (!ShowOnline || _window is not { } window || !OnlineRefreshButton.IsEnabled || App.BackgroundSettings.SelectedOnlineSource is not { } source) return;
        LauncherToasts.Information(L("onlineLoading"));
        bool refreshed = await window.RefreshOnlineBackgroundAsync();
        if (!ShowOnline || _window != window || !App.BackgroundSettings.Enabled || App.BackgroundSettings.SelectedOnlineSource != source) return;
        if (refreshed) LauncherToasts.Success(L("onlineRefreshed"));
        else LauncherToasts.Error(L(window.DisplayedBackground is null ? "onlineFailed" : "onlineKept"));
    }
}
