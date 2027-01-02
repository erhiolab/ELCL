using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Icons;
using ErhioLab.Craft.Launcher.Mods;
using ErhioLab.Craft.Launcher.Navigation;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.SystemTools;

using Microsoft.Win32;

namespace ErhioLab.Craft.Launcher.Views.Launch;

public partial class VersionModsPage : IBackNavigation
{
    private string _directory = "";
    private ModBrowserContext _context = new(null, null, null);
    private CancellationTokenSource? _scan;
    private CancellationTokenSource? _lookup;
    private Task _scanWork = Task.CompletedTask;
    private ObservableCollection<LocalModRow> _rows = [];
    private bool _busy;
    private bool _refreshPending;
    private int _generation;
    private WindowsFileDropTarget? _windowsDrop;
    internal event Action<ModBrowserContext>? BrowseRequested;
    internal event Action<ModProjectRow, ModBrowserContext>? DetailsRequested;

    public VersionModsPage()
    {
        InitializeComponent();
        SelectionBar.EnableRequested += () => _ = ChangeAsync(SelectedRows(), true);
        SelectionBar.DisableRequested += () => _ = ChangeAsync(SelectedRows(), false);
        SelectionBar.DeleteRequested += () => _ = DeleteAsync(SelectedRows());
        SelectionBar.DeselectRequested += ModsList.UnselectAll;
        SelectionBar.AddAction("mods.update", () => UpdateMods(SelectedRows()),
            enabled: () => ModsList.SelectedItems.OfType<LocalModRow>().Any(row => row.Update is not null));
        SelectionBar.LocalInfoRequested += () =>
        {
            if (ModsList.SelectedItem is not LocalModRow row) return;
            _lookup?.Cancel();
            OpenLocalInfo(row);
        };
    }

    private sealed record PackRow(AutoModpackGroup Group, string Title, int Count)
    {
        public string CountLabel => string.Format(CommunityMods.L("packCount"), Count);
    }

    private AutoModpackGroup? _pack;
    private bool IsPack { get; set; }
    private bool ShowingPacks => IsPack && _pack is null;
    private string _packSearch = "";
    private string _localSearch = "";

    private void AutoTab_Click(object sender, RoutedEventArgs e)
    {
        if (ShowingPacks) return;
        SwitchSource(true, null);
    }

    private void OpenPack_Click(object sender, RoutedEventArgs e)
    {
        if (!ShowingPacks || sender is not Button { DataContext: PackRow row }) return;
        SwitchSource(true, row.Group);
    }

    private void BackToPacks_Click(object sender, RoutedEventArgs e) => SwitchSource(true, null);

    private void SwitchSource(bool browse, AutoModpackGroup? pack)
    {
        SetSource(browse, pack);
        _ = RefreshAsync();
    }

    private void SetSource(bool browse, AutoModpackGroup? pack)
    {
        if (IsPack == browse && _pack?.Key == pack?.Key)
        {
            _pack = pack;
            return;
        }
        if (ShowingPacks) _packSearch = SearchBox.Text;
        if (!IsPack) _localSearch = SearchBox.Text;
        IsPack = browse;
        _pack = pack;
        _lookup?.Cancel();
        ResetUpdates();
        DetailsReveal.IsExpanded = false;
        DetailsReveal.DataContext = null;
        _rows = [];
        ModsList.ItemsSource = null;
        PackList.ItemsSource = null;
        PackList.Visibility = ShowingPacks ? Visibility.Visible : Visibility.Collapsed;
        ModsList.Visibility = ShowingPacks ? Visibility.Collapsed : Visibility.Visible;
        PackHeader.Visibility = pack is null ? Visibility.Collapsed : Visibility.Visible;
        PackTitle.Text = pack?.Name ?? "";
        PackNotice.Text = CommunityMods.L(ShowingPacks ? "packListHint" : "packNotice");
        AutoTab.IsChecked = IsPack;
        SearchBox.ToolTip = CommunityMods.L(ShowingPacks ? "packSearch" : "localSearch");
        SearchBox.Text = ShowingPacks ? _packSearch : IsPack ? "" : _localSearch;
        ModsList.SelectionMode = IsPack ? SelectionMode.Single : SelectionMode.Extended;
        Management.Visibility = IsPack ? Visibility.Collapsed : Visibility.Visible;
        PackNotice.Visibility = IsPack ? Visibility.Visible : Visibility.Collapsed;
        UpdateWindowsDropTarget();
    }

