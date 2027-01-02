using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

using ErhioLab.Craft.Launcher.Settings;

namespace ErhioLab.Craft.Launcher;

/// <summary>以一次切页为基准, 保留各类动效之间的时长比例.</summary>
internal static class Motion
{
    internal static bool Enabled => App.Settings.AnimationDurationMs > 0 && SystemParameters.ClientAreaAnimation;
    internal static double Scale => Enabled ? (double)App.Settings.AnimationDurationMs / LauncherSettings.DefaultAnimationDurationMs : 0;
    internal static TimeSpan Duration(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds * Scale);
    // 实时数值需要在下一次采样前稳定下来. 返回基准时长, 由 Play 统一应用倍率.
    internal static TimeSpan SampleTransition(double intervalMs)
    {
        double scale = Scale;
        return scale > 0 ? TimeSpan.FromMilliseconds(Math.Min(600, intervalMs * 0.8 / scale)) : TimeSpan.Zero;
    }

    private static readonly CubicEase Ease = CreateEase();
    private static readonly BackEase SelectionEase = CreateBackEase(0.45);
    private static readonly BackEase SidebarEase = CreateBackEase(0.55);
    private static readonly BackEase PageEase = CreateBackEase(0.28);

    private static BackEase CreateBackEase(double amplitude)
    {
        var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = amplitude };
        ease.Freeze();
        return ease;
    }

    internal static double SidebarProgress(double progress) => SidebarEase.Ease(progress);

    internal static void Select(TranslateTransform offset, DependencyProperty axis, double to) =>
        Slide(offset, axis, to, 320, SelectionEase);

    internal static void SlidePage(TranslateTransform offset, double to) =>
        Slide(offset, TranslateTransform.XProperty, to, 260, to == 0 ? PageEase : null);

    private static void Slide(TranslateTransform offset, DependencyProperty axis, double to, int milliseconds, BackEase? curve)
    {
        double from = (double)offset.GetValue(axis);
        double distance = Math.Abs(from - to);
        if (!Enabled || distance < 0.5)
        {
            Snap(offset, axis, to);
            return;
        }

        var animation = Transition(from, to, milliseconds);
        if (curve is not null) animation.EasingFunction = curve;
        Start(offset, axis, animation);
        offset.SetValue(axis, to);
    }

    internal static void Snap<T>(T target, DependencyProperty property, double value)
        where T : DependencyObject, IAnimatable
    {
        target.BeginAnimation(property, null);
        target.SetValue(property, value);
    }

    private static CubicEase CreateEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    internal static DoubleAnimation Transition(double from, double to, double milliseconds) =>
        new(from, to, Duration(milliseconds)) { EasingFunction = Ease, FillBehavior = FillBehavior.Stop };

    internal static void Play(IAnimatable target, DependencyProperty property, double from, double to, double milliseconds)
    {
        if (milliseconds > 0 && Enabled && from != to)
            Start(target, property, Transition(from, to, milliseconds));
        else
            target.BeginAnimation(property, null);
    }

    // 布局完成后才启动的动画也要立刻呈现起点, 避免首帧先显示终点再倒退.
    internal static void Start(IAnimatable target, DependencyProperty property, DoubleAnimation animation)
    {
        AnimationClock clock = animation.CreateClock();
        target.ApplyAnimationClock(property, clock);
        clock.Controller!.SeekAlignedToLastTick(TimeSpan.Zero, TimeSeekOrigin.BeginTime);
        // 从下一次渲染计时, 不把上一次渲染后加载新页面的耗时扣进动画.
        clock.Controller.Begin();
    }

    internal static void Move<T>(T target, DependencyProperty property, double from, double to, int milliseconds)
        where T : DependencyObject, IAnimatable
    {
        // 动画会使 SetCurrentValue 的临时值失效. 这些属性由控件自己持有,
        // 将终点写入本地基值, Stop 或中途替换时都不会回到上一帧的起点.
        Play(target, property, from, to, milliseconds);
        target.SetValue(property, to);
    }

    private static readonly DependencyProperty ExpansionProperty =
        DependencyProperty.RegisterAttached("Expansion", typeof(object), typeof(Motion));

    // 高度仅用于确实需要推开相邻控件的展开区. 折叠时不测量内容, 快速反向时丢弃旧回调.
    internal static void Expand(FrameworkElement host, bool expanded, int milliseconds,
        double? measured = null, Action? finished = null)
    {
        double start = host.ActualHeight;
        host.BeginAnimation(FrameworkElement.HeightProperty, null);
        host.ClearValue(ExpansionProperty);
        host.Height = expanded ? double.NaN : 0;
        if (!Enabled || !host.IsLoaded)
        {
            finished?.Invoke();
            return;
        }
        if (expanded && measured is null)
        {
            host.Measure(new Size(Math.Max(host.ActualWidth, 100), double.PositiveInfinity));
            measured = host.DesiredSize.Height;
        }
        double end = expanded ? measured.GetValueOrDefault() : 0;
        if (Math.Abs(start - end) < 0.5)
        {
            finished?.Invoke();
            return;
        }
        var token = new object();
        host.SetValue(ExpansionProperty, token);
        var animation = Transition(start, end, milliseconds);
        animation.Completed += (_, _) =>
        {
            if (!ReferenceEquals(host.GetValue(ExpansionProperty), token)) return;
            host.ClearValue(ExpansionProperty);
            host.BeginAnimation(FrameworkElement.HeightProperty, null);
            finished?.Invoke();
        };
        Start(host, FrameworkElement.HeightProperty, animation);
    }

    // 先写入最终值. 关闭动效时同步收尾, 无需等待下一次渲染.
    internal static void FadeOut(UIElement target, int milliseconds, Action finished)
    {
        double opacity = target.Opacity;
        target.Opacity = 0;
        if (!Enabled || opacity <= 0)
        {
            target.BeginAnimation(UIElement.OpacityProperty, null);
            finished();
            return;
        }
        var fade = Transition(opacity, 0, milliseconds);
        fade.Completed += (_, _) => finished();
        Start(target, UIElement.OpacityProperty, fade);
    }

    internal static void Enter(FrameworkElement page)
    {
        var offset = new TranslateTransform();
        page.RenderTransform = offset;
        page.Opacity = 1;
        Play(page, UIElement.OpacityProperty, 0, 1, 220);
        Play(offset, TranslateTransform.YProperty, 14, 0, 220);
    }

    internal static event Action? Changed;
    internal static void NotifyChanged() => Changed?.Invoke();
}

/// <summary>样式中的时间线会被冻结并复用, 在创建时钟时读取当前设置.</summary>
public sealed class MotionAnimation : DoubleAnimation
{
    public static readonly DependencyProperty MillisecondsProperty =
        DependencyProperty.Register(nameof(Milliseconds), typeof(double), typeof(MotionAnimation));

    public double Milliseconds
    {
        get => (double)GetValue(MillisecondsProperty);
        set => SetValue(MillisecondsProperty, value);
    }

    protected override Freezable CreateInstanceCore() => new MotionAnimation();
    protected override Duration GetNaturalDurationCore(Clock clock) => Motion.Duration(Milliseconds);
}
