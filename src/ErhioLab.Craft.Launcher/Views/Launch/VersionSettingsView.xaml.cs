using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Icons;
using ErhioLab.Craft.Launcher.Mods;
using ErhioLab.Craft.Launcher.Views.Download;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Navigation;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Versions;
using ErhioLab.Craft.Launcher.Views.Shared;
using ErhioLab.Craft.Launcher.Views.Settings;

using Microsoft.Win32;

namespace ErhioLab.Craft.Launcher.Views.Launch;

public partial class VersionSettingsView
{
    internal FrameworkElement Sidebar => SidebarHost;
    internal LocalMinecraftVersion? Version { get; private set; }
    private string _gameDirectory = "";
    private int _generation;
    private readonly Lazy<LaunchSettingsPage> _launchSettingsPage;
    private readonly Lazy<VersionLogsPage> _logsPage;
    private readonly Lazy<VersionModsPage> _modsPage;
    private readonly Lazy<VersionPacksPage> _resourcePacksPage;
    private readonly Lazy<VersionPacksPage> _shaderPacksPage;
    private readonly Lazy<VersionWorldsPage> _worldsPage;
    private readonly Lazy<VersionServersPage> _serversPage;
    private readonly Lazy<VersionPacksPage> _dataPacksPage;
    private readonly Lazy<VersionExportPage> _exportPage;
    private readonly AnimatedPageHost _pageHost;
    private readonly Stack<FrameworkElement> _modHistory = new();
    private CancellationTokenSource? _loaderEditPending;
    private VanillaVersionDetailsPage? _loaderEditPage;
    internal event Action? BackRequested;

    public VersionSettingsView()
    {
        InitializeComponent();
        ViewLayout.Children.Remove(SidebarHost);
        PageHost.Content = null;
        _pageHost = new AnimatedPageHost(OverviewPage);
        PageHost.Content = _pageHost;
        _launchSettingsPage = new(() => new LaunchSettingsPage());
        _logsPage = Deferred(() => new VersionLogsPage(), (page, version) => page.SetVersionDirectory(version.FolderPath));
        _exportPage = Deferred(() => new VersionExportPage(), (page, version) => page.SetContext(_gameDirectory, version));
        _modsPage = Deferred(() =>
        {
            var page = new VersionModsPage();
            page.BrowseRequested += context => OpenCommunityBrowser(ModProjectKind.Mod, context, page);
            page.DetailsRequested += (row, context) => OpenModDetails(row, context, page);
            return page;
        }, (page, version) => page.SetContext(new ModBrowserContext(version.GameVersion, CommunityMods.Loader(version.Loader), version.FolderPath)));
        _resourcePacksPage = Packs(MinecraftPackKind.ResourcePack);
        _shaderPacksPage = Packs(MinecraftPackKind.ShaderPack);
        _dataPacksPage = new(() =>
        {
            var page = new VersionPacksPage(MinecraftPackKind.DataPack);
            ConnectPacksPage(page);
            page.BackRequested += () => CloseModPage();
            return page;
        });
        _worldsPage = Deferred(() =>
        {
            var page = new VersionWorldsPage();
            page.DataPacksRequested += world =>
            {
                if (Version is not { } version) return;
                _dataPacksPage.Value.SetWorldContext(_gameDirectory, version, world);
                _modHistory.Push(page);
                _pageHost.Navigate(_dataPacksPage.Value);
            };
            page.ChunkEditorRequested += world =>
            {
                if (Version is not { } version) return;
                var editor = new WorldChunkEditorPage(Path.Combine(version.FolderPath, "saves"), world,
                    (dimension, chunks) => page.RemoveChunksAsync(version, world, dimension, chunks));
                editor.BackRequested += () => CloseModPage();
                _modHistory.Push(page);
                _pageHost.Navigate(editor);
            };
            page.QuickPlayRequested += world => Version is { } version
                ? App.GameLauncher.StartWorldAsync(_gameDirectory, version, world) : Task.CompletedTask;
            return page;
        }, (page, version) => page.SetVersion(version));
        _serversPage = Deferred(() =>
        {
            var page = new VersionServersPage();
            page.JoinRequested += address => Version is { } version
                ? App.GameLauncher.StartServerAsync(_gameDirectory, version, address) : Task.CompletedTask;
            return page;
        }, (page, version) => page.SetVersion(version));
        Unloaded += (_, _) =>
        {
            if (_pageHost.CurrentPage is LaunchSettingsPage launch) launch.FlushPendingChanges();
            CloseLoaderEdit();
        };
        LocalizationManager.Changed += (_, _) => RefreshSummary();
    }

    private readonly List<Action<LocalMinecraftVersion>> _updates = [];

