using System.Windows;
using System.Windows.Controls;

using ErhioLab.Craft.Launcher.Navigation;
using ErhioLab.Craft.Launcher.Views.Launch;
using ErhioLab.Craft.Launcher.Views.Tasks;

namespace ErhioLab.Craft.Launcher;

public partial class MainWindow
{
    // 路由判断只读取当前页, 不因更新标题或检查拖放而提前创建版本页面.
    private bool IsSelectingVersion => _activeRoute?.Page is VersionSelectionView;
    private bool IsEditingVersion => _activeRoute?.Page is VersionSettingsView;
    private VersionSelectionView VersionSelector => (VersionSelectionView)_versionSelectionRoute.Value.Page;
    private VersionSettingsView VersionEditor => (VersionSettingsView)_versionSettingsRoute.Value.Page;

    private ShellRoute CreateVersionSelectionRoute()
    {
        var page = new VersionSelectionView();
        var launchSidebar = (LaunchSidebarView)_routes[ShellSection.Launch].Value.Sidebar;
        page.EditionChanged += () =>
        {
            UpdateModpackDropTarget();
            launchSidebar.RefreshLaunchState();
        };
        page.VersionChosen += OnVersionChosen;
        page.BedrockVersionChosen += OnBedrockVersionChosen;
        page.BedrockSelectionChanged += launchSidebar.ShowSelectedBedrockVersion;
        page.VersionSelectionChanged += _ => launchSidebar.RefreshLaunchState();
        page.VersionSelectionCleared += launchSidebar.RefreshLaunchState;
        page.VersionSettingsRequested += OpenVersionSettings;
        page.ImportModpackRequested += () => _ = ImportModpackAsync();
        return new ShellRoute(260, page.Sidebar, page);
    }

    private ShellRoute CreateVersionSettingsRoute()
    {
        var page = new VersionSettingsView();
        page.BackRequested += CloseVersionSettings;
        return new ShellRoute(0, page.Sidebar, page);
    }

    private AccountManagementView AccountsView => GetOverlay<AccountManagementView>(AccountManagementPage);
    private TaskManagerView TasksView => GetOverlay<TaskManagerView>(TaskManagerPage, view => view.GameLogClosed += OnTasksChanged);

    private static T GetOverlay<T>(Panel host, Action<T>? initialize = null) where T : FrameworkElement, new()
    {
        if (host.Children.Count != 0) return (T)host.Children[0];
        var view = new T();
        initialize?.Invoke(view);
        host.Children.Add(view);
        return view;
    }
}
