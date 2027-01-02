using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using ErhioLab.Craft.Launcher.Bedrock;
using ErhioLab.Craft.Launcher.Navigation;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Icons;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.SystemTools;
using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Views.Launch;

namespace ErhioLab.Craft.Launcher;

/// <summary>承载自绘窗口/顶部导航及当前页面的侧栏和主体.</summary>
public partial class MainWindow
{
    private const int DwmwaNcRenderingPolicy = 2;
    private const int DwmncrpDisabled = 1;
    private const int DwmwaBorderColor = 34;
    private const int DwmColorNone = unchecked((int)0xFFFFFFFE);
    private const int WmGetMinMaxInfo = 0x0024;
    private const int WmNcLeftButtonDown = 0x00A1;
    private const int WmEnterSizeMove = 0x0231;
    private const int WmExitSizeMove = 0x0232;
    private const int HitTestCaption = 2;
    private const uint MonitorDefaultToNearest = 2;
    private readonly IReadOnlyDictionary<ShellSection, Lazy<ShellRoute>> _routes;
    private readonly Lazy<ShellRoute> _versionSelectionRoute;
    private readonly Lazy<ShellRoute> _versionSettingsRoute;
    private readonly SemaphoreSlim _dialogGate = new(1, 1);
    private ShellRoute? _activeRoute;
    private int _routeVersion;
    private bool _navigationIndicatorReady;
    private int _themeTransitionVersion;
    private int _secondaryPageTransitionVersion;
    private bool _taskManagerClosing;
    private RadioButton? _selectedNavigationButton;
    private Point? _maximizedDragStart;

    /// <summary>初始化窗口并打开启动页.</summary>
    public MainWindow()
    {
        InitializeComponent();
        ApplyContentOpacity(App.Settings.WindowOpacity);
        ApplyTitleBar(App.Settings.TitleBarMode, App.Settings.TitleBarText ?? string.Empty);
        ApplyAdministratorModeIcon(App.Settings.HideAdministratorModeIcon);

        _routes = ShellRouteCatalog.Create();
        _versionSelectionRoute = new(CreateVersionSelectionRoute);
        _versionSettingsRoute = new(CreateVersionSettingsRoute);
        InitializeVersionSettings();
        App.Tasks.Tasks.CollectionChanged += (_, _) => OnTasksChanged();
        LaunchNavigation.IsChecked = true;
        InitializeModpackImport();
        InitializeFeatureVisibility();
        InitializeIdleCleanup(this);
    }

    /// <summary>在透明窗口的内容层应用不透明度, 使桌面真正透出.</summary>
    /// <param name="opacity">配置中的窗口不透明度.</param>
    internal void ApplyContentOpacity(double opacity)
    {
        // 保持原生窗口完全透明, 只调整 WPF 内容层的 alpha.
        Background = Brushes.Transparent;
        Opacity = 1;
        WindowRoot.Opacity = opacity;
        RenderOptions.SetClearTypeHint(WindowRoot, opacity >= 0.999 ? ClearTypeHint.Enabled : ClearTypeHint.Auto);
        TextOptions.SetTextRenderingMode(WindowRoot, opacity >= 0.999 ? TextRenderingMode.ClearType : TextRenderingMode.Grayscale);
    }

