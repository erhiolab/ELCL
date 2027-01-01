using System.Windows;
using ErhioLab.Craft.Launcher.Localization;

namespace ErhioLab.Craft.Launcher.Dialogs;

/// <summary>集中提供启动器的提示/警告/错误和二次确认弹窗.</summary>
internal static class LauncherDialogs
{
    internal static Task<int?> ChooseAsync(string title, string message, params string[] options) =>
        ChooseAsync(title, message, LauncherDialogLevel.Information, CancellationToken.None, options);

    internal static async Task<int?> ChooseAsync(string title, string message, LauncherDialogLevel level, CancellationToken token, params string[] options)
    {
        token.ThrowIfCancellationRequested();
        int? choice = null;
        var actions = options.Select((label, index) => new LauncherDialogAction(label, () =>
        {
            choice = index;
            return Task.CompletedTask;
        }, CloseAfterExecution: true)).ToArray();
        string cancel = LocalizationManager.Get("common.cancel");
        if (Application.Current.MainWindow is MainWindow { IsVisible: true } main)
            await main.ShowDialogAsync(title, message, level, false, cancel, actions: actions, cancellationToken: token);
        else
        {
            var dialog = new LauncherDialogWindow(title, message, level, false, cancel);
            dialog.SetActions(actions);
            using var registration = token.Register(() => dialog.Dispatcher.BeginInvoke(new Action(dialog.Close)));
            dialog.ShowDialog();
        }
        token.ThrowIfCancellationRequested();
        return choice;
    }

    internal static async Task<string?> InputAsync(string title, string message, string initialValue, Func<string, string?> validate)
    {
        string? value = null;
        if (Application.Current.MainWindow is MainWindow { IsVisible: true } main)
        {
            await main.ShowDialogAsync(title, message, LauncherDialogLevel.Information, true, LocalizationManager.Get("dialog.confirm"),
                initialValue, validate, text => value = text);
            return value;
        }
        var dialog = new LauncherDialogWindow(title, message, LauncherDialogLevel.Information, true, LocalizationManager.Get("dialog.confirm"), initialValue, validate);
        return dialog.ShowDialog() == true ? dialog.InputValue : null;
    }

    /// <summary>显示普通提示.</summary>
    internal static void Information(string title, string message) => _ = ShowAsync(title, message, LauncherDialogLevel.Information, false, LocalizationManager.Get("dialog.gotIt"));

    /// <summary>显示错误提示.</summary>
    internal static void Error(string title, string message) => _ = ShowAsync(title, message, LauncherDialogLevel.Error, false, LocalizationManager.Get("dialog.gotIt"));

    /// <summary>显示警告提示.</summary>
    internal static void Warning(string title, string message) => _ = ShowAsync(title, message, LauncherDialogLevel.Warning, false, LocalizationManager.Get("dialog.gotIt"));

    /// <summary>等待用户关闭警告弹窗后再继续执行.</summary>
    internal static Task WarningAsync(string title, string message) => ShowAsync(title, message, LauncherDialogLevel.Warning, false, LocalizationManager.Get("dialog.gotIt"));

    /// <summary>先显示二次确认, 确认后才执行调用方的操作.</summary>
    /// <returns>用户确认时为 true.</returns>
    internal static Task<bool> ConfirmAsync(string title, string message,
        LauncherDialogLevel level = LauncherDialogLevel.Warning,
        string? confirmText = null) => ShowAsync(title, message, level, true, confirmText ?? LocalizationManager.Get("dialog.confirm"));

    private static async Task<bool> ShowAsync(string title, string message, LauncherDialogLevel level,
        bool requiresConfirmation,
        string confirmText)
    {
        if (Application.Current.MainWindow is MainWindow { IsVisible: true } mainWindow)
        {
            return await mainWindow.ShowDialogAsync(title, message, level, requiresConfirmation, confirmText);
        }

        LauncherDialogWindow dialog = new(title, message, level, requiresConfirmation, confirmText);
        return dialog.ShowDialog() == true;
    }
}