    // 未打开的页面不创建控件, 首次访问读取最新上下文. 已打开的页面随版本同步.
    private Lazy<T> Deferred<T>(Func<T> create, Action<T, LocalMinecraftVersion> update)
    {
        var lazy = new Lazy<T>(() =>
        {
            var page = create();
            if (Version is { } version) update(page, version);
            return page;
        });
        _updates.Add(version =>
        {
            if (lazy.IsValueCreated) update(lazy.Value, version);
        });
        return lazy;
    }

    private Lazy<VersionPacksPage> Packs(MinecraftPackKind kind) => Deferred(() =>
    {
        var page = new VersionPacksPage(kind);
        ConnectPacksPage(page);
        return page;
    }, (page, version) => page.SetContext(_gameDirectory, version));

    private void ConnectPacksPage(VersionPacksPage page)
    {
        page.BrowseRequested += (kind, context) => OpenCommunityBrowser(kind, context, page);
        page.DetailsRequested += (row, context) => OpenModDetails(row, context, page);
    }

    private void OpenCommunityBrowser(ModProjectKind kind, ModBrowserContext context, FrameworkElement parent)
    {
        var browser = new ModDownloadPage(kind);
        browser.SetContext(context);
        browser.ProjectSelected += (row, selectedContext) => OpenModDetails(row, selectedContext, browser);
        _modHistory.Push(parent);
        _pageHost.Navigate(browser);
    }

    private void OpenModDetails(ModProjectRow row, ModBrowserContext context, FrameworkElement parent)
    {
        var details = new ModDetailsPage(row, context);
        details.BackRequested += () => CloseModPage();
        details.ProjectRequested += (project, selectedContext) => OpenModDetails(project, selectedContext, details);
        _modHistory.Push(parent);
        _pageHost.Navigate(details);
    }

    private void RefreshSidebar()
    {
        List<(SectionSidebarItem Item, Func<FrameworkElement> Page, Func<Task>? Action)> routes = [];
        void Add(string key, System.Windows.Media.Geometry icon, Func<FrameworkElement> page, Func<Task>? refresh = null, string? tooltip = null) =>
            routes.Add((new SectionSidebarItem(key, icon, CanRefresh: refresh is not null,
                ActionToolTipKey: refresh is null ? null : tooltip ?? "versionSettings.refreshList"), page, refresh));

        Add("versionSettings.overview", LauncherIcons.VersionRelease, () => OverviewPage);
        routes.Add((new SectionSidebarItem("versionSettings.settings", LauncherIcons.Settings, CanReset: true,
            ActionToolTipKey: "versionLaunch.reset"), () => _launchSettingsPage.Value, ConfirmVersionResetAsync));
        if (Version is { } current && CommunityMods.HasLoader(current))
            Add("mods.manage", LauncherIcons.ModsAndResources, () => _modsPage.Value, () => _modsPage.Value.RefreshAsync());
        Add("community.resourcePacks", LauncherIcons.Image, () => _resourcePacksPage.Value, () => _resourcePacksPage.Value.RefreshAsync());
        Add("community.shaderPacks", LauncherIcons.DayTheme, () => _shaderPacksPage.Value, () => _shaderPacksPage.Value.RefreshAsync());
        Add("worlds.title", LauncherIcons.Globe, () => _worldsPage.Value, () => _pageHost.CurrentPage switch
        {
            WorldChunkEditorPage editor => editor.RefreshAsync(),
            VersionPacksPage packs when _dataPacksPage.IsValueCreated && ReferenceEquals(packs, _dataPacksPage.Value) => packs.RefreshAsync(),
            _ => _worldsPage.Value.RefreshAsync()
        });
        Add("servers.title", LauncherIcons.Server, () => _serversPage.Value, () => _serversPage.Value.RefreshAsync());
        Add("versionLogs.title", LauncherIcons.Document, () => _logsPage.Value, () => _logsPage.Value.RefreshAsync(notify: true));
        Add("packExport.title", LauncherIcons.Toolbox, () => _exportPage.Value, () => _exportPage.Value.RefreshAsync(), "packExport.rescan");

        var byItem = routes.ToDictionary(route => route.Item);
        var sidebar = new SectionSidebarView(routes.Select(route => route.Item).ToArray());
        SidebarHost.Content = sidebar;
        sidebar.SelectionChanged += item =>
        {
            CloseLoaderEdit(backToOverview: false);
            if (_pageHost.CurrentPage is LaunchSettingsPage launch) launch.FlushPendingChanges();
            _modHistory.Clear();
            var page = byItem[item].Page();
            if (page is LaunchSettingsPage && Version is { } version)
                _launchSettingsPage.Value.SetVersionContext(_gameDirectory, version);
            _pageHost.Navigate(page, back: ReferenceEquals(page, OverviewPage));
        };
        sidebar.ActionRequested += async item =>
        {
            if (byItem[item].Action is { } action) await action();
        };
        _pageHost.Navigate(OverviewPage, back: true);
    }

