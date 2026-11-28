using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using ErhioLab.Craft.Launcher.Controls;

namespace ErhioLab.Craft.Launcher.Navigation;

internal interface IBackNavigation
{
    /// <summary>返回一层; 当前页面没有可关闭的内容时返回 false.</summary>
    bool TryGoBack();
}

internal static class BackNavigation
{
    // 只访问缓动容器的当前页, 退场中的页面不再接收返回操作.
    internal static bool TryGoBack(UIElement? page) => page switch
    {
        IBackNavigation target => target.TryGoBack(),
        AnimatedPageHost host => TryGoBack(host.CurrentPage),
        ContentControl { Content: UIElement content } => TryGoBack(content),
        _ => false
    };

    internal static bool TryInvoke(Action? action)
    {
        if (action is null) return false;
        action();
        return true;
    }

    internal static bool TryCollapse(AnimatedReveal reveal)
    {
        if (!reveal.IsExpanded) return false;
        reveal.IsExpanded = false;
        return true;
    }

    internal static void HandleEscape(KeyEventArgs args, Func<bool> goBack)
    {
        if (args.Handled || args.Key != Key.Escape || Keyboard.Modifiers != ModifierKeys.None) return;
        // 长按只返回一层, 不让系统自动重复按键连续关闭页面.
        args.Handled = args.IsRepeat || goBack();
    }
}
