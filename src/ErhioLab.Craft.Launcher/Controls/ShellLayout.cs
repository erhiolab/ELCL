using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ErhioLab.Craft.Launcher.Controls;

/// <summary>全局侧栏随分隔线伸缩, 主体按目标宽度排版并跟随左边缘移动.</summary>
public sealed class ShellLayout : Panel
{
    private double _requestedWidth;
    private double _targetWidth;
    private double _displayWidth;
    private double _startWidth;
    private double _elapsed;
    private double _duration;
    private TimeSpan? _lastFrame;
    private bool _moving;
    private bool _sizingSidebar;

    public ShellLayout()
    {
        Unloaded += (_, _) => FinishTransition();
        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible) FinishTransition();
        };
    }

    internal void SetSidebarWidth(double width)
    {
        _requestedWidth = width;
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (InternalChildren.Count != 2) return default;
        UIElement sidebar = InternalChildren[0];
        UIElement page = InternalChildren[1];
        double target = _requestedWidth;
        if (target == 0)
        {
            sidebar.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            target = Math.Max(135, sidebar.DesiredSize.Width);
        }
        if (_targetWidth != target) SetTarget(target);
        sidebar.Measure(new Size(_displayWidth, availableSize.Height));
        page.Measure(new Size(Math.Max(0, availableSize.Width - target), availableSize.Height));
        return new Size(target + page.DesiredSize.Width, Math.Max(sidebar.DesiredSize.Height, page.DesiredSize.Height));
    }

    private void SetTarget(double target)
    {
        _targetWidth = target;
        _duration = Motion.Duration(360).TotalMilliseconds;
        if (_duration <= 0 || !IsVisible || _displayWidth <= 0 || Math.Abs(target - _displayWidth) < 0.5
            || Window.GetWindow(this)?.WindowState == WindowState.Minimized)
        {
            FinishTransition();
            return;
        }

        _startWidth = _displayWidth;
        _elapsed = 0;
        if (_moving) return;
        _moving = true;
        _lastFrame = null;
        CompositionTarget.Rendering += Advance;
    }

    private void Advance(object? sender, EventArgs args)
    {
        var now = ((RenderingEventArgs)args).RenderingTime;
        double delta = (now - (_lastFrame ?? now)).TotalMilliseconds;
        _lastFrame = now;
        if (delta <= 0 || !_moving) return;
        // 只累计实际绘制帧. 首次加载或偶发长帧不能一次跳过整段缓动.
        _elapsed += Math.Min(delta, 32);
        if (_elapsed >= _duration || !Motion.Enabled)
        {
            FinishTransition();
            return;
        }
        _displayWidth = _startWidth + (_targetWidth - _startWidth) * Motion.SidebarProgress(_elapsed / _duration);
        InvalidateArrange();
    }

    private void FinishTransition()
    {
        if (_moving) CompositionTarget.Rendering -= Advance;
        _moving = false;
        _displayWidth = _targetWidth;
        InvalidateArrange();
    }

    protected override void OnChildDesiredSizeChanged(UIElement child)
    {
        // 缓动帧中的宽度变化不改变 ShellLayout 的目标尺寸.
        if (_sizingSidebar && child == InternalChildren[0]) return;
        base.OnChildDesiredSizeChanged(child);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (InternalChildren.Count != 2) return finalSize;
        double width = _displayWidth;
        if (UseLayoutRounding)
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            width = Math.Round(width * scale) / scale;
        }
        // 每帧只更新侧栏的可用尺寸. 主页面和外层窗口保持原有测量结果.
        _sizingSidebar = true;
        try { InternalChildren[0].Measure(new Size(width, finalSize.Height)); }
        finally { _sizingSidebar = false; }
        InternalChildren[0].Arrange(new Rect(0, 0, width, finalSize.Height));
        InternalChildren[1].Arrange(new Rect(width, 0, Math.Max(0, finalSize.Width - _targetWidth), finalSize.Height));
        return finalSize;
    }
}