    private async Task ConfirmVersionResetAsync()
    {
        if (Version is not { } version) return;
        if (await LauncherDialogs.ConfirmAsync(L("versionLaunch.reset"), L("versionLaunch.resetPrompt"), confirmText: L("reset.button"))
            && ReferenceEquals(Version, version))
        {
            if (!ReferenceEquals(_pageHost.CurrentPage, _launchSettingsPage.Value))
                _launchSettingsPage.Value.SetVersionContext(_gameDirectory, version);
            _launchSettingsPage.Value.ResetVersionOptions();
        }
    }

    internal void SetVersion(string gameDirectory, LocalMinecraftVersion version)
    {
        CloseLoaderEdit(backToOverview: false);
        if (_pageHost.CurrentPage is LaunchSettingsPage launch) launch.FlushPendingChanges();
        _gameDirectory = Path.GetFullPath(gameDirectory);
        Version = version;
        foreach (var update in _updates) update(version);
        _modHistory.Clear();
        RefreshSidebar();
        _generation++;
        ActionsPanel.IsEnabled = true;
        SidebarHost.IsEnabled = true;
        RenameReveal.IsExpanded = false;
        DescriptionReveal.IsExpanded = false;
        RefreshSummary();
    }

    internal bool TryGoBack()
    {
        var page = _pageHost.CurrentPage;
        if (ReferenceEquals(page, OverviewPage))
            return CloseLoaderEdit() || BackNavigation.TryCollapse(RenameReveal) || BackNavigation.TryCollapse(DescriptionReveal);
        if (page is VersionLogsPage logs) return logs.CloseLog();
        return BackNavigation.TryGoBack(page) || CloseModPage();
    }

    private bool CloseModPage()
    {
        if (!_modHistory.TryPop(out var parent)) return false;
        _pageHost.Navigate(parent, back: true);
        return true;
    }

    private void RefreshSummary()
    {
        if (Version is not { } version) return;
        VersionSummary.Info = new LocalVersionPresentation(version, VersionSettingsStore.ReadDescription(version.FolderPath));
        ModsButton.Visibility = Directory.Exists(Path.Combine(version.FolderPath, "mods")) || version.Loader is "Forge" or "NeoForge" or "Fabric" or "Quilt" or "LiteLoader"
            ? Visibility.Visible
            : Visibility.Collapsed;
        ModifyButton.IsEnabled = ExportButton.IsEnabled = RepairButton.IsEnabled = version.IsValid;
    }

    private async void Modify_Click(object sender, RoutedEventArgs e)
    {
        if (Version is not { IsValid: true } version || _loaderEditPending is not null) return;
        using var cancellation = new CancellationTokenSource();
        _loaderEditPending = cancellation;
        string gameDirectory = _gameDirectory;
        App.Logger.Information("Versions", $"准备修改版本的加载器: {version.FolderPath}.");
        LauncherToasts.Information(L("versionEdit.preparing"));
        try
        {
            var edit = await VersionManagementService.PrepareLoaderEditAsync(gameDirectory, version, cancellation.Token);
            if (cancellation.IsCancellationRequested || !ReferenceEquals(Version, version) || !IsLoaded
                || !ReferenceEquals(_pageHost.CurrentPage, OverviewPage)) return;
            var page = new VanillaVersionDetailsPage(edit.BaseVersion, edit);
            page.BackRequested += () => CloseLoaderEdit();
            _loaderEditPage = page;
            _pageHost.Navigate(page);
            App.Logger.Information("Versions", $"已打开加载器修改页: {version.FolderPath}.");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException
                                         or ArgumentException or System.Text.Json.JsonException or MinecraftVersionCatalogException)
        {
            App.Logger.Error("Versions", $"无法准备加载器修改页: {version.FolderPath}.", error);
            if (!cancellation.IsCancellationRequested)
                LauncherToasts.Error(string.Format(L("versionSettings.operationFailed"), error.Message));
        }
        finally
        {
            if (ReferenceEquals(_loaderEditPending, cancellation)) _loaderEditPending = null;
        }
    }

    private bool CloseLoaderEdit(bool backToOverview = true)
    {
        bool open = _loaderEditPage is not null || _loaderEditPending is not null;
        _loaderEditPending?.Cancel();
        _loaderEditPending = null;
        if (_loaderEditPage is not { } page) return open;
        _loaderEditPage = null;
        page.StopLoading();
        if (backToOverview) _pageHost.Navigate(OverviewPage, back: true);
        return true;
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (Version is null) return;
        DescriptionReveal.IsExpanded = false;
        NameEditor.Text = Path.GetFileName(Version.FolderPath);
        RenameReveal.IsExpanded = !RenameReveal.IsExpanded;
        if (RenameReveal.IsExpanded)
        {
            NameEditor.Focus();
            NameEditor.SelectAll();
        }
    }

