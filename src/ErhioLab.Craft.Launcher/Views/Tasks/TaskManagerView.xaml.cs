using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;

using ErhioLab.Craft.Launcher.Tasks;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.Navigation;

namespace ErhioLab.Craft.Launcher.Views.Tasks;

/// <summary>展示所有下载和安装任务的统一入口.</summary>
public partial class TaskManagerView
{
    private readonly UIElement _overview;
    private readonly AnimatedPageHost _pageHost;
    private GameLogView? _gameLog;
    private bool _summaryQueued;
    private bool? _gamesOnly;
    internal bool IsShowingGameLog { get; private set; }
    internal event Action? GameLogClosed;

    public TaskManagerView()
    {
        InitializeComponent();
        _overview = (UIElement)Content;
        Content = null;
        _pageHost = new AnimatedPageHost(_overview);
        Content = _pageHost;
        _overview.IsVisibleChanged += (_, _) =>
        {
            TaskList.DataContext = _overview.IsVisible ? App.Tasks : null;
            if (_overview.IsVisible) UpdateSummary();
        };
        App.Tasks.Tasks.CollectionChanged += Tasks_CollectionChanged;
        LocalizationManager.Changed += (_, _) =>
        {
            foreach (LauncherTask task in App.Tasks.Tasks) task.RefreshLocalization();
            UpdateSummary();
        };
        foreach (LauncherTask task in App.Tasks.Tasks)
        {
            task.PropertyChanged += Task_PropertyChanged;
        }
        UpdateSummary();
    }

    private void GameLog_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: LauncherTask { CanViewLog: true } task }) return;
        if (_gameLog is null)
        {
            _gameLog = new GameLogView();
            _gameLog.BackRequested += CloseGameLog;
            _gameLog.Unloaded += (_, _) =>
            {
                if (!IsShowingGameLog) _gameLog.CloseFile();
            };
        }
        _gameLog.ShowTask(task);
        IsShowingGameLog = true;
        _pageHost.Navigate(_gameLog);
    }

    internal void CloseGameLog()
    {
        if (!IsShowingGameLog) return;
        IsShowingGameLog = false;
        _pageHost.Navigate(_overview, back: true);
        if (!_gameLog!.IsLoaded) _gameLog.CloseFile();
        UpdateSummary();
        App.Logger.Information("GameLogs", "关闭实例日志并返回任务列表.");
        GameLogClosed?.Invoke();
    }

    private void Tasks_CollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
        {
            foreach (LauncherTask task in e.OldItems) task.PropertyChanged -= Task_PropertyChanged;
        }
        if (e.NewItems is not null)
        {
            foreach (LauncherTask task in e.NewItems) task.PropertyChanged += Task_PropertyChanged;
        }
        UpdateSummary();
    }

    private void Task_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LauncherTask.Progress) or nameof(LauncherTask.SpeedBytesPerSecond)
            or nameof(LauncherTask.RemainingFiles) or nameof(LauncherTask.Status))
        {
            if (_summaryQueued || !IsVisible || IsShowingGameLog) return;
            _summaryQueued = true;
            _ = Dispatcher.InvokeAsync(() =>
            {
                _summaryQueued = false;
                UpdateSummary();
            }, System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void UpdateSummary()
    {
        if (!IsVisible || IsShowingGameLog) return;
        int operations = 0, active = 0, runningGames = 0, remaining = 0;
        long speed = 0;
        double total = 0, activeTotal = 0;
        foreach (var task in App.Tasks.Tasks)
        {
            if (task.IsRunningGame)
            {
                if (task.IsActive) runningGames++;
                continue;
            }
            operations++;
            total += task.Progress;
            if (!task.IsActive) continue;
            active++;
            activeTotal += task.Progress;
            speed += task.SpeedBytesPerSecond;
            remaining += task.RemainingFiles;
        }
        bool gamesOnly = operations == 0 && runningGames > 0;
        double progress = active > 0 ? activeTotal / active : operations > 0 ? total / operations : 0;
        OverallProgressBar.Value = progress;
        OverallProgressBar.Visibility = gamesOnly ? Visibility.Collapsed : Visibility.Visible;
        if (_gamesOnly != gamesOnly)
        {
            _gamesOnly = gamesOnly;
            OverallProgressLabel.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty,
                gamesOnly ? "I18n.gameTask.runningSummary" : "I18n.taskManager.overallProgress");
        }
        OverallProgressText.Text = gamesOnly ? runningGames.ToString() : $"{progress:0.0}%";
        SpeedText.Text = DataSizeFormatter.Format(speed, App.Settings.MemoryUnit, "0.##", minimumPower: 1) + "/s";
        RemainingFilesText.Text = remaining.ToString();
        EmptyText.Visibility = App.Tasks.Tasks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void TaskAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: LauncherTask task })
        {
            await App.Tasks.CancelOrRemoveAsync(task);
        }
    }
}
