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
        CheckUpdatesButton.SetResourceReference(ContentControl.ContentProperty, "I18n.mods.checkUpdates");
    }

    private void ResetUpdates()
    {
        CancelUpdateCheck();
        UpdatesOnly.IsChecked = false;
        UpdatesOnly.Visibility = Visibility.Collapsed;
    }

    private void UpdatesOnly_Click(object sender, RoutedEventArgs e)
    {
        DetailsReveal.IsExpanded = false;
        ApplyFilter();
    }

    private void RefreshUpdateFilter()
    {
        int count = _rows.Count(row => row.Update is not null);
        UpdatesOnly.Content = string.Format(CommunityMods.L("updatesOnly"), count);
        UpdatesOnly.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (count == 0) UpdatesOnly.IsChecked = false;
        ApplyFilter();
        RefreshSelectionBar();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        if (_checking is not null)
        {
            _checking.Cancel();
            return;
        }
        await CheckUpdatesAsync(automatic: false);
    }

    private async Task CheckUpdatesAsync(bool automatic)
    {
        if (_busy || _rows.Count == 0 || _checking is not null) return;
        if (_context.GameVersion is not { Length: > 0 } game || _context.Loader is not { Length: > 0 } loader)
        {
            if (!automatic) LauncherToasts.Error(CommunityMods.L("updateUnknownTarget"));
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
                CheckUpdatesButton.Content = string.Format(CommunityMods.L("cancelCheck"), count, total);
        }
        Report(0);
        App.Logger.Information("Mods", $"开始检查 Mods 更新: {game}, {loader}, 文件={mods.Length}.");
        if (!automatic) LauncherToasts.Information(CommunityMods.L("checkingUpdates"));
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
            if (automatic) return;
            if (unknown > 0) LauncherToasts.Information(string.Format(CommunityMods.L("updatePartial"), available, unknown));
            else LauncherToasts.Success(available == 0 ? CommunityMods.L("upToDate") : string.Format(CommunityMods.L("updatesFound"), available));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            App.Logger.Information("Mods", "已取消检查 Mods 更新.");
        }
        catch (Exception error)
        {
            App.Logger.Error("Mods", "检查 Mods 更新失败.", error);
            if (!automatic) LauncherToasts.Error(CommunityMods.L("updateFailed"));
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
        if (_busy) return;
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
