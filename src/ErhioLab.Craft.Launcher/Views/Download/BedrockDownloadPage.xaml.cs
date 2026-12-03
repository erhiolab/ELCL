using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

using ErhioLab.Craft.Launcher.Bedrock;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Icons;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;

namespace ErhioLab.Craft.Launcher.Views.Download;

public partial class BedrockDownloadPage
{
    private static readonly DependencyPropertyKey IsSearchingPropertyKey = DependencyProperty.RegisterReadOnly(nameof(IsSearching), typeof(bool), typeof(BedrockDownloadPage), new PropertyMetadata(false));

    public static readonly DependencyProperty IsSearchingProperty = IsSearchingPropertyKey.DependencyProperty;

    private CancellationTokenSource? _request;
    private readonly Dictionary<BedrockPackageKind, IReadOnlyList<BedrockVersion>> _catalogs = [];
    private bool _confirming;
    private bool _catalogFailed;

    public BedrockDownloadPage() => InitializeComponent();

    public bool IsSearching => (bool)GetValue(IsSearchingProperty);
    private BedrockPackageKind SelectedKind => KindBox.SelectedIndex == 1 ? BedrockPackageKind.Uwp : BedrockPackageKind.Gdk;
    private static string L(string key) => LocalizationManager.Get("bedrock." + key);

    internal async void RefreshCatalog() => await LoadAsync(refresh: true);

    private async void Page_Loaded(object sender, RoutedEventArgs e) => await LoadAsync();
    private void Page_Unloaded(object sender, RoutedEventArgs e) => _request?.Cancel();

    private async void Kind_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) await LoadAsync();
    }

    private async Task LoadAsync(bool refresh = false)
    {
        if (!IsLoaded) return;
        _request?.Cancel();
        using var request = new CancellationTokenSource();
        _request = request;
        _catalogFailed = false;
        var kind = SelectedKind;
        if (refresh) UpdateStatus();
        else ApplySearch();
        try
        {
            if (refresh || !_catalogs.ContainsKey(kind))
            {
                App.Logger.Information("Bedrock", $"开始获取基岩版列表: {kind}.");
                var rows = await BedrockCatalog.LoadAsync(kind, request.Token);
                request.Token.ThrowIfCancellationRequested();
                _catalogs[kind] = rows;
                App.Logger.Information("Bedrock", $"已获取基岩版列表: {kind}, 数量={rows.Count}.");
                ApplySearch();
            }

            if (refresh) LauncherToasts.Success(L("catalogRefreshed"));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or JsonException or TimeoutException or AggregateException)
        {
            if (!request.IsCancellationRequested)
            {
                App.Logger.Error("Bedrock", $"无法获取基岩版列表: {kind}.", error);
                _catalogFailed = true;
                LauncherToasts.Error(L("catalogFailed"));
            }
        }
        finally
        {
            if (ReferenceEquals(_request, request))
            {
                _request = null;
                UpdateStatus();
                UpdateInstall();
            }
        }
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (VersionsList is null) return;
        bool hasText = SearchBox.Text.Length > 0;
        SearchHint.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
        ClearSearchButton.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
        ApplySearch();
    }

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || SearchBox.Text.Length == 0) return;
        SearchBox.Clear();
        e.Handled = true;
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Clear();
        SearchBox.Focus();
    }

    private void ApplySearch()
    {
        string query = SearchBox.Text.Trim();
        SetValue(IsSearchingPropertyKey, query.Length > 0);
        var entries = _catalogs.GetValueOrDefault(SelectedKind) ?? [];
        var visible = entries.Where(entry => entry.GameVersion.ToString().Contains(query, StringComparison.Ordinal))
            .OrderBy(entry => entry.Preview)
            .ToArray();
        BedrockDownloadRow[] rows =
        [
            .. IsSearching ? [] : visible.DistinctBy(entry => entry.Preview).Select(entry => new BedrockDownloadRow(entry, IsLatest: true)),
            .. visible.Select(entry => new BedrockDownloadRow(entry))
        ];
        var view = new ListCollectionView(rows);
        view.GroupDescriptions?.Add(new PropertyGroupDescription(nameof(BedrockDownloadRow.GroupTitle)));
        VersionsList.ItemsSource = view;
        if (IsSearching && rows.Length > 0 && IsLoaded) VersionsList.ScrollIntoView(rows[0]);
        UpdateStatus();
        UpdateInstall();
    }

    private void UpdateStatus()
    {
        StatusText.Text = _request is not null ? L("loading")
            : _catalogFailed ? L("catalogFailed")
            : !_catalogs.TryGetValue(SelectedKind, out var entries) ? ""
            : entries.Count == 0 ? L("noCompatible")
            : VersionsList.Items.Count == 0 ? LocalizationManager.Get("versionCatalog.noMatches")
            : string.Format(L("versionCount"), IsSearching ? VersionsList.Items.Count : entries.Count);
    }

    private void GroupHeader_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Content: CollectionViewGroup group } button
            && group.Items.FirstOrDefault() is BedrockDownloadRow { IsLatest: true })
            button.IsChecked = true;
    }

    private void GroupHeader_Click(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { IsChecked: false, Content: CollectionViewGroup group }
            && VersionsList.SelectedItem is BedrockDownloadRow row && group.Items.Contains(row))
            VersionsList.SelectedItem = null;
    }

    private void Version_Changed(object sender, SelectionChangedEventArgs e) => UpdateInstall();
    private void UpdateInstall() => InstallButton.IsEnabled = !_confirming && !BedrockInstall.Busy && VersionsList.SelectedItem is BedrockDownloadRow;

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_confirming || BedrockInstall.Busy || VersionsList.SelectedItem is not BedrockDownloadRow row) return;
        _confirming = true;
        UpdateInstall();
        try
        {
            if (!await LauncherDialogs.ConfirmAsync(L("installButton"), string.Format(L("installConfirm"), row.VersionName, row.Channel))) return;
            var task = BedrockInstall.Start(row.Entry);
            LauncherToasts.Information(L("queued"));
            await task.Completion;
        }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            App.Logger.Error("Bedrock", "无法开始基岩版安装.", error);
            LauncherToasts.Error(L("installFailed"));
        }
        finally
        {
            _confirming = false;
            UpdateInstall();
        }
    }
}

internal sealed record BedrockDownloadRow(BedrockVersion Entry, bool IsLatest = false)
{
    public string VersionName => Entry.GameVersion.ToString();
    public string Channel => LocalizationManager.Get(Entry.Preview ? "bedrock.preview" : "bedrock.release");
    public string GroupTitle => IsLatest ? LocalizationManager.Get("versionCatalog.latestVersions") : Channel;
    public Geometry Icon => Entry.Preview ? LauncherIcons.VersionPreview : LauncherIcons.VersionRelease;

    public string Description => (IsLatest ? LocalizationManager.Get(Entry.Preview ? "bedrock.latestPreview" : "versionCatalog.latestRelease") : Channel) + " · " + (Entry.Kind == BedrockPackageKind.Gdk ? "GDK" : "UWP");
}