    private void CancelRename_Click(object sender, RoutedEventArgs e) => RenameReveal.IsExpanded = false;

    private void Description_Click(object sender, RoutedEventArgs e)
    {
        if (Version is not { } version) return;
        RenameReveal.IsExpanded = false;
        DescriptionEditor.Text = VersionSettingsStore.ReadDescription(version.FolderPath);
        DescriptionReveal.IsExpanded = !DescriptionReveal.IsExpanded;
        if (DescriptionReveal.IsExpanded)
        {
            DescriptionEditor.Focus();
            DescriptionEditor.SelectAll();
        }
    }

    private void CancelDescription_Click(object sender, RoutedEventArgs e) => DescriptionReveal.IsExpanded = false;
    private async void SaveDescription_Click(object sender, RoutedEventArgs e) => await SaveDescriptionAsync();

    private async void DescriptionEditor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DescriptionReveal.IsExpanded)
        {
            DescriptionReveal.IsExpanded = false;
            e.Handled = true;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await SaveDescriptionAsync();
        }
    }

    private async Task SaveDescriptionAsync()
    {
        if (Version is not { } version || !ActionsPanel.IsEnabled) return;
        string description = DescriptionEditor.Text;
        await OperateAsync(async () =>
        {
            await VersionManagementService.SaveDescriptionAsync(version, description);
            LauncherToasts.Success(L("versionSettings.descriptionSaved"));
        });
    }

    private async void ConfirmRename_Click(object sender, RoutedEventArgs e) => await RenameAsync();

    private async void NameEditor_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && RenameReveal.IsExpanded)
        {
            RenameReveal.IsExpanded = false;
            e.Handled = true;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await RenameAsync();
        }
    }

    private async Task RenameAsync()
    {
        if (Version is not { } version || !ActionsPanel.IsEnabled) return;
        string name = NameEditor.Text.Trim();
        string gameDirectory = _gameDirectory;
        int generation = _generation;
        await OperateAsync(async () =>
        {
            var renamed = await VersionManagementService.RenameAsync(gameDirectory, version, name);
            if (renamed is not null && generation == _generation) SetVersion(gameDirectory, renamed);
        });
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (Version is not { } version || sender is not Button { Tag: string relative }) return;
        try
        {
            if (!Directory.Exists(version.FolderPath)) throw new DirectoryNotFoundException(L("versionSelector.directoryChanged"));
            if (relative is not ("" or "saves" or "mods" or "screenshots" or "shaderpacks" or "resourcepacks" or "logs")) return;
            string path = Path.Combine(version.FolderPath, relative);
            App.Logger.Information("Versions", $"开始打开版本目录: {path}.");
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            App.Logger.Information("Versions", $"已打开版本目录: {path}.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception)
        {
            App.Logger.Error("Versions", "打开版本目录失败.", error);
            LauncherToasts.Error(L("versionSelector.openFolderFailed"));
        }
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (Version is not { IsValid: true } version) return;
        string gameDirectory = _gameDirectory;
        var dialog = new SaveFileDialog { Title = L("versionSettings.export"), Filter = L("versionSettings.scriptFilter"), DefaultExt = ".bat", FileName = Path.GetFileName(version.FolderPath) + ".bat" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        await OperateAsync(() => App.GameLauncher.ExportScriptAsync(gameDirectory, version, dialog.FileName));
    }

    private async void Repair_Click(object sender, RoutedEventArgs e)
    {
        if (Version is not { IsValid: true } version) return;
        await OperateAsync(() =>
        {
            VersionManagementService.Repair(_gameDirectory, version);
            LauncherToasts.Information(L("versionSettings.repairQueued"));
            return Task.CompletedTask;
        });
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Version is not { } version) return;
        string gameDirectory = _gameDirectory;
        int generation = _generation;
        await OperateAsync(async () =>
        {
            if (await VersionManagementService.DeleteAsync(gameDirectory, version) && generation == _generation) BackRequested?.Invoke();
        });
    }

    private async Task OperateAsync(Func<Task> operation)
    {
        int generation = _generation;
        ActionsPanel.IsEnabled = false;
        SidebarHost.IsEnabled = false;
        try
        {
            await operation();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or System.Text.Json.JsonException)
        {
            App.Logger.Error("Versions", "版本管理操作失败.", error);
            LauncherToasts.Error(string.Format(L("versionSettings.operationFailed"), error.Message));
        }
        finally
        {
            if (generation == _generation) ActionsPanel.IsEnabled = SidebarHost.IsEnabled = true;
        }
    }

    private static string L(string key) => LocalizationManager.Get(key);
}