    internal void SetContext(ModBrowserContext context)
    {
        _context = context;
        SetSource(false, null);
        _localSearch = _packSearch = "";
        AutoTab.Visibility = Visibility.Collapsed;
        ResetUpdates();
        _directory = Path.Combine(context.VersionDirectory!, "mods");
        _generation++;
        _scan?.Cancel();
        _lookup?.Cancel();
        DetailsReveal.IsExpanded = false;
        DetailsReveal.DataContext = null;
        _rows = [];
        ModsList.ItemsSource = null;
        SearchBox.Clear();
        if (IsLoaded) _ = RefreshAsync();
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        CommunityMods.Installed += Installed;
        UpdateWindowsDropTarget();
        await RefreshAsync();
    }

    private void Page_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e) => UpdateWindowsDropTarget();

    private void UpdateWindowsDropTarget()
    {
        if (IsPack || !IsLoaded || !IsVisible || !IsHitTestVisible)
        {
            _windowsDrop?.Dispose();
            _windowsDrop = null;
            return;
        }

        _windowsDrop ??= WindowsFileDropTarget.Attach(this, AcceptMods, FilesDropped, DropFailed, MainWindow.IsVersionFileDropAllowed);
        _windowsDrop?.SetEnabled(!_busy);
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        CommunityMods.Installed -= Installed;
        ResetUpdates();
        _scan?.Cancel();
        _lookup?.Cancel();
        DetailsReveal.IsExpanded = false;
        _windowsDrop?.Dispose();
        _windowsDrop = null;
    }

    private void Installed(string directory)
    {
        if (string.Equals(directory, _directory, StringComparison.OrdinalIgnoreCase)) _ = RefreshAsync();
    }

    internal Task RefreshAsync()
    {
        if (!_busy) return _scanWork = RefreshCoreAsync();
        _refreshPending = true;
        return Task.CompletedTask;
    }

    private async Task RefreshCoreAsync()
    {
        if (string.IsNullOrEmpty(_directory)) return;
        CancelUpdateCheck();
        _scan?.Cancel();
        var request = new CancellationTokenSource();
        _scan = request;
        EmptyText.Text = CommunityMods.L("loading");
        EmptyText.Visibility = Visibility.Visible;
        string directory = _directory;
        var context = _context;
        App.Logger.Information("Mods", $"扫描本地 Mods: {directory}.");
        try
        {
            bool browse = IsPack;
            string? key = _pack?.Key;
            var (groups, selectedPack, rows, summaries) = await Task.Run(() =>
            {
                string version = context.VersionDirectory!;
                List<AutoModpackGroup> packs;
                try
                {
                    packs = AutoModpackCatalog.Discover(version, request.Token);
                }
                catch (Exception error) when (Caching.CacheFileTree.IsFileSystemError(error))
                {
                    App.Logger.Error("Mods", "扫描 AutoModpack 整合包失败.", error);
                    if (browse) throw;
                    packs = [];
                }
                var selected = packs.Find(pack => pack.Key == key);
                if (browse && selected is null && packs.Count > 0)
                {
                    var counts = packs.Select(pack => AutoModpackCatalog.Files(version, pack, request.Token).Count()).ToArray();
                    return (packs, selected, Array.Empty<LocalModRow>(), counts);
                }
                var items = selected is null
                    ? LocalModManager.EnumerateFiles(directory, request.Token).Select(path => new LocalModRow(path)).ToArray()
                    : AutoModpackCatalog.Files(version, selected, request.Token)
                        .OrderBy(file => file.Name, StringComparer.CurrentCultureIgnoreCase)
                        .Select(file => new LocalModRow(file.Path, file.Name)).ToArray();
                return (packs, selected, items, Array.Empty<int>());
            }, request.Token);
            if (!ReferenceEquals(_scan, request)) return;
            AutoTab.Visibility = groups.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            AutoTab.Content = string.Format(CommunityMods.L("autoTab"), groups.Count);
            SetSource(browse && groups.Count > 0, selectedPack);
            if (IsPack)
            {
                var names = groups.CountBy(group => group.Name).ToDictionary();
                string Label(AutoModpackGroup group)
                {
                    string name = group.Name.Length == 0 ? "AutoModpack" : group.Name;
                    if (names[group.Name] > 1) name += " · " + Path.GetFileName(group.Key);
                    return group.Current ? string.Format(CommunityMods.L("currentPack"), name) : name;
                }
                if (ShowingPacks)
                {
                    PackList.ItemsSource = groups.Select((group, i) => new PackRow(group, Label(group), summaries[i])).ToArray();
                    ApplyFilter();
                    App.Logger.Information("Mods", $"已列出 AutoModpack 整合包: {groups.Count} 个.");
                    return;
                }
                PackTitle.Text = string.Format(CommunityMods.L("packTitle"), Label(selectedPack!), rows.Length);
            }
            string? previousDetails = DetailsReveal.IsExpanded ? (DetailsReveal.DataContext as LocalModRow)?.Mod.Path : null;
            _rows = new(rows);
            ModsList.ItemsSource = _rows;
            RefreshUpdateFilter();
            if (previousDetails is not null && FindVisibleRow(previousDetails) is { } selected) OpenLocalInfo(selected);
            App.Logger.Information("Mods", $"本地 Mods 文件已列出: {rows.Length} 项, 开始后台读取详情.");
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background, request.Token);
            var pending = Channel.CreateUnbounded<LocalModRow>();
            var enrichment = Task.WhenAll(EnrichRowsAsync(pending.Reader, request), EnrichRowsAsync(pending.Reader, request));
            try
            {
                await Parallel.ForEachAsync(rows, new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = request.Token }, async (row, token) =>
                {
                    LocalModInfo metadata;
                    ImageSource? icon = null;
                    try
                    {
                        var info = await row.ReadMetadataAsync(token);
                        if (info is null) return;
                        metadata = info;
                        icon = CommunityMods.Decode(metadata.Icon);
                    }
                    catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException or NotSupportedException)
                    {
                        metadata = row.Mod with { Error = error.Message };
                        App.Logger.Error("Mods", $"读取 Mods 文件失败: {row.Mod.FileName}.", error);
                    }

                    var cached = selectedPack is not null ? null : await ModUpdateCache.ReadAsync(context, metadata, token);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (!ReferenceEquals(_scan, request) || row.IsDeleted) return;
                        row.SetMetadata(metadata, icon);
                        row.SetUpdate(cached);
                        if (cached is not null && ModsList.SelectedItems.Contains(row)) RefreshSelectionBar();
                        if (SearchBox.Text.Trim().Length > 0) ApplyFilter();
                        if (selectedPack is null) pending.Writer.TryWrite(row);
                    }, DispatcherPriority.Background, token);
                });
                request.Token.ThrowIfCancellationRequested();
                RefreshUpdateFilter();
                _ = CheckUpdatesAsync();
                App.Logger.Information("Mods", $"本地 Mods 详情读取完成: {rows.Length} 项, 无法解析={rows.Count(row => row.Mod.Error is not null)}.");
            }
            finally
            {
                pending.Writer.TryComplete();
                await enrichment;
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            App.Logger.Error("Mods", "扫描本地 Mods 失败.", error);
            EmptyText.Text = CommunityMods.L("scanFailed");
            LauncherToasts.Error(CommunityMods.L("scanFailed"));
        }
        finally
        {
            if (ReferenceEquals(_scan, request)) _scan = null;
            request.Dispose();
        }
    }

    private async Task EnrichRowsAsync(ChannelReader<LocalModRow> reader, CancellationTokenSource request)
    {
        await foreach (var row in reader.ReadAllAsync(request.Token))
        {
            request.Token.ThrowIfCancellationRequested();
            if (row.IsDeleted) continue;
            try
            {
                await row.EnrichAsync().WaitAsync(request.Token);
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or TaskCanceledException)
            {
                App.Logger.Error("Mods", $"补充 Mods 来源信息失败: {row.Mod.FileName}.", error);
            }

            if (!row.IsDeleted && ReferenceEquals(_scan, request) && IsLoaded && SearchBox.Text.Trim().Length > 0) ApplyFilter();
        }
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (ModsList is not null) ApplyFilter();
    }

    private void ApplyFilter()
    {
        string query = SearchBox.Text.Trim();
        if (ShowingPacks)
        {
            var packs = CollectionViewSource.GetDefaultView(PackList.ItemsSource);
            if (packs is null) return;
            packs.Filter = item => item is PackRow row && row.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            EmptyText.Text = CommunityMods.L("noMatchingPacks");
            EmptyText.Visibility = PackList.Items.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        var view = CollectionViewSource.GetDefaultView(ModsList.ItemsSource);
        bool onlyUpdates = UpdatesOnly.IsChecked == true;
        if (view is not null) view.Filter = item => item is LocalModRow row && (!onlyUpdates || row.Update is not null)
            && (query.Length == 0 || row.SearchText.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        UpdateEmptyState();
    }

    private void UpdateEmptyState()
    {
        EmptyText.Text = CommunityMods.L(_rows.Count == 0 ? (IsPack ? "emptyPack" : "noLocalMods") : "noMatchingMods");
        EmptyText.Visibility = ModsList.Items.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        if (!IsPack) BrowseRequested?.Invoke(_context);
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (IsPack) return;
        try
        {
            Directory.CreateDirectory(_directory);
            CommunityMods.Open(_directory);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            App.Logger.Error("Mods", "打开 Mods 文件夹失败.", error);
            LauncherToasts.Error(CommunityMods.L("openFailed"));
        }
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (!IsPack) ModsList.SelectAll();
    }

    private void Selection_Changed(object sender, SelectionChangedEventArgs e)
    {
        int count = ModsList.SelectedItems.Count;
        RefreshSelectionBar();
        if (DetailsReveal is not null && (count != 1 || !ReferenceEquals(DetailsReveal.DataContext, ModsList.SelectedItem)))
            DetailsReveal.IsExpanded = false;
    }

    private void RefreshSelectionBar()
    {
        int count = ModsList.SelectedItems.Count;
        SelectionBar?.UpdateSelection(count, string.Format(CommunityMods.L("selected"), count), readOnly: IsPack);
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (IsPack) return;
        OpenFileDialog picker = new() { Title = CommunityMods.L("installFromFile"), Filter = CommunityMods.L("fileFilter"), Multiselect = true };
        if (picker.ShowDialog(Window.GetWindow(this)) == true) await ImportAsync(picker.FileNames);
    }

    private static bool AcceptMods(string[] files) => files.Length > 0 && files.All(path =>
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        string name = path;
        if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".disable", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name);
        return name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".litemod", StringComparison.OrdinalIgnoreCase);
    });

    private void FilesDropped(string[] files)
    {
        if (IsPack || _busy || string.IsNullOrEmpty(_directory))
        {
            App.Logger.Warning("Mods", $"忽略 Mods 拖入: 正在处理={_busy}, 已选择目录={!string.IsNullOrEmpty(_directory)}, 文件数={files.Length}.");
            return;
        }

        if (!AcceptMods(files))
        {
            App.Logger.Warning("Mods", $"拖入的文件不是支持的 Mods 文件: 文件数={files.Length}.");
            LauncherToasts.Error(CommunityMods.L("dropUnsupported"));
            return;
        }

        App.Logger.Information("Mods", $"开始导入拖入的 Mods: 文件数={files.Length}, 目录={_directory}.");
        _ = ImportAsync(files);
    }

    private static void DropFailed(Exception error)
    {
        App.Logger.Error("Mods", "Mods 拖入失败.", error);
        LauncherToasts.Error(CommunityMods.L("dropFailed"));
    }

    private Task ImportAsync(string[] files)
    {
        if (files.Length == 0) return Task.CompletedTask;
        int added = 0;
        return OperateAsync("import", async (directory, _) =>
        {
            var installed = await LocalModManager.InstallAsync(directory, files);
            added = installed.Count;
        }, () => string.Format(CommunityMods.L("importComplete"), added), notifyProgress: false);
    }

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        if (IsPack) return;
        if (sender is Button { Tag: LocalModRow row }) CommunityMods.Open(row.Mod.Path, reveal: true);
    }

    private async void Details_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LocalModRow row }) await DetailsAsync(row);
    }

    private async void Mod_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject element && FindButton(element) is null && ModsList.SelectedItem is LocalModRow row) await DetailsAsync(row);
    }

    private static Button? FindButton(DependencyObject? element)
    {
        while (element is not null)
        {
            if (element is Button button) return button;
            element = VisualTreeHelper.GetParent(element);
        }

        return null;
    }

    private async Task DetailsAsync(LocalModRow row)
    {
        if (_busy || _lookup is not null || row.IsParsing || !_rows.Contains(row)) return;
        using var request = new CancellationTokenSource();
        _lookup = request;
        var context = row.IsPackFile ? _context with { ReadOnlyDetails = true } : _context;
        LauncherToasts.Information(CommunityMods.L("identifying"));
        App.Logger.Information("Mods", $"查询本地 Mods 来源: {row.Mod.FileName}.");
        try
        {
            var project = row.Project ?? await CommunityMods.IdentifyAsync(row.Mod).WaitAsync(request.Token);
            if (!CanPresentLookup(request.Token)) return;
            if (project is not null)
            {
                DetailsRequested?.Invoke(new ModProjectRow(project), context);
                App.Logger.Information("Mods", $"已打开 Mods 在线详情: {row.Mod.FileName}, 来源={project.Platform}.");
            }
            else
            {
                App.Logger.Information("Mods", $"未找到 Mods 来源: {row.Mod.FileName}.");
                OpenLocalFallback(row);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or JsonException
            or InvalidOperationException or KeyNotFoundException or FormatException or OperationCanceledException or UnauthorizedAccessException)
        {
            App.Logger.Error("Mods", "识别本地 Mods 失败.", error);
            if (CanPresentLookup(request.Token)) OpenLocalFallback(row);
        }
        finally
        {
            _lookup = null;
        }
    }

    private bool CanPresentLookup(CancellationToken token) => !token.IsCancellationRequested && !_busy && IsLoaded && IsVisible && IsHitTestVisible;

    private LocalModRow? FindVisibleRow(string path) => ModsList.Items.OfType<LocalModRow>().FirstOrDefault(row =>
        string.Equals(row.Mod.Path, path, StringComparison.OrdinalIgnoreCase));

    private void OpenLocalFallback(LocalModRow requested)
    {
        if (FindVisibleRow(requested.Mod.Path) is not { } current) return;
        OpenLocalInfo(current);
        LauncherToasts.Error(CommunityMods.L("identifyFailed"));
    }

    private void OpenLocalInfo(LocalModRow row)
    {
        ModsList.SelectedItem = row;
        DetailsReveal.DataContext = row;
        DetailsReveal.IsExpanded = true;
    }

    private void CloseDetails_Click(object sender, RoutedEventArgs e) => DetailsReveal.IsExpanded = false;

    bool IBackNavigation.TryGoBack()
    {
        if (BackNavigation.TryCollapse(DetailsReveal)) return true;
        if (!IsPack) return false;
        SwitchSource(!ShowingPacks, null);
        return true;
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LocalModRow row }) await ChangeAsync([row], !row.Mod.Enabled);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LocalModRow row }) await DeleteAsync([row]);
    }

    private LocalModRow[] SelectedRows() => ModsList.SelectedItems.Cast<LocalModRow>().ToArray();

    private Task ChangeAsync(LocalModRow[] rows, bool enabled) => OperateAsync(enabled ? "enable" : "disable", (directory, errors) =>
    {
        foreach (var row in rows)
        {
            if (row.IsPackFile) continue;
            try
            {
                LocalModManager.SetEnabled(directory, row.Mod.Path, enabled);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                errors.Add(error);
            }
        }

        return Task.CompletedTask;
    });

    private async Task DeleteAsync(LocalModRow[] rows)
    {
        var source = _rows;
        if (IsPack || _busy || rows.Any(row => row.IsPackFile) || rows.Length == 0 || !await LauncherDialogs.ConfirmAsync(CommunityMods.L("delete"), string.Format(CommunityMods.L("deleteConfirm"), rows.Length))) return;
        if (!IsLoaded || !ReferenceEquals(source, _rows)) return;
        await OperateAsync("delete", async (directory, errors) =>
        {
            foreach (var row in rows)
                try
                {
                    await row.DeleteAsync(directory);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
                {
                    errors.Add(error);
                }
        }, updateList: () =>
        {
            if (!ReferenceEquals(source, _rows)) return;
            foreach (var row in rows)
                if (row.IsDeleted) source.Remove(row);
            RefreshUpdateFilter();
        });
    }

    private async Task OperateAsync(string action, Func<string, List<Exception>, Task> operation,
        Func<string>? completionMessage = null, bool notifyProgress = true, Action? updateList = null)
    {
        if (IsPack || _busy || string.IsNullOrEmpty(_directory)) return;
        _busy = true;
        AutoTab.IsEnabled = false;
        _windowsDrop?.SetEnabled(false);
        if (updateList is null) IsEnabled = false;
        _lookup?.Cancel();
        string directory = _directory;
        int generation = _generation;
        App.Logger.Information("Mods", $"开始 Mods 操作: {action}, 目录={directory}.");
        if (notifyProgress) LauncherToasts.Information(CommunityMods.L("operating"));
        try
        {
            if (updateList is null)
            {
                _scan?.Cancel();
                await _scanWork;
            }
            if (App.Tasks.Tasks.Any(task => task.IsActive && string.Equals(task.TargetPath, directory, StringComparison.OrdinalIgnoreCase))) throw new IOException(CommunityMods.L("installBusy"));
            List<Exception> errors = [];
            await Task.Run(() => operation(directory, errors));
            if (errors.Count > 0) throw new AggregateException(errors);
            string message = completionMessage?.Invoke() ?? CommunityMods.L("operationComplete");
            App.Logger.Information("Mods", $"Mods 操作完成: {action}. {message}");
            LauncherToasts.Success(message);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or AggregateException)
        {
            App.Logger.Error("Mods", $"Mods 操作失败: {action}.", error);
            LauncherToasts.Error(string.Format(CommunityMods.L("operationFailed"), error.Message));
        }
        finally
        {
            _busy = false;
            AutoTab.IsEnabled = true;
            if (updateList is null) IsEnabled = true;
            _windowsDrop?.SetEnabled(true);
            bool refresh = _refreshPending || (generation == _generation && updateList is null);
            _refreshPending = false;
            if (IsLoaded && refresh) await RefreshAsync();
            else if (IsLoaded && generation == _generation) updateList?.Invoke();
        }
    }
}

