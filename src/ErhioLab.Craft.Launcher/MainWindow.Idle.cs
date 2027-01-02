using System.Windows;
using System.Windows.Threading;

using ErhioLab.Craft.Launcher.Mods;

namespace ErhioLab.Craft.Launcher;

public partial class MainWindow
{
    // 只在连续失焦后执行一次, 短暂切窗不清理, 不强制移出仍在使用的工作集.
    private static void InitializeIdleCleanup(Window window)
    {
        var timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        window.Loaded += (_, _) =>
        {
            if (!window.IsActive) timer.Start();
        };
        window.Deactivated += (_, _) => timer.Start();
        window.Activated += (_, _) => timer.Stop();
        window.Closed += (_, _) => timer.Stop();
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (window.IsActive || !window.IsLoaded) return;
            CommunityMods.TrimInactiveCache();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
        };
    }
}

/// <summary>根据页面可见性和窗口最小化状态管理界面采样, 不影响后台任务.</summary>
internal static class PageSampling
{
    internal static void Observe(FrameworkElement page, Action<bool> update)
    {
        Window? owner = null;
        bool active = false;
        void Refresh(object? sender, EventArgs args)
        {
            bool next = page.IsLoaded && page.IsVisible && owner?.WindowState != WindowState.Minimized;
            if (active == next) return;
            active = next;
            update(active);
        }

        page.Loaded += (_, _) =>
        {
            owner = Window.GetWindow(page);
            if (owner is not null) owner.StateChanged += Refresh;
            Refresh(null, EventArgs.Empty);
        };
        page.IsVisibleChanged += (_, _) => Refresh(null, EventArgs.Empty);
        page.Unloaded += (_, _) =>
        {
            if (owner is not null) owner.StateChanged -= Refresh;
            owner = null;
            if (active) update(false);
            active = false;
        };
    }
}
