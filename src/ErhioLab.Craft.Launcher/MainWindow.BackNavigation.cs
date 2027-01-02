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
            GetOverlay<Dialogs.LauncherDialogView>(DialogOverlay).Dismiss();
            return true;
        }

        if (TaskManagerPage.Visibility == Visibility.Visible)
        {
            BackFromTaskManager();
            return true;
        }

        if (AccountManagementPage.Visibility == Visibility.Visible)
        {
            if (AccountManagementPage.IsHitTestVisible && !AccountsView.TryCancelForm())
                CloseSecondaryPage(AccountManagementPage, AccountManagementTitle, "账户管理");
            return true;
        }

        if (IsEditingVersion)
        {
            BackFromVersionSettings();
            return true;
        }

        if (IsSelectingVersion)
        {
            CloseVersionSelection();
            return true;
        }

        if (BackNavigation.TryGoBack(_activeRoute?.Page)) return true;
        if (_activeRoute is null || ReferenceEquals(_activeRoute, _routes[ShellSection.Launch].Value)) return false;
        LaunchNavigation.IsChecked = true;
        return true;
    }
}