public sealed class LocalModRow : INotifyPropertyChanged
{
    // 同一文件读取期间不能删除, 其他行仍可继续加载.
    private readonly SemaphoreSlim _fileAccess = new(1, 1);
    internal bool IsDeleted => _deleted;
    private volatile bool _deleted;

    internal async Task<LocalModInfo?> ReadMetadataAsync(CancellationToken token)
    {
        await _fileAccess.WaitAsync(token);
        try
        {
            if (_deleted) return null;
            var metadata = await LocalModManager.ReadAsync(Mod.Path, token);
            if (_packFileName is null) return metadata;
            return metadata with
            {
                FileName = _packFileName,
                Name = metadata.Name == metadata.FileName ? _packFileName : metadata.Name
            };
        }
        finally
        {
            _fileAccess.Release();
        }
    }

    internal async Task DeleteAsync(string directory)
    {
        await _fileAccess.WaitAsync();
        try
        {
            LocalModManager.Delete(directory, Mod.Path);
            _deleted = true;
        }
        finally
        {
            _fileAccess.Release();
        }
    }

    internal LocalModInfo Mod { get; private set; }
    internal ModDownloadItem? Update { get; private set; }
    public Visibility UpdateVisibility => Update is null ? Visibility.Collapsed : Visibility.Visible;
    private string TargetVersion => Update?.File.VersionNumber ?? (string.IsNullOrWhiteSpace(Update?.File.Name) ? Update?.File.FileName ?? "" : Update.File.Name);
    public string UpdateLabel => Update is null ? "" : string.Format(CommunityMods.L("updateTo"), TargetVersion);
    public string UpdateDescription => Update is null ? "" : string.Format(CommunityMods.L("updateDescription"),
        Mod.Version ?? Mod.FileName, TargetVersion, Update.Project.Platform, Update.File.Published);

