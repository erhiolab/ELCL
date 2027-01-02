using System.IO;
using System.Windows;
using System.Windows.Controls;

using ErhioLab.Craft.Launcher.Mods;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Tasks;

namespace ErhioLab.Craft.Launcher.Views.Launch;

public partial class VersionModsPage
{
    private CancellationTokenSource? _checking;

    private void CancelUpdateCheck()
    {
        _checking?.Cancel();
        _checking = null;
        UpdateProgress.Text = "";
    }

    private void ResetUpdates()
    {
        CancelUpdateCheck();
        if (IsPack) AutoTab.IsChecked = true;
        else AllMods.IsChecked = true;
        UpdatesOnly.Visibility = Visibility.Collapsed;
    }

    private void UpdateTab_Click(object sender, RoutedEventArgs e)
    {
        if (IsPack)
        {
            SwitchSource(false, null);
            return;
        }
        DetailsReveal.IsExpanded = false;
        ApplyFilter();
    }

    private void RefreshUpdateFilter()
    {
        int count = _rows.Count(row => row.Update is not null);
        AllMods.Content = AutoTab.Visibility == Visibility.Visible
            ? CommunityMods.L("localGroup")
            : string.Format(CommunityMods.L("allLocal"), _rows.Count);
        UpdatesOnly.Content = string.Format(CommunityMods.L("updatesOnly"), count);
        UpdatesOnly.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!IsPack && count == 0) AllMods.IsChecked = true;
        ApplyFilter();
        RefreshSelectionBar();
    }

    private async Task CheckUpdatesAsync()
    {
        if (IsPack || _busy || _rows.Count == 0 || _checking is not null) return;
        if (_context.GameVersion is not { Length: > 0 } game || _context.Loader is not { Length: > 0 } loader)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _checking = request;
        var context = _context;
        var mods = _rows.Select(row => row.Mod).ToArray();
        int total = mods.DistinctBy(mod => mod.Sha1, StringComparer.OrdinalIgnoreCase).Count();
        void Report(int count)
        {
            if (ReferenceEquals(_checking, request))
                UpdateProgress.Text = string.Format(CommunityMods.L("updateProgress"), count, total);
        }
        Report(0);
        App.Logger.Information("Mods", $"开始检查 Mods 更新: {game}, {loader}, 文件={mods.Length}.");
        try
        {
            var client = CommunityMods.Client();
            var progress = new Progress<int>(Report);
            var results = await Task.Run(async () =>
            {
                var found = await ModUpdateChecker.CheckAsync(client, mods, game, loader, progress, request.Token);
                await ModUpdateCache.SaveAsync(context, found, request.Token);
                return found;
            }, request.Token);
            request.Token.ThrowIfCancellationRequested();
            foreach (var row in _rows)
                if (results.TryGetValue(row.Mod.Sha1, out var update)) row.SetUpdate(update);
            RefreshUpdateFilter();
            int available = _rows.Count(row => results.GetValueOrDefault(row.Mod.Sha1) is not null);
            int unknown = _rows.Count(row => !results.ContainsKey(row.Mod.Sha1));
            App.Logger.Information("Mods", $"检查 Mods 更新完成: 可更新={available}, 无法确认={unknown}.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            App.Logger.Information("Mods", "已取消检查 Mods 更新.");
        }
        catch (Exception error)
        {
            App.Logger.Error("Mods", "检查 Mods 更新失败.", error);
            if (ReferenceEquals(_checking, request)) LauncherToasts.Error(CommunityMods.L("updateFailed"));
        }
        finally
        {
            if (ReferenceEquals(_checking, request)) CancelUpdateCheck();
        }
    }

    private void UpdateMod_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: LocalModRow row }) UpdateMods([row]);
    }

    private void UpdateMods(LocalModRow[] rows)
    {
        if (IsPack || _busy) return;
        var requests = rows.Where(row => row.Update is not null && !row.IsDeleted && _rows.Contains(row))
            .Select(row => new ModInstallTasks.Request(row.Update!, row.Mod)).ToArray();
        if (requests.Length == 0) return;
        try
        {
            ModInstallTasks.StartBatch(requests, _context, _directory);
            App.Logger.Information("Mods", $"创建 Mods 更新任务: {requests.Length} 项, 目录={_directory}.");
            LauncherToasts.Information(CommunityMods.L("queued"));
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            App.Logger.Error("Mods", $"创建更新任务失败: {_directory}.", error);
            LauncherToasts.Error(error.Message);
        }
    }
}
