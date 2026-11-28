using System.Windows;
using System.Windows.Input;

using ErhioLab.Craft.Launcher.Navigation;

namespace ErhioLab.Craft.Launcher;

public partial class MainWindow
{
    // 用冒泡事件, 先允许下拉列表、菜单、编辑框等控件处理 Esc.
    private void Window_KeyDown(object sender, KeyEventArgs e) => BackNavigation.HandleEscape(e, TryNavigateBack);

    private bool TryNavigateBack()
    {
        if (DialogOverlay.Visibility == Visibility.Visible)
        {
            DialogOverlay.Dismiss();
            return true;
        }

        if (TaskManagerPage.Visibility == Visibility.Visible)
        {
            BackFromTaskManager();
            return true;
        }

        if (AccountManagementPage.Visibility == Visibility.Visible)
        {
            if (AccountManagementPage.IsHitTestVisible && !AccountManagementPage.TryCancelForm())
                CloseSecondaryPage(AccountManagementPage, AccountManagementTitle, "账户管理");
            return true;
        }

        if (ReferenceEquals(_activeRoute, _versionSettingsRoute))
        {
            BackFromVersionSettings();
            return true;
        }

        if (ReferenceEquals(_activeRoute, _versionSelectionRoute))
        {
            CloseVersionSelection();
            return true;
        }

        if (BackNavigation.TryGoBack(_activeRoute?.Page)) return true;
        if (_activeRoute is null || ReferenceEquals(_activeRoute, _routes[ShellSection.Launch])) return false;
        LaunchNavigation.IsChecked = true;
        return true;
    }
}