    internal void SetUpdate(ModDownloadItem? update)
    {
        if (Update == update) return;
        Update = update;
        foreach (string property in new[] { nameof(UpdateVisibility), nameof(UpdateLabel), nameof(UpdateDescription) })
            PropertyChanged?.Invoke(this, new(property));
    }
    public bool IsParsing { get; private set; }
    public bool CanViewDetails => !IsParsing;
    private string? _translated;
    internal ModProject? Project { get; private set; }
    private string DisplayName => (CommunityMods.IsTranslationEnabled ? _translated : null) ?? Project?.Name ?? Mod.Name;
    private bool FileNameFirst => App.Settings.ModListPresentation == ModListPresentation.FileNameFirst;
    private string OriginalName => Project?.Name ?? Mod.Name;
    private string Description => (string.IsNullOrWhiteSpace(Mod.Description) ? Project?.Summary ?? "" : Mod.Description).ReplaceLineEndings(" ");
    public string Title => FileNameFirst ? Mod.FileName : DisplayName;
    public string Name => Title;
    public string LocalName => Mod.Name;
    public string LocalDescription => IsParsing ? CommunityMods.L("readingDetails")
        : string.IsNullOrWhiteSpace(Mod.Description) ? CommunityMods.L("localDescriptionMissing") : Mod.Description;
    public string LocalDetails => string.Format(CommunityMods.L("localDetails"), Mod.Version ?? CommunityMods.L("unknown"), Mod.FileName,
        Mod.ModIds.Count == 0 ? CommunityMods.L("unknown") : string.Join(", ", Mod.ModIds),
        Mod.Loaders.Count == 0 ? CommunityMods.L("unknown") : string.Join(", ", Mod.Loaders.Select(ModPresentation.LoaderName)));
    public string LocalError => Mod.Error ?? "";
    public string OriginalNameLabel => FileNameFirst || OriginalName == DisplayName ? "" : "  |  " + OriginalName;
    public string VersionLabel => string.IsNullOrWhiteSpace(Mod.Version) ? "" : "  |  " + Mod.Version;
    public string HeadingToolTip => string.Join(" | ", new[] { Title, FileNameFirst || OriginalName == DisplayName ? "" : OriginalName, Mod.Version }.Where(value => !string.IsNullOrWhiteSpace(value)));
    public string Subtitle => string.Join(" · ", new[] { FileNameFirst ? DisplayName : Mod.FileName, Description }.Where(value => value.Length > 0));
    public string Summary => Subtitle;