    /// <summary>在替换主题资源前保留一帧旧画面, 供切换后淡出.</summary>
    internal void CaptureThemeTransition()
    {
        _themeTransitionVersion++;
        if (!Motion.Enabled || !IsLoaded || WindowState == WindowState.Minimized || WindowRoot.ActualWidth <= 0 || WindowRoot.ActualHeight <= 0)
        {
            ClearThemeTransition();
            return;
        }

        Matrix scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        // 限制主题过渡截图的像素数, 避免高分屏上同时持有两张全尺寸图像.
        ClearThemeTransition();
        double pixels = WindowRoot.ActualWidth * WindowRoot.ActualHeight * scale.M11 * scale.M22;
        double ratio = Math.Min(1, Math.Sqrt(2_073_600d / pixels));
        scale.Scale(ratio, ratio);
        int width = (int)Math.Ceiling(WindowRoot.ActualWidth * scale.M11);
        int height = (int)Math.Ceiling(WindowRoot.ActualHeight * scale.M22);
        if (width <= 0 || height <= 0)
        {
            ClearThemeTransition();
            return;
        }

        double opacity = WindowRoot.Opacity;
        try
        {
            // 截图与实时内容一起位于 WindowRoot 内, 由父层统一应用窗口透明度.
            WindowRoot.Opacity = 1;
            RenderTargetBitmap snapshot = new(width, height, 96 * scale.M11, 96 * scale.M22, PixelFormats.Pbgra32);
            snapshot.Render(WindowRoot);
            snapshot.Freeze();
            ThemeTransitionImage.BeginAnimation(OpacityProperty, null);
            ThemeTransitionImage.Source = snapshot;
            ThemeTransitionImage.Opacity = 1;
            ThemeTransitionImage.Visibility = Visibility.Visible;
        }
        finally
        {
            WindowRoot.Opacity = opacity;
        }
    }

    /// <summary>让旧画面逐渐露出已应用的新主题.</summary>
    internal void FadeThemeTransition()
    {
        if (ThemeTransitionImage.Source is null)
        {
            return;
        }

        int version = _themeTransitionVersion;
        Motion.FadeOut(ThemeTransitionImage, 350, () =>
        {
            if (version == _themeTransitionVersion) ClearThemeTransition();
        });
    }

    private void ClearThemeTransition()
    {
        ThemeTransitionImage.Visibility = Visibility.Collapsed;
        ThemeTransitionImage.BeginAnimation(OpacityProperty, null);
        ThemeTransitionImage.Source = null;
    }

    /// <summary>按照个性化配置更新标题栏左侧文字.</summary>
    internal void ApplyTitleBar(TitleBarMode mode, string text)
    {
        TitleBarLabel.Text = mode switch
        {
            TitleBarMode.None => string.Empty,
            TitleBarMode.Text => text,
            _ => "ELCL"
        };
    }

    internal void ApplyAdministratorModeIcon(bool hidden) =>
        AdministratorModeIcon.Visibility = ToVisibility(!hidden && WindowsProcessPrivileges.IsElevated);

    /// <summary>在左下角显示一条不阻塞操作的通知.</summary>
    internal void ShowToast(ToastNotification notification) => ToastHost.Show(notification);

    /// <summary>从启动页的无版本入口打开原版游戏下载页面.</summary>
    internal void OpenDownloadPage()
    {
        if (DownloadNavigation.Visibility == Visibility.Visible) DownloadNavigation.IsChecked = true;
    }

    /// <summary>从启动页打开本地游戏版本选择.</summary>
    internal void OpenVersionSelection()
    {
        if (ReferenceEquals(_activeRoute, _routes[ShellSection.Launch].Value)) ShowVersionSelection();
    }

    private void ShowVersionSelection()
    {
        VersionSelector.PrepareForOpen();
        ApplyShellRoute(_versionSelectionRoute.Value);
        int routeVersion = _routeVersion;
        _ = Dispatcher.InvokeAsync(() =>
        {
            if (routeVersion == _routeVersion) _ = VersionSelector.LoadForRouteAsync();
        }, DispatcherPriority.Background);
        App.Logger.Information("Navigation", "打开版本选择.");
    }

    /// <summary>从启动页打开账户管理.</summary>
    internal void OpenAccountManagement()
    {
        AccountsView.FocusCurrentAccount();
        OpenSecondaryPage(AccountManagementPage, AccountManagementTitle, "账户管理");
    }

    private void OpenSecondaryPage(FrameworkElement page, FrameworkElement title, string name)
    {
        if (page.Visibility == Visibility.Visible)
        {
            return;
        }

        ++_secondaryPageTransitionVersion;
        page.IsHitTestVisible = true;
        TaskManagerButton.Visibility = Visibility.Collapsed;
        PrimaryTitle.Visibility = Visibility.Collapsed;
        TopNavigationHost.Visibility = Visibility.Collapsed;
        title.Visibility = Visibility.Visible;
        title.Opacity = 1;
        Motion.Play(title, OpacityProperty, 0, 1, 190);
        page.Visibility = Visibility.Visible;
        UpdateVisiblePageLayers();
        Motion.Enter(page);
        UpdateTaskManagerButton();
        App.Logger.Information("Navigation", $"打开{name}.");
    }

