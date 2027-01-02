using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace ErhioLab.Craft.Launcher.Controls;

/// <summary>仅当不定进度条可见时运行循环, 卸载时释放时钟及设置订阅.</summary>
public sealed class ProgressPulse : Border
{
    public ProgressPulse()
    {
        Loaded += (_, _) =>
        {
            Motion.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            Motion.Changed -= Refresh;
            BeginAnimation(OpacityProperty, null);
        };
        IsVisibleChanged += (_, _) => Refresh();
    }

    private void Refresh()
    {
        BeginAnimation(OpacityProperty, IsLoaded && IsVisible && Motion.Enabled
            ? new DoubleAnimation(0.2, 0.85, Motion.Duration(800))
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                RepeatBehavior = RepeatBehavior.Forever,
                AutoReverse = true
            }
            : null);
    }
}
