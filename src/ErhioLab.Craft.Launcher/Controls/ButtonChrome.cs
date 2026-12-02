using System.Windows;
using System.Windows.Media;

namespace ErhioLab.Craft.Launcher.Controls;

/// <summary>允许单个次级按钮覆盖悬停色, 不更换模板或缓动.</summary>
public static class ButtonChrome
{
    public static readonly DependencyProperty HoverBackgroundProperty = DependencyProperty.RegisterAttached("HoverBackground", typeof(Brush), typeof(ButtonChrome));

    public static Brush? GetHoverBackground(DependencyObject target) => (Brush?)target.GetValue(HoverBackgroundProperty);
    public static void SetHoverBackground(DependencyObject target, Brush? value) => target.SetValue(HoverBackgroundProperty, value);

    public static readonly DependencyProperty HoverBorderBrushProperty = DependencyProperty.RegisterAttached("HoverBorderBrush", typeof(Brush), typeof(ButtonChrome));

    public static Brush? GetHoverBorderBrush(DependencyObject target) => (Brush?)target.GetValue(HoverBorderBrushProperty);
    public static void SetHoverBorderBrush(DependencyObject target, Brush? value) => target.SetValue(HoverBorderBrushProperty, value);
}
