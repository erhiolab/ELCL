using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Mods;
using ErhioLab.Craft.Launcher.Tasks;
using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Versions;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;

namespace ErhioLab.Craft.Launcher.Views.Download;

public partial class ModDownloadPage
{
    private readonly ModProjectKind _kind;
    private bool _ready;
    private bool _initialized;
    private bool _loading;
    private int _page;
    private CancellationTokenSource? _search;
    private ModBrowserContext? _context;
    private bool _explicitContext;
    private ModSearchPageCache? _pageCache;
    private ModSearchRequest? _cachedQuery;
    private CommunitySource _cachedSource;
    private CancellationTokenSource? _prefetch;
    private ModSearchRequest? _lastRequest;
    private ModSearchResult? _lastResult;
    internal event Action<ModProjectRow, ModBrowserContext>? ProjectSelected;

    public ModDownloadPage() : this(ModProjectKind.Mod) { }

    internal ModDownloadPage(ModProjectKind kind)
    {
        _kind = kind;
        InitializeComponent();
        if (_kind == ModProjectKind.Modpack) TargetPanel.Visibility = Visibility.Collapsed;
        if (_kind != ModProjectKind.Mod) QueryLabel.SetResourceReference(TextBlock.TextProperty, "I18n.community.name");
        SourcesBox.Placeholder = L("allSources");
        SourcesBox.SelectAllWhenEmpty = true;
        if (kind == ModProjectKind.Map)
        {
            SourcesBox.Visibility = Visibility.Collapsed;
            SourcesBox.SetOptions([(ModPlatform.CurseForge, "CurseForge")]);
            QueryLabel.SetResourceReference(TextBlock.TextProperty, "I18n.community.mapSearch");
        }
        else SourcesBox.SetOptions([(ModPlatform.CurseForge, "CurseForge"), (ModPlatform.Modrinth, "Modrinth")]);
        GameVersionBox.Placeholder = CommunityMods.L("gameVersion");
        GameVersionBox.AllowCustomValue = true;
        string[] versions = ["26.4.1", "26.4", "26.3", "26.2", "26.1.2", "1.21.11", "1.21.10", "1.21.8", "1.21.5", "1.21.4", "1.21.1", "1.21", "1.20.6", "1.20.4", "1.20.1", "1.19.4", "1.19.2", "1.18.2", "1.16.5", "1.12.2", "1.8.9", "1.7.10"];
        GameVersionBox.SetOptions(versions.Select(version => ((object)version, version)));
        LoaderBox.Placeholder = CommunityMods.L("loader");
        LoaderBox.Visibility = CommunityResourceCatalog.HasLoaderFilter(kind) ? Visibility.Visible : Visibility.Collapsed;
        LoaderBox.SetOptions(CommunityResourceCatalog.LoaderOptions(kind).Skip(1).Select(option => ((object)option.Value, option.Label)));
        CategoryBox.Placeholder = kind == ModProjectKind.Map ? L("mapTags") : CommunityMods.L("category");
        if (kind == ModProjectKind.Map)
            CategoryBox.SetResourceReference(System.Windows.Automation.AutomationProperties.NameProperty, "I18n.community.mapTags");
        CategoryBox.SetOptions((kind == ModProjectKind.Mod ? Categories() : CommunityResourceCatalog.Categories(kind))
            .Skip(1).Select(option => ((object)option.Category!, option.Label)));
        SortBox.SelectedIndex = 0;
        _ready = true;
    }

    private static string L(string key) => CommunityResourceCatalog.L(key);
    private string? _gameDirectory;
    private string? _launchPath;
    private static string? LaunchPath => App.Settings.IsBedrockSelected ? null : App.Settings.SelectedVersionPath;
    private int _generation;
    private CancellationTokenSource? _debounce;

    internal void SetContext(ModBrowserContext context) => ApplyTarget(context, true);

