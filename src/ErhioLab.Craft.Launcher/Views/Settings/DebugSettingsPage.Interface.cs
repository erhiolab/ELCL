using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Settings;

namespace ErhioLab.Craft.Launcher.Views.Settings;

public partial class DebugSettingsPage
{
    private Window? _debugWindow;
    private Size? _sizeBeforeLayoutTest;
    private bool _windowReportQueued;

    private static string DebugText(string key) => LocalizationManager.Get("debug." + key);

    private void PreviewAction_Click(object sender, RoutedEventArgs e) => LauncherToasts.Information(DebugText("previewActionFeedback"));

    private void ResetPreview_Click(object sender, RoutedEventArgs e)
    {
        PreviewEnabled.IsChecked = true;
        PreviewText.Clear();
        PreviewSelector.SelectedIndex = 0;
        PreviewProgressSlider.Value = 40;
        PreviewIndeterminate.IsChecked = false;
    }

    private void InterfaceTools_Loaded(object sender, RoutedEventArgs e)
    {
        if (_debugWindow is not null || Window.GetWindow(this) is not { } window) return;
        _debugWindow = window;
        window.SizeChanged += DebugWindow_SizeChanged;
        window.StateChanged += DebugWindow_StateChanged;
        window.DpiChanged += DebugWindow_DpiChanged;
        if (window is MainWindow main) main.BackgroundDisplayChanged += QueueWindowReport;
        LocalizationManager.Changed += DebugLanguage_Changed;
        QueueWindowReport();
    }

    private void InterfaceTools_Unloaded(object sender, RoutedEventArgs e)
    {
        if (_debugWindow is not { } window) return;
        window.SizeChanged -= DebugWindow_SizeChanged;
        window.StateChanged -= DebugWindow_StateChanged;
        window.DpiChanged -= DebugWindow_DpiChanged;
        if (window is MainWindow main) main.BackgroundDisplayChanged -= QueueWindowReport;
        LocalizationManager.Changed -= DebugLanguage_Changed;
        _debugWindow = null;
    }

    private void DebugWindow_SizeChanged(object sender, SizeChangedEventArgs e) => QueueWindowReport();
    private void DebugWindow_StateChanged(object? sender, EventArgs e) => QueueWindowReport();
    private void DebugWindow_DpiChanged(object sender, DpiChangedEventArgs e) => QueueWindowReport();
    private void DebugLanguage_Changed(object? sender, EventArgs e) => QueueWindowReport();

    private void DebugScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0) QueueWindowReport();
    }

    private void QueueWindowReport()
    {
        if (_debugWindow is null || _windowReportQueued) return;
        _windowReportQueued = true;
        _ = Dispatcher.InvokeAsync(() =>
        {
            _windowReportQueued = false;
            if (_debugWindow is not { } window) return;
            string report = BuildWindowReport(window);
            if (WindowReport.Text != report) WindowReport.Text = report;
            bool normal = window.WindowState == WindowState.Normal;
            MinimumLayoutButton.IsEnabled = normal && _sizeBeforeLayoutTest is null && CanShrink(window);
            RestoreLayoutButton.IsEnabled = normal && _sizeBeforeLayoutTest is not null;
        }, DispatcherPriority.Background);
    }

    private string BuildWindowReport(Window window)
    {
        var dpi = VisualTreeHelper.GetDpi(window);
        var background = (window as MainWindow)?.DisplayedBackground;
        string backgroundLabel = LocalizationManager.Get(background is null ? "common.none" : background.IsVideo ? "background.videoTile" : "background.imageTile");
        string theme = LocalizationManager.Get(App.Settings.Theme == LauncherTheme.Night ? "personalization.darkMode" : "personalization.lightMode");
        string state = DebugText(window.WindowState switch
        {
            WindowState.Maximized => "windowMaximized",
            WindowState.Minimized => "windowMinimized",
            _ => "windowNormal"
        });
        return string.Join(Environment.NewLine,
            string.Format(DebugText("windowReportVersion"), App.LauncherVersion),
            string.Format(DebugText("windowReportSize"), window.ActualWidth, window.ActualHeight, state),
            string.Format(DebugText("windowReportPixels"), window.ActualWidth * dpi.DpiScaleX, window.ActualHeight * dpi.DpiScaleY, dpi.DpiScaleX, dpi.DpiScaleY),
            string.Format(DebugText("windowReportViewport"), DebugScroll.ViewportWidth, DebugScroll.ViewportHeight),
            string.Format(DebugText("windowReportAppearance"), theme, backgroundLabel));
    }

    private static bool CanShrink(Window window) =>
        window.ActualWidth > window.MinWidth + 0.5 || window.ActualHeight > window.MinHeight + 0.5;

    private void MinimumLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_debugWindow is not { WindowState: WindowState.Normal } window || _sizeBeforeLayoutTest is not null || !CanShrink(window)) return;
        _sizeBeforeLayoutTest = new Size(window.ActualWidth, window.ActualHeight);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        QueueWindowReport();
        App.Logger.Information("Debug", "已将窗口缩至最小尺寸进行布局测试.");
    }

    private void RestoreLayout_Click(object sender, RoutedEventArgs e)
    {
        if (_debugWindow is not { WindowState: WindowState.Normal } window || _sizeBeforeLayoutTest is not { } size) return;
        _sizeBeforeLayoutTest = null;
        window.Width = size.Width;
        window.Height = size.Height;
        QueueWindowReport();
        App.Logger.Information("Debug", "已恢复布局测试前的窗口尺寸.");
    }

    private void CopyWindowReport_Click(object sender, RoutedEventArgs e)
    {
        if (_debugWindow is not { } window) return;
        try
        {
            Clipboard.SetText(BuildWindowReport(window));
            App.Logger.Information("Debug", "已复制窗口诊断信息.");
            LauncherToasts.Success(DebugText("windowReportCopied"));
        }
        catch (ExternalException error)
        {
            App.Logger.Error("Debug", "无法复制窗口诊断信息.", error);
            LauncherToasts.Error(DebugText("windowReportCopyFailed"));
        }
    }
}
