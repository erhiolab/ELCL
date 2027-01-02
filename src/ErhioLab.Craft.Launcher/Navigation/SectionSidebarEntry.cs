using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using ErhioLab.Craft.Launcher.Icons;
using ErhioLab.Craft.Launcher.Localization;

namespace ErhioLab.Craft.Launcher.Navigation;

/// <summary>为侧栏模板提供可识别的导航项数据.</summary>
internal sealed class SectionSidebarEntry : INotifyPropertyChanged
{
    private Visibility _visibility = Visibility.Visible;
    private bool _isSelected;
    private long? _lastRefreshClick;

    internal bool TryRequestAction()
    {
        if (!Item.CanRefresh) return true;
        long now = Environment.TickCount64;
        long? previous = _lastRefreshClick;
        _lastRefreshClick = now;
        // 首次立即响应, 连点停止半秒后才允许再次刷新同一栏.
        return previous is null || now - previous.Value >= 500;
    }

    public SectionSidebarEntry(SectionSidebarItem item, bool isSelected, string groupName)
    {
        Item = item;
        _isSelected = isSelected;
        GroupName = groupName;
    }

    internal void RefreshLanguage()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(GroupTitle)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ActionToolTip)));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public SectionSidebarItem Item { get; }
    public Visibility Visibility
    {
        get => _visibility;
        set
        {
            if (_visibility == value) return;
            _visibility = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Visibility)));
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }
    public string GroupName { get; }
    /// <summary>侧栏显示的名称.</summary>
    public string Title => LocalizationManager.Get(Item.Title);
    public string GroupTitle => Item.GroupTitleKey is { } key ? LocalizationManager.Get(key) : "";
    public bool HasGroupTitle => Item.GroupTitleKey is not null;

    /// <summary>侧栏显示的图标.</summary>
    public Geometry Icon => Item.Icon;

    /// <summary>是否显示悬浮操作按钮.</summary>
    public bool CanShowAction => Item.CanReset || Item.CanRefresh;

    /// <summary>刷新和重置使用不同的操作图标.</summary>
    public Geometry ActionIcon => Item.CanRefresh ? LauncherIcons.Refresh : LauncherIcons.Reset;

    /// <summary>操作按钮的提示文字.</summary>
    public string ActionToolTip => Item.ActionToolTipKey is { } key ? LocalizationManager.Get(key)
        : Item.CanRefresh ? LocalizationManager.Get("sidebar.refresh") : string.Format(LocalizationManager.Get("sidebar.reset"), Title);
}