    private void ApplyTarget(ModBrowserContext context, bool manual)
    {
        _generation++;
        _quick?.Cancel();
        // 整合包仅用启动版本的来源记录检查更新, 不带入目标筛选.
        if (_kind == ModProjectKind.Modpack) context = context with { GameVersion = null, Loader = null };
        _context = context;
        _gameDirectory = ModpackInstallTasks.CurrentGameDirectory;
        _launchPath = LaunchPath;
        _explicitContext = manual;
        _ready = false;
        bool selected = context.VersionDirectory is not null;
        string? world = context.WorldDataPacksDirectory is { } packs ? Path.GetFileName(Path.GetDirectoryName(packs)) : null;
        TargetName.Text = selected ? Path.GetFileName(context.VersionDirectory) + (world is null ? "" : " / " + world) : L("chooseTarget");
        TargetName.Margin = new Thickness(0, 0, selected ? 24 : 0, 0);
        TargetButton.ToolTip = context.WorldDataPacksDirectory ?? context.VersionDirectory ?? L("selectTarget");
        ClearTarget.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
        if (selected) ApplyTargetFilters(context);
        else ResetFilters();
        _ready = true;
        _initialized = IsLoaded;
        if (IsLoaded) Refresh();
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        CommunityMods.Installed += OnInstalled;
        if (_context is null || _gameDirectory != ModpackInstallTasks.CurrentGameDirectory || (!_explicitContext && _launchPath != LaunchPath))
        {
            int generation = ++_generation;
            var context = await Task.Run(ModBrowserContext.Current);
            if (generation == _generation && IsLoaded)
            {
                ApplyTarget(context, false);
            }
            return;
        }
        if (!_initialized || _cachedSource != CommunityMods.Source)
        {
            _initialized = true;
            Refresh();
            return;
        }
        if (ResultsList.ItemsSource is ModProjectRow[] rows)
        {
            foreach (var row in rows) _ = row.EnrichAsync();
            CheckInstalled(rows);
        }
        if (_lastRequest is { } request && _lastResult is { } result) StartPrefetch(request, result);
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        _generation++;
        CommunityMods.Installed -= OnInstalled;
        _inspection?.Cancel();
        _quick?.Cancel();
        if (_debounce is not null || _loading) _initialized = false;
        _debounce?.Cancel();
        _search?.Cancel();
        CancelPrefetch();
        _pageCache?.CancelPending();
    }

    private async Task<T?> PickAsync<T>(string title, T[] items, T? selected, string? template = null) where T : class
    {
        if (Window.GetWindow(this) is not MainWindow window) return null;
        var list = new ListBox
        {
            ItemsSource = items,
            SelectedItem = selected ?? items[0],
            Style = (Style)FindResource("PixelScrollingListStyle"),
            ItemContainerStyle = (Style)FindResource("SelectableListRowStyle"),
            MaxHeight = 252
        };
        if (template is not null) list.ItemTemplate = (DataTemplate)FindResource(template);
        list.Loaded += (_, _) => list.ScrollIntoView(list.SelectedItem);
        return await window.ShowDialogAsync(L(title), "", LauncherDialogLevel.Information, true,
            LocalizationManager.Get("dialog.confirm"), body: list) ? list.SelectedItem as T : null;
    }

    private sealed record WorldChoice(string Name, string Directory)
    {
        public override string ToString() => $"{Name} · {Path.GetFileName(Directory)}";
    }

    private async Task<ModBrowserContext?> ChooseTargetAsync(bool onlyWorld = false)
    {
        string root = ModpackInstallTasks.CurrentGameDirectory;
        var context = _context;
        if (!onlyWorld || context?.VersionDirectory is null)
        {
            var versions = await Task.Run(() => LocalMinecraftVersionScanner.Scan(root).Where(version => version.IsValid)
                .Select(version => new LocalVersionPresentation(version)).ToArray());
            if (versions.Length == 0) throw new InvalidOperationException(L("noTarget"));
            var selected = await PickAsync("selectTarget", versions,
                versions.FirstOrDefault(item => item.Version.FolderPath == context?.VersionDirectory), "LocalVersionInfoTemplate");
            if (selected is null) return null;
            var version = selected.Version;
            context = new(version.GameVersion, CommunityMods.Loader(version.Loader), version.FolderPath);
        }
        if (_kind == ModProjectKind.DataPack)
        {
            var worlds = (await LocalMinecraftWorldManager.ScanAsync(Path.Combine(context.VersionDirectory!, "saves")))
                .Select(world => new WorldChoice(world.Name, world.DirectoryPath)).ToArray();
            if (worlds.Length == 0) throw new InvalidOperationException(L("noWorld"));
            var world = await PickAsync("selectWorld", worlds,
                worlds.FirstOrDefault(item => Path.Combine(item.Directory, "datapacks") == _context?.WorldDataPacksDirectory));
            if (world is null) return null;
            context = context with { WorldDataPacksDirectory = Path.Combine(world.Directory, "datapacks") };
        }
        return root == ModpackInstallTasks.CurrentGameDirectory && IsLoaded ? context : null;
    }