    public IReadOnlyList<string> CategoryLabels =>
        (IsParsing ? new[] { CommunityMods.L("readingDetails") } : Mod.Error is not null ? new[] { CommunityMods.L("malformedLabel") } : Array.Empty<string>())
        .Concat(Mod.Enabled ? [] : new[] { CommunityMods.L("disabled") })
        .Concat(Mod.Loaders.Select(ModPresentation.LoaderName))
        .Concat((Project?.Categories ?? []).Select(ModPresentation.CategoryName))
        .Distinct().Take(3).ToArray();

    public string ToolTip => Mod.Error is null ? string.Join(Environment.NewLine, new[] { HeadingToolTip, string.Join(" / ", CategoryLabels), Summary }) : string.Format(CommunityMods.L("malformed"), Mod.Error);
    public string SearchText => string.Join(" ", new[] { DisplayName, OriginalName, Mod.FileName, Mod.Version, Description, string.Join(" ", CategoryLabels) });
    public Geometry StatusIcon => Mod.Error is not null ? LauncherIcons.Error : Mod.Enabled ? LauncherIcons.ModsAndResources : LauncherIcons.Disable;
    public Geometry ToggleIcon => Mod.Enabled ? LauncherIcons.Disable : LauncherIcons.Check;
    public string ToggleLabel => CommunityMods.L(Mod.Enabled ? "disable" : "enable");
    public double IconOpacity => Mod.Enabled ? 1 : 0.4;
    public ImageSource? Icon { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    internal LocalModRow(LocalModInfo mod) => Mod = mod;

    private readonly string? _packFileName;
    internal bool IsPackFile => _packFileName is not null;
    public Visibility ManagementVisibility => IsPackFile ? Visibility.Collapsed : Visibility.Visible;

    internal LocalModRow(string path, string? packFileName = null) : this(new LocalModInfo(path,
        packFileName ?? Path.GetFileName(path), packFileName ?? Path.GetFileName(path), null, "", [], [],
        !path.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".disable", StringComparison.OrdinalIgnoreCase), "", 0))
    {
        _packFileName = packFileName;
        IsParsing = true;
    }

