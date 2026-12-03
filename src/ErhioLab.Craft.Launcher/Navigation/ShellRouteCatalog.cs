using System.Windows;
using System.Windows.Controls;

using ErhioLab.Craft.Launcher.Views.Download;
using ErhioLab.Craft.Launcher.Views.Launch;
using ErhioLab.Craft.Launcher.Views.More;
using ErhioLab.Craft.Launcher.Views.Online;
using ErhioLab.Craft.Launcher.Views.Settings;
using ErhioLab.Craft.Launcher.Views.Shared;
using ErhioLab.Craft.Launcher.Views.Tasks;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Icons;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Mods;
using ErhioLab.Craft.Launcher.Settings;

namespace ErhioLab.Craft.Launcher.Navigation;

/// <summary>集中定义顶部导航对应的侧栏和主体视图.</summary>
internal static class ShellRouteCatalog
{
    /// <summary>为主窗口创建本次使用的页面路由.</summary>
    /// <returns>按顶部导航项索引的页面路由.</returns>
    internal static IReadOnlyDictionary<ShellSection, ShellRoute> Create()
    {
        // 游戏与 Java 下载共用侧栏和缓动页面容器.
        SectionSidebarItem vanillaItem = new("sidebar.vanilla", LauncherIcons.VersionRelease, CanRefresh: true, ActionToolTipKey: "sidebar.refreshVanilla");
        SectionSidebarItem bedrockItem = new("bedrock.title", LauncherIcons.VersionRelease, CanRefresh: true, ActionToolTipKey: "bedrock.refreshCatalog");
        SectionSidebarItem javaItem = new("javaDownload.title", LauncherIcons.Java, CanRefresh: true, ActionToolTipKey: "sidebar.refreshJava");
        SectionSidebarItem modsItem = new("mods.title", LauncherIcons.ModsAndResources, CanRefresh: true,
            ActionToolTipKey: "sidebar.refreshMods", GroupTitleKey: "mods.communitySettings");
        SectionSidebarItem Entry(ModProjectKind kind) =>
            new(CommunityResourceCatalog.TitleKey(kind), CommunityResourceCatalog.Icon(kind), CanRefresh: true, ActionToolTipKey: "community.refresh");
        var resourceKinds = new Dictionary<SectionSidebarItem, ModProjectKind>
        {
            [modsItem] = ModProjectKind.Mod,
            [Entry(ModProjectKind.Modpack)] = ModProjectKind.Modpack,
            [Entry(ModProjectKind.DataPack)] = ModProjectKind.DataPack,
            [Entry(ModProjectKind.ResourcePack)] = ModProjectKind.ResourcePack,
            [Entry(ModProjectKind.ShaderPack)] = ModProjectKind.ShaderPack
        };
        var resourcePages = new Dictionary<SectionSidebarItem, ModDownloadPage>();
        SectionSidebarView downloadSidebar = new([vanillaItem, bedrockItem, javaItem, ..resourceKinds.Keys]);
        VanillaVersionsPage versionList = new();
        BedrockDownloadPage bedrockDownloads = new();
        JavaDownloadPage javaDownloads = new();
        AnimatedPageHost downloadContent = new(versionList);
        versionList.VersionSelected += version =>
        {
            VanillaVersionDetailsPage details = new(version);
            details.BackRequested += () => downloadContent.Navigate(versionList, back: true);
            downloadContent.Navigate(details);
        };
        void OpenModDetails(ModProjectRow row, ModBrowserContext context, FrameworkElement parent)
        {
            ModDetailsPage details = new(row, context);
            details.BackRequested += () => downloadContent.Navigate(parent, back: true);
            details.ProjectRequested += (dependency, selectedContext) => OpenModDetails(dependency, selectedContext, details);
            downloadContent.Navigate(details);
        }
        ModDownloadPage ResourcePage(SectionSidebarItem item, ModProjectKind kind)
        {
            if (resourcePages.TryGetValue(item, out var page)) return page;
            page = new ModDownloadPage(kind);
            page.ProjectSelected += (row, context) => OpenModDetails(row, context, page);
            resourcePages[item] = page;
            return page;
        }
        downloadSidebar.SelectionChanged += item => downloadContent.Navigate(ReferenceEquals(item, javaItem) ? javaDownloads
            : ReferenceEquals(item, bedrockItem) ? bedrockDownloads
            : resourceKinds.TryGetValue(item, out var kind) ? ResourcePage(item, kind) : versionList, back: ReferenceEquals(item, vanillaItem));
        downloadSidebar.ActionRequested += item =>
        {
            if (ReferenceEquals(item, javaItem)) javaDownloads.RefreshCatalogs();
            else if (ReferenceEquals(item, bedrockItem)) bedrockDownloads.RefreshCatalog();
            else if (resourcePages.TryGetValue(item, out var page)) page.Refresh();
            else if (ReferenceEquals(item, vanillaItem)) versionList.RefreshVersions();
        };

        // 设置
        LaunchSettingsPage launchSettingsPage = new();
        SectionSidebarItem launchSettingsItem = new("sidebar.launch", LauncherIcons.Launch, CanReset: true, HiddenFeature: LauncherHiddenFeatures.LaunchSettings);
        LauncherSettingsPage launcherSettingsPage = new();
        SectionSidebarItem launcherSettingsItem = new("sidebar.launcher", LauncherIcons.Settings, HiddenFeature: LauncherHiddenFeatures.LauncherSettings);
        PersonalizationPage personalizationPage = new();
        SectionSidebarItem personalizationItem = new("sidebar.personalization", LauncherIcons.Personalization, CanReset: true, HiddenFeature: LauncherHiddenFeatures.Personalization);
        var backgroundPage = new LauncherBackgroundPage();
        var personalizationHost = new AnimatedPageHost(personalizationPage, resetOnUnload: true);
        personalizationPage.BackgroundManagementRequested += () =>
            personalizationHost.Navigate(backgroundPage, onShown: backgroundPage.QueueGalleryLoad);
        backgroundPage.BackRequested += () => personalizationHost.Navigate(personalizationPage, back: true);
        DownloadSettingsPage downloadSettingsPage = new();
        SectionSidebarItem downloadSettingsItem = new("sidebar.download", LauncherIcons.Download, CanReset: true, HiddenFeature: LauncherHiddenFeatures.DownloadSettings);
        OtherSettingsPage configurationPage = new();
        SectionSidebarItem configurationItem = new("sidebar.other", LauncherIcons.Folder, HiddenFeature: LauncherHiddenFeatures.OtherSettings);
        DebugSettingsPage debugSettingsPage = new();
        var debugHost = new AnimatedPageHost(debugSettingsPage, resetOnUnload: true);
        GameLogView? launcherLogView = null;
        debugSettingsPage.LauncherLogRequested += (path, isCurrent) =>
        {
            if (launcherLogView is null)
            {
                launcherLogView = new GameLogView();
                launcherLogView.BackRequested += () => debugHost.Navigate(debugSettingsPage, back: true);
                launcherLogView.Unloaded += (_, _) => launcherLogView.CloseFile();
            }

            launcherLogView.ShowLauncherFile(path, isCurrent);
            debugHost.Navigate(launcherLogView);
        };
        SectionSidebarItem debugItem = new("sidebar.debug", LauncherIcons.Debug, HiddenFeature: LauncherHiddenFeatures.Debug);
        SectionSidebarView settingsSidebar = new(
            launchSettingsItem,
            downloadSettingsItem,
            personalizationItem,
            launcherSettingsItem,
            configurationItem,
            debugItem
        );
        ContentControl settingsContent = new()
        {
            Content = launchSettingsPage,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        settingsSidebar.SelectionChanged += item =>
        {
            if (ReferenceEquals(item, launchSettingsItem))
            {
                settingsContent.Content = launchSettingsPage;
            }
            else if (ReferenceEquals(item, launcherSettingsItem))
            {
                settingsContent.Content = launcherSettingsPage;
            }
            else if (ReferenceEquals(item, downloadSettingsItem))
            {
                settingsContent.Content = downloadSettingsPage;
            }
            else if (ReferenceEquals(item, configurationItem))
            {
                settingsContent.Content = configurationPage;
            }
            else if (ReferenceEquals(item, debugItem))
            {
                settingsContent.Content = debugHost;
            }
            else
            {
                settingsContent.Content = personalizationHost;
            }
        };
        settingsSidebar.ActionRequested += async item =>
        {
            if (ReferenceEquals(item, launchSettingsItem) && await LauncherDialogs.ConfirmAsync(LocalizationManager.Get("reset.launchTitle"), LocalizationManager.Get("reset.launchPrompt"), confirmText: LocalizationManager.Get("reset.button")))
            {
                launchSettingsPage.ResetToDefaults();
            }
            else if (ReferenceEquals(item, personalizationItem) && await LauncherDialogs.ConfirmAsync(LocalizationManager.Get("reset.personalizationTitle"), LocalizationManager.Get("reset.personalizationPrompt"), confirmText: LocalizationManager.Get("reset.button")))
            {
                personalizationPage.ResetToDefaults();
                backgroundPage.ReloadOptions();
            }
            else if (ReferenceEquals(item, downloadSettingsItem) && await LauncherDialogs.ConfirmAsync(LocalizationManager.Get("reset.downloadTitle"), LocalizationManager.Get("reset.downloadPrompt"), confirmText: LocalizationManager.Get("reset.button")))
            {
                downloadSettingsPage.ResetToDefaults();
            }
        };

        // 更多
        SectionSidebarItem aboutItem = new("sidebar.about", LauncherIcons.Info, HiddenFeature: LauncherHiddenFeatures.About);
        SectionSidebarItem toolboxItem = new("sidebar.toolbox", LauncherIcons.Toolbox, HiddenFeature: LauncherHiddenFeatures.Toolbox);
        SectionSidebarItem performanceItem = new("sidebar.performance", LauncherIcons.Performance, HiddenFeature: LauncherHiddenFeatures.Performance);
        SectionSidebarView moreSidebar = new(aboutItem, toolboxItem, performanceItem);
        AboutPage aboutPage = new();
        ContentControl moreContent = new()
        {
            Content = aboutPage,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        ToolboxPage toolboxPage = new();
        PerformancePage performancePage = new();
        moreSidebar.SelectionChanged += item => moreContent.Content = ReferenceEquals(item, toolboxItem) ? toolboxPage
            : ReferenceEquals(item, performanceItem) ? performancePage : aboutPage;

        SectionSidebarItem lobbyItem = new("online.lobby", LauncherIcons.Globe);
        SectionSidebarItem nodesItem = new("online.nodes", LauncherIcons.Server);
        SectionSidebarItem serversItem = new("online.gameServers", LauncherIcons.VersionRelease, CanRefresh: true, ActionToolTipKey: "servers.refreshAll");
        SectionSidebarView onlineSidebar = new(lobbyItem, nodesItem, serversItem);
        var lobby = new TerracottaLobby();
        var nodes = new Lazy<TerracottaNodesPage>(() => new TerracottaNodesPage());
        var gameServers = new Lazy<TerracottaGameServers>(() => new TerracottaGameServers());
        var onlineContent = new AnimatedPageHost(lobby);
        onlineSidebar.SelectionChanged += item => onlineContent.Navigate(ReferenceEquals(item, nodesItem) ? nodes.Value
            : ReferenceEquals(item, serversItem) ? gameServers.Value : lobby, back: ReferenceEquals(item, lobbyItem));
        onlineSidebar.ActionRequested += item => { if (ReferenceEquals(item, serversItem) && gameServers.IsValueCreated) _ = gameServers.Value.RefreshAsync(); };

        return new Dictionary<ShellSection, ShellRoute>
        {
            [ShellSection.Launch] = new(310, new LaunchSidebarView(), new LaunchPage()),
            [ShellSection.Online] = new(0, onlineSidebar, onlineContent),
            [ShellSection.Download] = new(0, downloadSidebar, downloadContent),
            [ShellSection.Settings] = new(0, settingsSidebar, settingsContent),
            [ShellSection.More] = new(0, moreSidebar, moreContent)
        };
    }
}