    private async void Target_Click(object sender, RoutedEventArgs e)
    {
        TargetButton.IsEnabled = false;
        try
        {
            if (await ChooseTargetAsync() is { } target) ApplyTarget(target, true);
        }
        catch (Exception error) { ReportError(error); }
        finally { TargetButton.IsEnabled = true; }
    }

    private void ClearTarget_Click(object sender, RoutedEventArgs e) => ApplyTarget(new(null, null, null), true);

    internal void Refresh()
    {
        _debounce?.Cancel();
        ResetPageCache();
        _page = 0;
        _ = SearchAsync();
    }

    private void Search_Click(object sender, RoutedEventArgs e) => Refresh();

    private void ApplyTargetFilters(ModBrowserContext? context)
    {
        GameVersionBox.Select(context?.GameVersion);
        if (GameVersionBox.Selected.FirstOrDefault() is { } current)
        {
            GameVersionBox.Options.Remove(current);
            GameVersionBox.Options.Insert(0, current);
        }
        LoaderBox.Select(CommunityResourceCatalog.HasLoaderFilter(_kind) ? context?.Loader : null);
    }

    private void ResetFilters()
    {
        QueryBox.Clear();
        SourcesBox.Select(null);
        CategoryBox.Select(null);
        SortBox.SelectedIndex = 0;
        ApplyTargetFilters(_context?.VersionDirectory is not null ? _context : null);
    }

    private void ResetFilters_Click(object sender, RoutedEventArgs e)
    {
        _ready = false;
        ResetFilters();
        _ready = true;
        Refresh();
    }