    internal void SetMetadata(LocalModInfo metadata, ImageSource? icon = null)
    {
        Mod = metadata;
        Icon = icon;
        IsParsing = false;
        NotifyNames();
        foreach (string property in new[] { nameof(Icon), nameof(IsParsing), nameof(CanViewDetails), nameof(StatusIcon), nameof(ToggleIcon), nameof(ToggleLabel), nameof(IconOpacity), nameof(LocalName), nameof(LocalDescription), nameof(LocalDetails), nameof(LocalError) }) PropertyChanged?.Invoke(this, new(property));
    }

    internal async Task EnrichAsync()
    {
        Icon ??= await Task.Run(() => CommunityMods.Decode(Mod.Icon));
        PropertyChanged?.Invoke(this, new(nameof(Icon)));
        if (Mod.Error is not null) return;
        if (Icon is null) Project = await CommunityMods.IdentifyAsync(Mod);
        if (Project is not null)
        {
            NotifyNames();
            await EnrichProjectAsync();
            return;
        }

        var translation = await CommunityMods.TranslationAsync(Mod.Name);
        _translated = translation is { ChineseName.Length: > 0 } ? translation.ChineseName : null;
        NotifyNames();
        Project = await CommunityMods.IdentifyAsync(Mod);
        if (Project is not null) await EnrichProjectAsync();
    }

    private async Task EnrichProjectAsync()
    {
        if (Project is not { } project) return;
        var translationTask = CommunityMods.TranslationAsync(project.Name, project);
        Icon ??= await CommunityMods.ImageAsync(project.Icon);
        PropertyChanged?.Invoke(this, new(nameof(Icon)));
        var translation = await translationTask;
        if (translation is { ChineseName.Length: > 0 }) _translated = translation.ChineseName;
        NotifyNames();
    }

    private void NotifyNames()
    {
        foreach (string property in new[] { nameof(Title), nameof(Name), nameof(OriginalNameLabel), nameof(VersionLabel), nameof(HeadingToolTip), nameof(Subtitle), nameof(Summary), nameof(CategoryLabels), nameof(ToolTip), nameof(SearchText) }) PropertyChanged?.Invoke(this, new(property));
    }
}
