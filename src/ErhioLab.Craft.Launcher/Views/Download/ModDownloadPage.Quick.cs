using System.IO;
using System.Windows;
using System.Windows.Controls;

using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Mods;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Tasks;

namespace ErhioLab.Craft.Launcher.Views.Download;

public partial class ModDownloadPage
{
    private readonly CommunityInstallState _inventory = new();
    private CancellationTokenSource? _inspection;
    private CancellationTokenSource? _quick;

    private void ReportError(Exception error)
    {
        App.Logger.Error("Mods", $"社区资源操作失败: {_kind}.", error);
        LauncherToasts.Error(string.Format(CommunityMods.L("operationFailed"), error.Message));
    }

    private void OnInstalled(string directory)
    {
        if (_context is not null && string.Equals(directory, CommunityInstallState.DirectoryFor(_kind, _context), StringComparison.OrdinalIgnoreCase)
            && ResultsList.ItemsSource is ModProjectRow[] rows) CheckInstalled(rows);
    }

    private async void CheckInstalled(ModProjectRow[] rows)
    {
        _inspection?.Cancel();
        if (_context is not { } target || rows.Length == 0) return;
        if (_kind == ModProjectKind.Map)
        {
            foreach (var row in rows) row.SetAction(row.Project.CanDownload ? "downloadMap" : "details");
            return;
        }
        using var request = new CancellationTokenSource();
        _inspection = request;
        var token = request.Token;
        foreach (var row in rows)
        {
            row.InstalledFile = null;
            row.UpdateFile = null;
            row.SetAction("checking", false);
        }
        void Report((ModProject Project, CommunityInstallState.Match? Match, bool Failed) result) => Dispatcher.BeginInvoke(() =>
        {
            if (token.IsCancellationRequested || ResultsList.ItemsSource != rows || target != _context) return;
            var row = rows.First(item => item.Project == result.Project);
            row.InstalledFile = result.Match?.Local;
            row.UpdateFile = result.Match?.Update;
            if (!row.Project.CanDownload) row.SetAction("details");
            else if (result.Failed) row.SetAction("retry");
            else if (result.Match is null) row.SetAction("install");
            else if (result.Match.Update is not null) row.SetAction("update");
            else row.SetAction("installed", _kind == ModProjectKind.Mod);
        });
        try
        {
            var projects = rows.Select(item => item.Project).ToArray();
            await Task.Run(() => _inventory.InspectAsync(projects, target, Report, token), token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) return;
            foreach (var row in rows) row.SetAction("retry");
            ReportError(error);
        }
        finally { if (_inspection == request) _inspection = null; }
    }

