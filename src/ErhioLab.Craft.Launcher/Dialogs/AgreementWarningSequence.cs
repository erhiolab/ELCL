using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

using ErhioLab.Craft.Launcher.Localization;

namespace ErhioLab.Craft.Launcher.Dialogs;

/// <summary>以非模态窗口播放一次阅读提醒, 不抢焦点也不拦截确认流程.</summary>
internal sealed class AgreementWarningSequence
{
    private const uint MonitorDefaultToNearest = 2;
    private const int WarningIconId = 32515;
    private const uint PositionOnly = 0x0001 | 0x0004 | 0x0010;

    private static readonly (int Column, int Row)[] Positions =
    [
        (-1, -1), (1, 1), (1, -1), (-1, 1),
        (0, -1), (1, 0), (0, 1), (-1, 0)
    ];

    private readonly Window _owner;
    private readonly NativeRect _ownerBounds;
    private readonly NativeRect _workArea;
    private readonly ImageSource? _icon;
    private readonly List<Window> _windows = [];
    private readonly DispatcherTimer _timer;
    private int _next;
    private bool _stopped;

    private AgreementWarningSequence(Window owner, NativeRect ownerBounds, NativeRect workArea)
    {
        _owner = owner;
        _ownerBounds = ownerBounds;
        _workArea = workArea;
        nint iconHandle = LoadIcon(nint.Zero, WarningIconId);
        // 系统图标句柄由 Windows 共享, 不由启动器销毁.
        if (iconHandle != nint.Zero)
            _icon = Imaging.CreateBitmapSourceFromHIcon(iconHandle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        _timer = new DispatcherTimer(DispatcherPriority.Background, owner.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(95)
        };
        _timer.Tick += OnTick;
        _owner.Closed += OnOwnerClosed;
    }

    internal static AgreementWarningSequence? Start(Window owner)
    {
        nint handle = new WindowInteropHelper(owner).Handle;
        nint monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == nint.Zero || !GetMonitorInfo(monitor, ref info) || !GetWindowRect(handle, out var ownerBounds)) return null;

        var sequence = new AgreementWarningSequence(owner, ownerBounds, info.WorkArea);
        sequence._timer.Start();
        return sequence;
    }

    internal void Stop()
    {
        if (_stopped) return;
        _stopped = true;
        _timer.Stop();
        _timer.Tick -= OnTick;
        _owner.Closed -= OnOwnerClosed;
        while (_windows.Count > 0) CloseLast();
    }

    private void OnOwnerClosed(object? sender, EventArgs e) => Stop();

    private void OnTick(object? sender, EventArgs e)
    {
        if (!_owner.IsVisible || SystemParameters.HighContrast || !SystemParameters.ClientAreaAnimation)
        {
            Stop();
            return;
        }

        if (_next < Positions.Length)
        {
            var (column, row) = Positions[_next++];
            ShowWarning(column, row);
            if (_next == Positions.Length) _timer.Interval = TimeSpan.FromMilliseconds(2600);
            return;
        }

        CloseLast();
        if (_windows.Count == 0) Stop();
        else _timer.Interval = TimeSpan.FromMilliseconds(90);
    }

    private void ShowWarning(int column, int row)
    {
        var content = new StackPanel { Margin = new Thickness(16, 0, 16, 0), Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (_icon is not null)
            content.Children.Add(new Image { Source = _icon, Width = 32, Height = 32, Margin = new Thickness(0, 0, 12, 0) });
        content.Children.Add(new TextBlock
        {
            Text = LocalizationManager.Get("legal.agreementWarningBody"),
            Foreground = SystemColors.WindowTextBrush,
            FontFamily = SystemFonts.MessageFontFamily,
            FontSize = SystemFonts.MessageFontSize,
            VerticalAlignment = VerticalAlignment.Center
        });

        var warning = new Window
        {
            Owner = _owner,
            Title = LocalizationManager.Get("legal.agreementWarningTitle"),
            Background = SystemColors.WindowBrush,
            Width = 232,
            Height = 104,
            ResizeMode = ResizeMode.NoResize,
            ShowActivated = false,
            ShowInTaskbar = false,
            Content = content
        };
        warning.SourceInitialized += (_, _) => PlaceWarning(new WindowInteropHelper(warning).Handle, column, row);
        warning.Closed += (_, _) => _windows.Remove(warning);
        _windows.Add(warning);
        warning.Show();
    }

    private void CloseLast()
    {
        if (_windows.Count == 0) return;
        var warning = _windows[^1];
        _windows.RemoveAt(_windows.Count - 1);
        if (warning.IsVisible) warning.Close();
    }

    private void PlaceWarning(nint handle, int column, int row)
    {
        if (!GetWindowRect(handle, out var window)) return;
        int width = window.Right - window.Left;
        int height = window.Bottom - window.Top;
        int gap = Math.Max(10, width / 18);
        // 侧边提醒贴着窗口, 上下两排对齐窗口的左边、中线和右边, 不往屏幕四角扩散.
        int x = column switch
        {
            < 0 => _ownerBounds.Left - (row == 0 ? width + gap : width / 2),
            > 0 => _ownerBounds.Right + (row == 0 ? gap : -width / 2),
            _ => _ownerBounds.Left + (_ownerBounds.Right - _ownerBounds.Left - width) / 2
        };
        int y = row switch
        {
            < 0 => _ownerBounds.Top - height - gap,
            > 0 => _ownerBounds.Bottom + gap,
            _ => _ownerBounds.Top + (_ownerBounds.Bottom - _ownerBounds.Top - height) / 2
        };

        // 空间不足就向窗口边缘靠拢, 不跨出当前显示器或盖住任务栏.
        const int screenInset = 6;
        x = Math.Clamp(x, _workArea.Left + screenInset, Math.Max(_workArea.Left + screenInset, _workArea.Right - width - screenInset));
        y = Math.Clamp(y, _workArea.Top + screenInset, Math.Max(_workArea.Top + screenInset, _workArea.Bottom - height - screenInset));
        _ = SetWindowPos(handle, nint.Zero, x, y, 0, 0, PositionOnly);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect MonitorArea, WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint name);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out NativeRect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}