    private void CloseVersionSelection_Click(object sender, RoutedEventArgs e) => CloseVersionSelection();

    private void CloseAccountManagement_Click(object sender, RoutedEventArgs e) => CloseSecondaryPage(AccountManagementPage, AccountManagementTitle, "账户管理");

    private void CloseVersionSelection()
    {
        if (!IsSelectingVersion) return;
        ApplyShellRoute(_routes[ShellSection.Launch].Value);
        App.Logger.Information("Navigation", "关闭版本选择.");
    }

    private void CloseSecondaryPage(FrameworkElement page, FrameworkElement title, string name)
    {
        if (page.Visibility != Visibility.Visible || !page.IsHitTestVisible)
        {
            return;
        }

        // 退场期间不再响应页面点击, 重复关闭也不能重启动画.
        page.IsHitTestVisible = false;
        UpdateTaskManagerButton();
        int version = ++_secondaryPageTransitionVersion;
        Motion.Move(title, OpacityProperty, title.Opacity, 0, 170);
        Motion.Play(page.RenderTransform, TranslateTransform.YProperty, 0, -8, 190);
        Motion.FadeOut(page, 190, () =>
        {
            if (version != _secondaryPageTransitionVersion)
            {
                return;
            }

            page.BeginAnimation(OpacityProperty, null);
            page.RenderTransform.BeginAnimation(TranslateTransform.YProperty, null);
            page.Visibility = Visibility.Collapsed;
            UpdateVisiblePageLayers();
            page.IsHitTestVisible = true;
            page.Opacity = 1;
            title.BeginAnimation(OpacityProperty, null);
            title.Visibility = Visibility.Collapsed;
            UpdateShellRouteTitle();
            Motion.Play(PrimaryTitle, OpacityProperty, 0, 1, 170);
            if (TopNavigationHost.Visibility == Visibility.Visible)
                Motion.Play(TopNavigationHost, OpacityProperty, 0, 1, 170);
            UpdateTaskManagerButton();
        });
        App.Logger.Information("Navigation", $"关闭{name}.");
    }

    private void OnVersionChosen(LocalMinecraftVersion version)
    {
        if (!IsSelectingVersion || !VersionSelector.IsVisible) return;

        CloseVersionSelection();
    }

    private void OnBedrockVersionChosen(BedrockInstalledPackage package)
    {
        if (!IsSelectingVersion || !VersionSelector.IsVisible) return;

        App.Logger.Information("Bedrock", $"已选择基岩版: {package.Name}, 包版本={package.PackageVersion}.");
        CloseVersionSelection();
    }