    private void Query_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Refresh();
    }

    private void Query_Changed(object sender, TextChangedEventArgs e)
    {
        QueryLabel.Visibility = QueryBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Filter_Changed(sender, e);
    }

    private async void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || !IsLoaded) return;
        _debounce?.Cancel();
        _search?.Cancel();
        _pageCache?.CancelPending();
        CancelPrefetch();
        using var delay = new CancellationTokenSource();
        _debounce = delay;
        try
        {
            await Task.Delay(330, delay.Token);
            _debounce = null;
            Refresh();
        }
        catch (OperationCanceledException) { }
        finally { if (_debounce == delay) _debounce = null; }
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        if (_debounce is null && !_loading && _page > 0)
        {
            _page--;
            _ = SearchAsync();
        }
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (_debounce is not null || _loading || _page >= 499 || !NextButton.IsEnabled) return;
        _page++;
        _ = SearchAsync();
    }

    private async Task SearchAsync()
    {
        if (!_ready) return;
        CancelPrefetch();
        _search?.Cancel();
        var cancellation = new CancellationTokenSource();
        _search = cancellation;
        _loading = true;
        SearchButton.IsEnabled = PreviousButton.IsEnabled = NextButton.IsEnabled = false;
        ResultsList.ItemsSource = null;
        EmptyText.Visibility = Visibility.Visible;
        EmptyText.Text = CommunityMods.L("loading");
        ResultStatus.Text = "";
        PageText.Text = string.Format(CommunityMods.L("page"), _page + 1);
        _inspection?.Cancel();
        _quick?.Cancel();
        var filters = new CommunityFilters(GameVersionBox.Selected.Select(item => (string)item.Tag).ToArray(),
            LoaderBox.Selected.Select(item => (string)item.Tag).ToArray(),
            CategoryBox.Selected.Select(item => (ModCategory)item.Tag).ToArray());
        string query = QueryBox.Text.Trim();
        ModPlatform platform = SourcesBox.Selected.Count() == 1 ? (ModPlatform)SourcesBox.Selected.First().Tag : ModPlatform.All;
        ModSortOrder sort = SortBox.SelectedIndex == 1 ? ModSortOrder.Downloads : ModSortOrder.Relevance;
        var queryRequest = new ModSearchRequest(query, platform, SortOrder: sort) { Kind = _kind };
        if (_pageCache is null || _cachedQuery != queryRequest || _cachedSource != CommunityMods.Source)
        {
            ResetPageCache();
            var client = CommunityMods.Client();
            _pageCache = new ModSearchPageCache((request, token) => filters.SearchAsync(client.SearchAsync, request, token));
            _cachedQuery = queryRequest;
            _cachedSource = CommunityMods.Source;
        }
        var cache = _pageCache;
        App.Logger.Information("Mods", $"查询社区资源: 类型={_kind}, 来源={platform}, 排序={sort}, 筛选组合={filters.Count}, 页={_page + 1}.");
        try
        {
            bool translate = _kind == ModProjectKind.Mod && CommunityMods.IsTranslationEnabled;
            string original = query;
            query = await Task.Run(() => McModTranslationClient.PrepareSearchQuery(original, translate), cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (translate && query.Any(character => character is >= '\u4e00' and <= '\u9fff'))
            {
                var translation = await CommunityMods.TranslationAsync(original).WaitAsync(cancellation.Token);
                if (translation is { EnglishName.Length: > 0 })
                    query = McModTranslationClient.PrepareSearchQuery(translation.EnglishName, false);
            }

            var request = queryRequest with { Query = query, Page = _page };
            var result = await cache.GetAsync(request).WaitAsync(cancellation.Token);
            if (!ReferenceEquals(_search, cancellation)) return;
            foreach (var failure in result.SourceErrors) App.Logger.Error("Mods", $"Mods 来源暂不可用: {failure.Key}.", failure.Value);
            var rows = result.Projects.Select(project => new ModProjectRow(project)).ToArray();
            ResultsList.ItemsSource = rows;
            CheckInstalled(rows);
            if (rows.Length > 0) ResultsList.ScrollIntoView(rows[0]);
            EmptyText.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = _kind == ModProjectKind.Mod ? CommunityMods.L("empty") : CommunityResourceCatalog.L("empty");
            ResultStatus.Text = result.FailedPlatforms.Count > 0
                ? string.Format(CommunityMods.L("partialFailure"), string.Join("、", result.FailedPlatforms))
                : filters.Count > 1 ? L("merged") : string.Format(CommunityMods.L("results"), result.Total);
            PreviousButton.IsEnabled = _page > 0;
            NextButton.IsEnabled = result.HasMore && _page < 499;
            foreach (var row in rows) _ = row.EnrichAsync();
            _lastRequest = request;
            _lastResult = result;
            if (IsLoaded) StartPrefetch(request, result);
            App.Logger.Information("Mods", $"Mods 查询完成: 条目={rows.Length}, 总数={result.Total}.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or JsonException or AggregateException or InvalidOperationException or KeyNotFoundException or FormatException or TaskCanceledException)
        {
            if (!ReferenceEquals(_search, cancellation)) return;
            EmptyText.Text = _kind == ModProjectKind.Mod ? CommunityMods.L("searchFailed") : CommunityResourceCatalog.L("searchFailed");
            App.Logger.Error("Mods", "Mods 查询失败.", error);
            LauncherToasts.Error(EmptyText.Text);
        }
        finally
        {
            if (ReferenceEquals(_search, cancellation))
            {
                _loading = false;
                SearchButton.IsEnabled = true;
                PreviousButton.IsEnabled = _page > 0;
            }

            cancellation.Dispose();
            if (ReferenceEquals(_search, cancellation)) _search = null;
        }
    }

    private void CancelPrefetch()
    {
        _prefetch?.Cancel();
        _prefetch = null;
    }

    private void ResetPageCache()
    {
        CancelPrefetch();
        _pageCache?.Dispose();
        _pageCache = null;
        _cachedQuery = null;
        _lastRequest = null;
        _lastResult = null;
    }

    private void StartPrefetch(ModSearchRequest request, ModSearchResult result)
    {
        CancelPrefetch();
        if (!result.HasMore || request.Page >= 499 || _pageCache is not { } cache) return;
        var cancellation = new CancellationTokenSource();
        _prefetch = cancellation;
        _ = PrefetchAsync(cache, request with { Page = request.Page + 1 }, cancellation);
    }

    private async Task PrefetchAsync(ModSearchPageCache cache, ModSearchRequest request, CancellationTokenSource cancellation)
    {
        var token = cancellation.Token;
        try
        {
            App.Logger.Information("Mods", $"开始预加载 Mods 第 {request.Page + 1} 页.");
            var result = await cache.GetAsync(request).WaitAsync(token);
            token.ThrowIfCancellationRequested();
            foreach (var failure in result.SourceErrors)
                App.Logger.Error("Mods", $"预加载 Mods 来源暂不可用: {failure.Key}.", failure.Value);
            await Parallel.ForEachAsync(result.Projects,
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token },
                async (project, assetToken) => await Task.WhenAll(CommunityMods.ImageAsync(project.Icon),
                    CommunityMods.TranslationAsync(project.Name, project)).WaitAsync(assetToken));
            App.Logger.Information("Mods", $"Mods 第 {request.Page + 1} 页预加载完成: {result.Projects.Count} 项.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            App.Logger.Information("Mods", $"Mods 第 {request.Page + 1} 页预加载已取消.");
        }
        catch (Exception error)
        {
            App.Logger.Error("Mods", $"Mods 第 {request.Page + 1} 页预加载失败, 翻页时重新尝试.", error);
        }
        finally
        {
            if (ReferenceEquals(_prefetch, cancellation)) _prefetch = null;
            cancellation.Dispose();
        }
    }

    private void Result_Click(object sender, MouseButtonEventArgs e)
    {
        for (var node = e.OriginalSource as DependencyObject; node is System.Windows.Media.Visual && node != ResultsList;
             node = System.Windows.Media.VisualTreeHelper.GetParent(node))
            if (node is Button) return;
        if (ResultsList.SelectedItem is ModProjectRow row && e.OriginalSource is DependencyObject source
            && ItemsControl.ContainerFromElement(ResultsList, source) is ListBoxItem)
            Open(row);
    }

    private void Result_KeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is Button) return;
        if (e.Key == Key.Enter && ResultsList.SelectedItem is ModProjectRow row)
        {
            e.Handled = true;
            Open(row);
        }
    }

    private void Open(ModProjectRow row)
    {
        string? version = GameVersionBox.Selected.Count() == 1 ? (string)GameVersionBox.Selected.First().Tag : null;
        string? loader = LoaderBox.Selected.Count() == 1 ? (string)LoaderBox.Selected.First().Tag : null;
        ProjectSelected?.Invoke(row, new ModBrowserContext(version, loader, _context?.VersionDirectory)
        {
            WorldDataPacksDirectory = _context?.WorldDataPacksDirectory
        });
    }

    private static CategoryOption[] Categories() =>
    [
        new(null, CommunityMods.L("all")),
        Category("adventure", "adventure", 422), Category("technology", "technology", 412), Category("magic", "magic", 419),
        Category("worldgen", "worldgen", 406), Category("biomes", "worldgen", 407), Category("structures", "worldgen", 409),
        Category("dimensions", "worldgen", 410), Category("mobs", "mobs", 411), Category("equipment", "equipment", 434),
        Category("food", "food", 436), Category("farming", "", 416), Category("storage", "storage", 420),
        Category("transportation", "transportation", 414), Category("energy", "technology", 417), Category("automation", "technology", 4843),
        Category("decoration", "decoration", 424), Category("optimization", "optimization", 6814), Category("utility", "utility", 5191),
        Category("library", "library", 421), Category("management", "management", 435), Category("map", "utility", 423),
        Category("ores", "worldgen", 408), Category("processing", "technology", 413), Category("transport", "transportation", 415),
        Category("genetics", "", 418), Category("redstone", "technology", 4558), Category("bugfixes", "optimization", 6821), Category("creative", "", 9026),
        new(new ModCategory("cursed", "cursed"), CommunityMods.L("category.cursed")),
        new(new ModCategory("economy", "economy"), CommunityMods.L("category.economy")),
        new(new ModCategory("gameMechanics", "game-mechanics"), CommunityMods.L("category.gameMechanics")),
        new(new ModCategory("minigame", "minigame"), CommunityMods.L("category.minigame")),
        new(new ModCategory("social", "social"), CommunityMods.L("category.social")), Category("misc", "", 425)
    ];

    private static CategoryOption Category(string key, string tag, int cf) => new(new ModCategory(key, tag, cf), CommunityMods.L("category." + key));
}

internal sealed record FilterOption(string Value, string Label)
{
    public override string ToString() => Label;
}

internal sealed record CategoryOption(ModCategory? Category, string Label)
{
    public override string ToString() => Label;
}