    private async void Quick_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is not Button { DataContext: ModProjectRow row } || _quick is not null || _context is not { } target) return;
        if (row.ActionKey == "details") { Open(row); return; }
        if (row.ActionKey == "retry")
        {
            if (ResultsList.ItemsSource is ModProjectRow[] rows) CheckInstalled(rows);
            return;
        }
        using var request = new CancellationTokenSource();
        _quick = request;
        var token = request.Token;
        string previous = row.ActionKey;
        LauncherTask? queued = null;
        ModBrowserContext? chosen = null;
        row.SetAction("checking", false);
        try
        {
            if (_kind != ModProjectKind.Modpack && CommunityInstallState.DirectoryFor(_kind, target) is null)
            {
                chosen = await ChooseTargetAsync(true);
                if (chosen is null) return;
                token.ThrowIfCancellationRequested();
                target = chosen;
                CommunityInstallState.Match? match = null;
                bool failed = false;
                await Task.Run(() => _inventory.InspectAsync([row.Project], target, result =>
                {
                    match = result.Match;
                    failed = result.Failed;
                }, token), token);
                token.ThrowIfCancellationRequested();
                if (failed) throw new InvalidOperationException(L("checkFailed"));
                if (match is { Update: null } && _kind != ModProjectKind.Mod)
                {
                    LauncherToasts.Information(L("alreadyInstalled"));
                    return;
                }
                row.InstalledFile = match?.Local;
                row.UpdateFile = match?.Update;
            }
            if (_kind == ModProjectKind.Mod && target.Loader is null) throw new InvalidOperationException(L("chooseLoader"));
            if (_kind != ModProjectKind.Modpack && target.GameVersion is null) throw new InvalidOperationException(L("noCompatible"));
            App.Logger.Information("Mods", $"准备快捷安装: {_kind}/{row.Project.Platform}/{row.Project.Id}.");
            var file = row.UpdateFile;
            if (_kind == ModProjectKind.Mod && row.InstalledFile is { } installed && file is null)
            {
                file = await CommunityInstallDialog.ChangeAsync(row.Project, target, installed, token);
                if (file is null) return;
            }
            else if (file is null)
            {
                var criteria = _kind == ModProjectKind.Modpack ? target with { GameVersion = null, Loader = null } : target;
                var candidates = await CommunityInstallState.CompatibleAsync(row.Project, criteria, token);
                var games = GameVersionBox.Selected.Select(option => (string)option.Tag).ToArray();
                var loaders = LoaderBox.Selected.Select(option => (string)option.Tag).ToArray();
                file = candidates.FirstOrDefault(item => chosen is not null || (games.Length == 0 || item.GameVersions.Intersect(games).Any())
                    && (loaders.Length == 0 || item.Loaders.Intersect(loaders, StringComparer.OrdinalIgnoreCase).Any()));
            }
            token.ThrowIfCancellationRequested();
            if ((chosen is null && target != _context) || ResultsList.ItemsSource is not ModProjectRow[] current || !current.Contains(row)) return;
            if (file is null) throw new InvalidOperationException(L("noCompatible"));
            string? directory = CommunityInstallState.DirectoryFor(_kind, target);
            if (_kind == ModProjectKind.Modpack)
            {
                string root = ModpackInstallTasks.CurrentGameDirectory;
                if (!await LauncherDialogs.ConfirmAsync(L("quickConfirm"), $"{row.Name} · {file.Name}\n{L("newPack")}",
                        LauncherDialogLevel.Information)) return;
                string? name = await ModpackInstallDialog.PromptVersionNameAsync(row.Project.Name, root, file.GameVersions.FirstOrDefault());
                if (name is null) return;
                token.ThrowIfCancellationRequested();
                queued = ModpackInstallTasks.StartOnline(file, name, root);
            }
            else
            {
                if (directory is null || !Directory.Exists(target.VersionDirectory) || CacheFileTree.IsLinked(directory)
                    || _kind == ModProjectKind.DataPack && !Directory.Exists(Path.GetDirectoryName(directory)))
                    throw new InvalidOperationException(L("targetChanged"));
                if (_kind == ModProjectKind.Map)
                {
                    string message = string.Format(L("mapConfirm"), row.Name, file.Name, Path.GetFileName(target.VersionDirectory));
                    if (!await LauncherDialogs.ConfirmAsync(L("installMap"), message, LauncherDialogLevel.Information)) return;
                    token.ThrowIfCancellationRequested();
                    if (_gameDirectory != ModpackInstallTasks.CurrentGameDirectory) throw new InvalidOperationException(L("targetChanged"));
                    queued = CommunityArchiveTasks.StartMap(row.Project, file, target.VersionDirectory!);
                }
                else if (_kind == ModProjectKind.Mod)
                {
                    var plan = await CommunityInstallDialog.ConfirmAsync(new(row.Project, file), target, row.InstalledFile, token);
                    if (plan is null) return;
                    token.ThrowIfCancellationRequested();
                    if (ResultsList.ItemsSource != current || _gameDirectory != ModpackInstallTasks.CurrentGameDirectory)
                        throw new InvalidOperationException(L("targetChanged"));
                    Directory.CreateDirectory(directory);
                    queued = ModInstallTasks.StartBatch(plan, target, directory, dependenciesResolved: true);
                }
                else
                {
                    string name = CommunityArchiveTasks.ArchiveName(file, _kind);
                    var old = row.InstalledFile;
                    string destination = old?.Path ?? Path.Combine(directory, name);
                    string message = $"{row.Name} · {file.Name}\n{destination}";
                    if (old is not null) message += "\n" + string.Format(L("replaceArchive"), old.FileName);
                    if (!await LauncherDialogs.ConfirmAsync(L("quickConfirm"), message,
                            old is null ? LauncherDialogLevel.Information : LauncherDialogLevel.Warning)) return;
                    token.ThrowIfCancellationRequested();
                    Directory.CreateDirectory(directory);
                    queued = CommunityArchiveTasks.Start(row.Project, file, destination, old);
                }
            }
            LauncherToasts.Information(L("queued"));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { ReportError(error); }
        finally
        {
            if (queued is not null) TrackAction(row, queued, previous);
            else if (row.ActionKey == "checking") row.SetAction(previous);
            if (_quick == request) _quick = null;
            if (chosen is not null && IsLoaded && !token.IsCancellationRequested) ApplyTarget(chosen, true);
        }
    }

    private static async void TrackAction(ModProjectRow row, LauncherTask task, string previous)
    {
        row.SetAction("installing", false);
        await task.Completion;
        if (row.ActionKey == "installing") row.SetAction(previous);
    }
}