    private void UpdateTaskManagerButton()
    {
        TaskManagerButton.Visibility = TaskManagerPage.Visibility == Visibility.Visible
            || AccountManagementPage.Visibility == Visibility.Visible
            || App.Tasks.Tasks.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnTasksChanged()
    {
        UpdateTaskManagerButton();
        if (App.Tasks.Tasks.Count == 0 && TaskManagerPage.Visibility == Visibility.Visible && !TasksView.IsShowingGameLog)
        {
            CloseTaskManager();
        }
    }

    private void OpenTaskManager_Click(object sender, RoutedEventArgs e)
    {
        _taskManagerClosing = false;
        TaskManagerButton.Visibility = Visibility.Collapsed;
        PrimaryTitle.Visibility = Visibility.Collapsed;
        TopNavigationHost.Visibility = Visibility.Collapsed;
        VersionSelectionTitle.Visibility = Visibility.Collapsed;
        VersionSettingsTitle.Visibility = Visibility.Collapsed;
        TaskTitle.Visibility = Visibility.Visible;
        _ = TasksView;
        TaskManagerPage.Visibility = Visibility.Visible;
        UpdateVisiblePageLayers();
        Motion.Enter(TaskManagerPage);
        App.Logger.Information("Navigation", "打开任务管理.");
    }

    private void CloseTaskManager_Click(object sender, RoutedEventArgs e) => BackFromTaskManager();

    private void BackFromTaskManager()
    {
        if (TasksView.IsShowingGameLog) TasksView.CloseGameLog();
        else CloseTaskManager();
    }

    private void CloseTaskManager()
    {
        if (_taskManagerClosing || TaskManagerPage.Visibility != Visibility.Visible)
        {
            return;
        }

        _taskManagerClosing = true;
        Motion.FadeOut(TaskManagerPage, 170, () =>
        {
            TaskManagerPage.BeginAnimation(OpacityProperty, null);
            TaskManagerPage.Visibility = Visibility.Collapsed;
            UpdateVisiblePageLayers();
            TaskManagerPage.Opacity = 1;
            TaskTitle.Visibility = Visibility.Collapsed;
            UpdateShellRouteTitle();
            _taskManagerClosing = false;
            UpdateTaskManagerButton();
        });
        App.Logger.Information("Navigation", "关闭任务管理.");
    }

    /// <summary>在主窗口内显示弹窗, 并等待用户确认或取消.</summary>
    internal async Task<bool> ShowDialogAsync(string title, string message, LauncherDialogLevel level,
        bool requiresConfirmation, string confirmText, string? inputText = null, Func<string, string?>? inputValidator = null,
        Action<string>? inputConfirmed = null, IReadOnlyList<LauncherDialogAction>? actions = null, CancellationToken cancellationToken = default,
        FrameworkElement? body = null, Action<LauncherDialogView>? configureBody = null)
    {
        await _dialogGate.WaitAsync(cancellationToken);
        try
        {
            if (!IsVisible || Dispatcher.HasShutdownStarted) return false;
            TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            void Complete(bool confirmed) => completion.TrySetResult(confirmed);
            void OnDialogWindowClosed(object? sender, EventArgs e) => completion.TrySetResult(false);
            var dialog = GetOverlay<LauncherDialogView>(DialogOverlay);
            dialog.Completed += Complete;
            Closed += OnDialogWindowClosed;
            try
            {
                dialog.Configure(title, message, level, requiresConfirmation, confirmText, inputText, inputValidator, actions);
                TopNavigationHost.IsHitTestVisible = false;
                WindowControls.IsHitTestVisible = false;
                DialogOverlay.Visibility = Visibility.Visible;
                if (body is ListBox list) dialog.CustomList.Content = list;
                else dialog.CustomBody.Content = body;
                configureBody?.Invoke(dialog);
                dialog.DialogScroll.ScrollToTop();
                dialog.Open();
                bool confirmed = await completion.Task.WaitAsync(cancellationToken);
                if (confirmed) inputConfirmed?.Invoke(dialog.InputValue);
                return confirmed;
            }
            finally
            {
                dialog.CancelButton.SetResourceReference(ContentControl.ContentProperty, "I18n.common.cancel");
                dialog.CustomList.Content = null;
                dialog.CustomBody.Content = null;
                dialog.Completed -= Complete;
                Closed -= OnDialogWindowClosed;
                DialogOverlay.Visibility = Visibility.Collapsed;
                dialog.SetActions(null);
                TopNavigationHost.IsHitTestVisible = true;
                WindowControls.IsHitTestVisible = true;
            }
        }
        finally
        {
            _dialogGate.Release();
        }
    }

    private void PrimaryNavigation_Checked(object sender, RoutedEventArgs e)
    {
        if (
            sender is not RadioButton { Tag: string sectionName, Visibility: Visibility.Visible } button ||
            !Enum.TryParse(sectionName, out ShellSection section) ||
            !_routes.TryGetValue(section, out Lazy<ShellRoute>? route)
        )
        {
            return;
        }

        _selectedNavigationButton = button;
        ApplyShellRoute(route.Value);
        App.Logger.Information("Navigation", $"打开主页面: {section}");

        if (_navigationIndicatorReady && TopNavigationHost.IsVisible)
        {
            MoveNavigationIndicator(_selectedNavigationButton, true);
        }
    }

    private void UpdateShellRouteTitle()
    {
        bool showRoute = TaskManagerPage.Visibility != Visibility.Visible && AccountManagementPage.Visibility != Visibility.Visible;
        bool selecting = IsSelectingVersion;
        bool settings = IsEditingVersion;
        VersionSelectionTitle.Visibility = showRoute && selecting ? Visibility.Visible : Visibility.Collapsed;
        VersionSettingsTitle.Visibility = showRoute && settings ? Visibility.Visible : Visibility.Collapsed;
        bool showPrimaryTitle = showRoute && !selecting && !settings;
        PrimaryTitle.Visibility = ToVisibility(showPrimaryTitle);
        TopNavigationHost.Visibility = ToVisibility(showPrimaryTitle && HasExtraPrimaryPages);
    }

    private void ApplyShellRoute(ShellRoute route)
    {
        if (ReferenceEquals(_activeRoute, route)) return;
        if (IsSelectingVersion) VersionSelector.CancelPendingScan();
        _activeRoute = route;
        _routeVersion++;

        PrimaryPageLayer.SetSidebarWidth(route.SidebarWidth);
        SidebarHost.Content = route.Sidebar;
        PageHost.Content = route.Page;
        UpdateShellRouteTitle();
        UpdateModpackDropTarget();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        UpdateWindowClip();
        InitializeLauncherBackground();
        if (App.Settings.IsBedrockSelected) _ = VersionSelector.RestoreBedrockSelectionAsync();
        _navigationIndicatorReady = true;
        if (TopNavigationHost.IsVisible) MoveNavigationIndicator(_selectedNavigationButton ?? LaunchNavigation, false);
    }

    private void WindowRoot_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateWindowClip();

    private void UpdateWindowClip()
    {
        // 外层统一裁剪内容和覆盖层, 最大化时无需额外裁剪.
        if (WindowState == WindowState.Maximized)
        {
            ShellRoot.Clip = null;
            return;
        }
        var bounds = new Rect(0, 0, ShellRoot.ActualWidth, ShellRoot.ActualHeight);
        if (ShellRoot.Clip is RectangleGeometry clip) clip.Rect = bounds;
        else ShellRoot.Clip = new RectangleGeometry(bounds, 10, 10);
    }

    private void TopNavigationHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_navigationIndicatorReady && TopNavigationHost.IsVisible && _selectedNavigationButton is not null)
        {
            MoveNavigationIndicator(_selectedNavigationButton, false);
        }
    }

    private void MoveNavigationIndicator(RadioButton button, bool animate)
    {
        double targetX = button.TransformToAncestor(TopNavigationHost).Transform(new Point(button.ActualWidth / 2, 0)).X - NavigationIndicator.Width / 2;

        if (!animate || !Motion.Enabled)
        {
            NavigationIndicatorOffset.BeginAnimation(TranslateTransform.XProperty, null);
            NavigationIndicatorOffset.X = targetX;
            NavigationIndicator.Opacity = 1;
            return;
        }

        Motion.Select(NavigationIndicatorOffset, TranslateTransform.XProperty, targetX);
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(WindowMessageHook);
        int renderingPolicy = DwmncrpDisabled;
        int borderColor = DwmColorNone;

        _ = DwmSetWindowAttribute(handle, DwmwaNcRenderingPolicy, ref renderingPolicy, sizeof(int));
        _ = DwmSetWindowAttribute(handle, DwmwaBorderColor, ref borderColor, sizeof(int));
    }

    private IntPtr WindowMessageHook(
        IntPtr windowHandle,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (message is WmEnterSizeMove or WmExitSizeMove)
        {
            SetWindowMoveSizeActive(message == WmEnterSizeMove);
            return IntPtr.Zero;
        }

        if (message != WmGetMinMaxInfo)
        {
            return IntPtr.Zero;
        }

        IntPtr monitorHandle = MonitorFromWindow(windowHandle, MonitorDefaultToNearest);
        if (monitorHandle == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var monitor = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitorHandle, ref monitor))
        {
            return IntPtr.Zero;
        }

        // 工作区已排除任务栏, 任务栏在屏幕任意边缘时都应留出空间.
        MinMaxInfo bounds = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        bounds.MaxPosition = new NativePoint(monitor.WorkArea.Left - monitor.MonitorArea.Left, monitor.WorkArea.Top - monitor.MonitorArea.Top);
        bounds.MaxSize = new NativePoint(monitor.WorkArea.Right - monitor.WorkArea.Left, monitor.WorkArea.Bottom - monitor.WorkArea.Top);
        Matrix scale = HwndSource.FromHwnd(windowHandle)?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        bounds.MinTrackSize = new NativePoint(
            Math.Max(bounds.MinTrackSize.X, (int)Math.Ceiling(MinWidth * scale.M11)),
            Math.Max(bounds.MinTrackSize.Y, (int)Math.Ceiling(MinHeight * scale.M22))
        );
        Marshal.StructureToPtr(bounds, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (FindVisualParent<ButtonBase>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            if (DialogOverlay.Visibility != Visibility.Visible)
            {
                ToggleMaximize();
            }

            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
        {
            if (WindowState == WindowState.Maximized)
            {
                _maximizedDragStart = e.GetPosition(this);
                TitleBar.CaptureMouse();
                return;
            }

            App.Logger.Debug("Window", "开始拖动窗口.");
            DragMove();
        }
    }

    private void TitleBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (_maximizedDragStart is not { } start)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndMaximizedDrag();
            return;
        }

        Point current = e.GetPosition(this);
        if (Math.Abs(current.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(current.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        // 还原前记录鼠标的屏幕位置, 让还原后的标题栏保持在鼠标下方.
        Point screenPoint = PointToScreen(current);
        Point logicalScreenPoint = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice.Transform(screenPoint) ?? screenPoint;
        double horizontalRatio = Math.Clamp(start.X / ActualWidth, 0, 1);
        double restoredWidth = RestoreBounds.Width;

        App.Logger.Information("Window", "从最大化状态拖动还原窗口.");
        EndMaximizedDrag();
        SystemCommands.RestoreWindow(this);
        Left = logicalScreenPoint.X - restoredWidth * horizontalRatio;
        Top = logicalScreenPoint.Y - 20;
        e.Handled = true;

        // 用同一次鼠标按下进入系统拖动循环, 避免还原后必须重新点击.
        _ = ReleaseCapture();
        _ = SendMessage(
            new WindowInteropHelper(this).Handle,
            WmNcLeftButtonDown,
            new IntPtr(HitTestCaption),
            IntPtr.Zero
        );
    }

    private void TitleBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        EndMaximizedDrag();
    }

    private void EndMaximizedDrag()
    {
        _maximizedDragStart = null;
        if (TitleBar.IsMouseCaptured)
        {
            TitleBar.ReleaseMouseCapture();
        }
    }

    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        App.Logger.Information("Window", "最小化窗口.");
        SystemCommands.MinimizeWindow(this);
    }

    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        ToggleMaximize();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        App.Logger.Information("Window", "关闭窗口.");
        SystemCommands.CloseWindow(this);
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        UpdateWindowClip();
        MaximizeGlyph.Data = WindowState == WindowState.Maximized ? LauncherIcons.Restore : LauncherIcons.Maximize;
        UpdateBackgroundPlayback();
        App.Logger.Information("Window", $"窗口状态: {WindowState}");
    }

    private void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }

    private static T? FindVisualParent<T>(DependencyObject? child)
        where T : DependencyObject
    {
        while (child is not null)
        {
            if (child is T parent)
            {
                return parent;
            }

            child = VisualTreeHelper.GetParent(child);
        }

        return null;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr windowHandle,
        int attribute,
        ref int attributeValue,
        int attributeSize);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr windowHandle, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendMessage(
        IntPtr windowHandle,
        int message,
        IntPtr wParam,
        IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitorHandle, ref MonitorInfo monitorInfo);

    // 以下字段由 Win32 互操作封送填充, 编译器无法识别赋值过程.
#pragma warning disable CS0649
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint(int x, int y)
    {
        public int X = x;
        public int Y = y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect MonitorArea;
        public NativeRect WorkArea;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }
#pragma warning restore CS0649
}
