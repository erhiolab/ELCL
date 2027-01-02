using System.Windows;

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
    internal static IReadOnlyDictionary<ShellSection, Lazy<ShellRoute>> Create() =>
        new Dictionary<ShellSection, Lazy<ShellRoute>>
        {
            [ShellSection.Launch] = new(() => new ShellRoute(310, new LaunchSidebarView(), new LaunchPage())),
            [ShellSection.Download] = new(CreateDownload),
            [ShellSection.Settings] = new(() => WithVisibility(CreateSettings())),
            [ShellSection.Online] = new(CreateOnline),
            [ShellSection.More] = new(() => WithVisibility(CreateMore()))
        };

    private static ShellRoute WithVisibility(ShellRoute route)
    {
        ((SectionSidebarView)route.Sidebar).ApplyFeatureVisibility(App.FeatureVisibility);
        return route;
    }

    private static ShellRoute CreateDownload()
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
            [Entry(ModProjectKind.ShaderPack)] = ModProjectKind.ShaderPack,
            [Entry(ModProjectKind.Map)] = ModProjectKind.Map
        };
        var resourcePages = new Dictionary<SectionSidebarItem, ModDownloadPage>();
        SectionSidebarView downloadSidebar = new([vanillaItem, bedrockItem, javaItem, ..resourceKinds.Keys]);
        VanillaVersionsPage? versionList = null;
        var bedrockDownloads = new Lazy<BedrockDownloadPage>(() => new BedrockDownloadPage());
        var javaDownloads = new Lazy<JavaDownloadPage>(() => new JavaDownloadPage());
        var downloadContent = new AnimatedPageHost(host => versionList ??= CreateVersions(host));
        VanillaVersionsPage CreateVersions(AnimatedPageHost container)
        {
            var page = new VanillaVersionsPage();
            page.VersionSelected += version =>
            {
                VanillaVersionDetailsPage details = new(version);
                details.BackRequested += () => container.Navigate(page, back: true);
                container.Navigate(details);
            };
            return page;
        }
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
        downloadSidebar.SelectionChanged += item => downloadContent.Navigate(ReferenceEquals(item, javaItem) ? javaDownloads.Value
            : ReferenceEquals(item, bedrockItem) ? bedrockDownloads.Value
            : resourceKinds.TryGetValue(item, out var kind) ? ResourcePage(item, kind) : (versionList ??= CreateVersions(downloadContent)), back: ReferenceEquals(item, vanillaItem));
        downloadSidebar.ActionRequested += item =>
        {
            if (ReferenceEquals(item, javaItem)) javaDownloads.Value.RefreshCatalogs();
            else if (ReferenceEquals(item, bedrockItem)) bedrockDownloads.Value.RefreshCatalog();
            else if (resourcePages.TryGetValue(item, out var page)) page.Refresh();
            else if (ReferenceEquals(item, vanillaItem)) (versionList ??= CreateVersions(downloadContent)).RefreshVersions();
        };

        return new(0, downloadSidebar, downloadContent);
    }

    private static ShellRoute CreateSettings()
    {
        var launchSettingsPage = new Lazy<LaunchSettingsPage>(() => new LaunchSettingsPage());
        SectionSidebarItem launchSettingsItem = new("sidebar.launch", LauncherIcons.Launch, CanReset: true, HiddenFeature: LauncherHiddenFeatures.LaunchSettings);
        var launcherSettingsPage = new Lazy<LauncherSettingsPage>(() => new LauncherSettingsPage());
        SectionSidebarItem launcherSettingsItem = new("sidebar.launcher", LauncherIcons.Settings, HiddenFeature: LauncherHiddenFeatures.LauncherSettings);
        var personalizationPage = new Lazy<PersonalizationPage>(() => new PersonalizationPage());
        SectionSidebarItem personalizationItem = new("sidebar.personalization", LauncherIcons.Personalization, CanReset: true, HiddenFeature: LauncherHiddenFeatures.Personalization);
        LauncherBackgroundPage? backgroundPage = null;
        var personalizationHost = new Lazy<AnimatedPageHost>(() =>
        {
            var host = new AnimatedPageHost(personalizationPage.Value, resetOnUnload: true);
            personalizationPage.Value.BackgroundManagementRequested += () =>
            {
                if (backgroundPage is null)
                {
                    backgroundPage = new LauncherBackgroundPage();
                    backgroundPage.BackRequested += () => host.Navigate(personalizationPage.Value, back: true);
                }
                host.Navigate(backgroundPage, onShown: backgroundPage.QueueGalleryLoad);
            };
            return host;
        });
        var downloadSettingsPage = new Lazy<DownloadSettingsPage>(() => new DownloadSettingsPage());
        SectionSidebarItem downloadSettingsItem = new("sidebar.download", LauncherIcons.Download, CanReset: true, HiddenFeature: LauncherHiddenFeatures.DownloadSettings);
        var configurationPage = new Lazy<OtherSettingsPage>(() => new OtherSettingsPage());
        SectionSidebarItem configurationItem = new("sidebar.other", LauncherIcons.Folder, HiddenFeature: LauncherHiddenFeatures.OtherSettings);
        var debugHost = new Lazy<AnimatedPageHost>(() =>
        {
            DebugSettingsPage debugSettingsPage = new();
            var host = new AnimatedPageHost(debugSettingsPage, resetOnUnload: true);
            debugSettingsPage.PreviewRequested += () =>
            {
                var preview = new ComponentPreviewPage();
                preview.BackRequested += () => host.Navigate(debugSettingsPage, back: true);
                host.Navigate(preview);
            };
            debugSettingsPage.LauncherLogRequested += (path, isCurrent) =>
            {
                var launcherLogView = new GameLogView();
                launcherLogView.BackRequested += () => host.Navigate(debugSettingsPage, back: true);
                launcherLogView.Unloaded += (_, _) => launcherLogView.CloseFile();
                launcherLogView.ShowLauncherFile(path, isCurrent);
                host.Navigate(launcherLogView);
            };
            return host;
        });
        SectionSidebarItem debugItem = new("sidebar.debug", LauncherIcons.Debug, HiddenFeature: LauncherHiddenFeatures.Debug);
        SectionSidebarView settingsSidebar = new(
            launchSettingsItem,
            downloadSettingsItem,
            personalizationItem,
            launcherSettingsItem,
            configurationItem,
            debugItem
        );
        var settingsContent = new AnimatedPageHost(_ => launchSettingsPage.Value);
        settingsSidebar.SelectionChanged += item => settingsContent.Navigate(
            ReferenceEquals(item, launchSettingsItem) ? launchSettingsPage.Value :
            ReferenceEquals(item, launcherSettingsItem) ? launcherSettingsPage.Value :
            ReferenceEquals(item, downloadSettingsItem) ? downloadSettingsPage.Value :
            ReferenceEquals(item, configurationItem) ? configurationPage.Value :
            ReferenceEquals(item, debugItem) ? debugHost.Value : personalizationHost.Value,
            back: ReferenceEquals(item, launchSettingsItem));
        settingsSidebar.ActionRequested += async item =>
        {
            if (ReferenceEquals(item, launchSettingsItem) && await LauncherDialogs.ConfirmAsync(LocalizationManager.Get("reset.launchTitle"), LocalizationManager.Get("reset.launchPrompt"), confirmText: LocalizationManager.Get("reset.button")))
            {
                launchSettingsPage.Value.ResetToDefaults();
            }
            else if (ReferenceEquals(item, personalizationItem) && await LauncherDialogs.ConfirmAsync(LocalizationManager.Get("reset.personalizationTitle"), LocalizationManager.Get("reset.personalizationPrompt"), confirmText: LocalizationManager.Get("reset.button")))
            {
                personalizationPage.Value.ResetToDefaults();
                backgroundPage?.ReloadOptions();
            }
            else if (ReferenceEquals(item, downloadSettingsItem) && await LauncherDialogs.ConfirmAsync(LocalizationManager.Get("reset.downloadTitle"), LocalizationManager.Get("reset.downloadPrompt"), confirmText: LocalizationManager.Get("reset.button")))
            {
                downloadSettingsPage.Value.ResetToDefaults();
            }
        };

        return new(0, settingsSidebar, settingsContent);
    }

    private static ShellRoute CreateMore()
    {
        SectionSidebarItem aboutItem = new("sidebar.about", LauncherIcons.Info, HiddenFeature: LauncherHiddenFeatures.About);
        SectionSidebarItem toolboxItem = new("sidebar.toolbox", LauncherIcons.Toolbox, HiddenFeature: LauncherHiddenFeatures.Toolbox);
        SectionSidebarItem performanceItem = new("sidebar.performance", LauncherIcons.Performance, HiddenFeature: LauncherHiddenFeatures.Performance);
        SectionSidebarView moreSidebar = new(aboutItem, toolboxItem, performanceItem);
        var aboutPage = new Lazy<AboutPage>(() => new AboutPage());
        var moreContent = new AnimatedPageHost(_ => aboutPage.Value);
        var toolboxPage = new Lazy<ToolboxPage>(() => new ToolboxPage());
        var performancePage = new Lazy<PerformancePage>(() => new PerformancePage());
        moreSidebar.SelectionChanged += item => moreContent.Navigate(ReferenceEquals(item, toolboxItem) ? toolboxPage.Value
            : ReferenceEquals(item, performanceItem) ? performancePage.Value : aboutPage.Value, back: ReferenceEquals(item, aboutItem));

        return new(0, moreSidebar, moreContent);
    }

    private static ShellRoute CreateOnline()
    {
        SectionSidebarItem lobbyItem = new("online.lobby", LauncherIcons.Globe);
        SectionSidebarItem nodesItem = new("online.nodes", LauncherIcons.Server);
        SectionSidebarItem serversItem = new("online.gameServers", LauncherIcons.VersionRelease, CanRefresh: true, ActionToolTipKey: "servers.refreshAll");
        SectionSidebarView onlineSidebar = new(lobbyItem, nodesItem, serversItem);
        var lobby = new Lazy<TerracottaLobby>(() => new TerracottaLobby());
        var nodes = new Lazy<TerracottaNodesPage>(() => new TerracottaNodesPage());
        var gameServers = new Lazy<TerracottaGameServers>(() => new TerracottaGameServers());
        var onlineContent = new AnimatedPageHost(_ => lobby.Value);
        onlineSidebar.SelectionChanged += item => onlineContent.Navigate(ReferenceEquals(item, nodesItem) ? nodes.Value
            : ReferenceEquals(item, serversItem) ? gameServers.Value : lobby.Value, back: ReferenceEquals(item, lobbyItem));
        onlineSidebar.ActionRequested += item => { if (ReferenceEquals(item, serversItem) && gameServers.IsValueCreated) _ = gameServers.Value.RefreshAsync(); };

        return new(0, onlineSidebar, onlineContent);
    }
}
