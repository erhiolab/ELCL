using System.IO;
using System.Security.Cryptography;
using System.Windows.Threading;

using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Core.Downloads;
using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Mods;

namespace ErhioLab.Craft.Launcher.Tasks;

internal static class ModInstallTasks
{
    internal sealed record Request(ModDownloadItem Item, LocalModInfo? Original = null);

    internal static LauncherTask Start(ModProject project, ModFile file, ModBrowserContext context, string directory) =>
        StartBatch([new(new(project, file))], context, directory);

    internal static LauncherTask StartBatch(Request[] requests, ModBrowserContext context, string directory, bool dependenciesResolved = false)
    {
        string subject = requests.Length == 1 ? requests[0].Item.Project.Name : string.Format(CommunityMods.L("updateCount"), requests.Length);
        string title = string.Format(CommunityMods.L(requests[0].Original is null ? "installTask" : "updateTask"), subject);
        directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (!Directory.Exists(directory)) throw new DirectoryNotFoundException(CommunityMods.L("directoryMissing"));
        if (App.Tasks.Tasks.Any(task => task.IsActive && string.Equals(task.TargetPath, directory, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(CommunityMods.L("installBusy"));
        if (CacheFileTree.IsLinked(directory)) throw new IOException(CommunityMods.L("linkedDownloadDirectory"));
        string work = LauncherCache.Shared.Workspace("mod-download");
        bool includeDependencies = !dependenciesResolved && App.Settings.AutoDownloadModDependencies;
        List<ModDownloadItem> plan = [];
        List<DownloadFileRequest> files = [];
        Dictionary<string, ModFile> downloads = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<(ModPlatform, string), LocalModInfo[]> replacements = [];
        var dispatcher = Dispatcher.CurrentDispatcher;
        var source = CommunityMods.Source;
        var options = LauncherDownloadPolicy.Capture();
        Task Cleanup()
        {
            LauncherCache.Shared.RemoveWorkspace(work, (path, error) => App.Logger.Error("Mods", $"无法清理 Mods 下载缓存: {path}.", error));
            return Task.CompletedTask;
        }
        LauncherTaskStage Stage(string key, Func<LauncherTaskContext, Task> action) => new(CommunityMods.L(key), action) { LocalizedName = () => CommunityMods.L(key) };
        return App.Tasks.Start(title,
        [
            Stage(includeDependencies ? "prepareDependencies" : "prepareFile", async stage =>
            {
                var token = stage.CancellationToken;
                token.ThrowIfCancellationRequested();
                var existing = await Task.Run(() => LocalModManager.ScanAsync(directory, token), token);
                var client = CommunityMods.Client();
                Dictionary<(ModPlatform, string), Request> selected = [];
                Dictionary<(ModPlatform, string), string?> planned = [];
                Dictionary<(ModPlatform, string), LocalModInfo[]> installed = [];
                foreach (var group in requests.GroupBy(request => request.Item.Project.Platform))
                {
                    var candidates = group.Any(request => request.Original is not null ||
                        includeDependencies && request.Item.File.RequiredDependencies.Count > 0 ||
                        existing.Any(mod => !mod.Sha1.Equals(request.Item.File.Sha1, StringComparison.OrdinalIgnoreCase)))
                        ? existing : [];
                    var hashes = await client.IdentifyInstalledProjectsAsync(group.Key, candidates, token);
                    foreach (var local in existing.Where(mod => hashes.ContainsKey(mod.Sha1)).GroupBy(mod => hashes[mod.Sha1]))
                        installed[(group.Key, local.Key)] = local.ToArray();
                    foreach (var request in group)
                    {
                        var (project, file) = request.Item;
                        var key = (project.Platform, project.Id);
                        if (!selected.TryAdd(key, request)) throw new InvalidDataException(CommunityMods.L("updateDuplicate"));
                        if (request.Original is not { } original) continue;
                        // 更新只授权替换选中的那个文件, 即使目录里还有同项目的其他版本.
                        var old = installed.GetValueOrDefault(key)?.FirstOrDefault(mod =>
                            original.Path.Equals(mod.Path, StringComparison.OrdinalIgnoreCase) &&
                            original.Sha1.Equals(mod.Sha1, StringComparison.OrdinalIgnoreCase));
                        if (old is null || existing.Any(mod => mod.Sha1.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase)))
                            throw new InvalidOperationException(CommunityMods.L("updateChanged"));
                        replacements.Add(key, [old]);
                    }
                }
                foreach (var request in requests)
                {
                    var (project, file) = request.Item;
                    if (request.Original is not null)
                    {
                        // 更新提示可能来自磁盘缓存, 下载地址和依赖以来源当前返回的文件为准.
                        var current = await client.GetFileAsync(project.Platform, project.Id, file.Id, token);
                        if (current.Sha1 is null || !current.Sha1.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException(CommunityMods.L("updateChanged"));
                        file = current;
                    }
                    if (file.Platform != project.Platform || file.ProjectId != project.Id || !project.CanDownload || file.DownloadUri is null)
                        throw new InvalidDataException(CommunityMods.L("invalidFile"));
                    if (context.GameVersion is not null && !file.GameVersions.Contains(context.GameVersion)
                        || context.Loader is not null && !file.Loaders.Contains(context.Loader, StringComparer.OrdinalIgnoreCase))
                        throw new InvalidDataException(CommunityMods.L("chooseCompatibility"));
                    if (includeDependencies && file.RequiredDependencies.Count > 0)
                    {
                        if (string.IsNullOrEmpty(context.GameVersion) || string.IsNullOrEmpty(context.Loader))
                            throw new InvalidDataException(CommunityMods.L("chooseCompatibility"));
                        plan.AddRange(await client.CreateDownloadPlanAsync(project, file, context.GameVersion, context.Loader, null, IncludeAsync, token));
                    }
                    else if (await IncludeAsync(new(project, file), token)) plan.Add(new(project, file));
                }

                var installedHashes = existing.Where(local => local.Sha1.Length > 0)
                    .Select(local => local.Sha1).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var item in plan)
                {
                    token.ThrowIfCancellationRequested();
                    replacements.TryGetValue((item.Project.Platform, item.Project.Id), out var oldFiles);
                    if (item.File.Sha1 is { Length: > 0 } sha && !installedHashes.Add(sha))
                    {
                        if (oldFiles is null || downloads.Values.Any(download => sha.Equals(download.Sha1, StringComparison.OrdinalIgnoreCase))) continue;
                    }
                    var translation = Settings.ModLocalization.FileNameFormat(App.Settings) == Settings.ModFileNameFormat.Original
                        ? null : await CommunityMods.TranslationAsync(item.Project.Name, item.Project).WaitAsync(token);
                    string name = CommunityMods.FileName(item.File, translation?.ChineseName);
                    string destination = Path.Combine(directory, name);
                    foreach (string path in new[] { destination, destination + ".disabled", destination + ".disable" })
                        if (Directory.Exists(path) || File.Exists(path) && oldFiles?.Any(old => string.Equals(old.Path, path, StringComparison.OrdinalIgnoreCase)) != true)
                            throw new IOException(string.Format(CommunityMods.L("fileExists"), name));
                    if (oldFiles?.All(old => !old.Enabled) == true) name += ".disabled";
                    if (downloads.ContainsKey(name)) throw new IOException(CommunityMods.L("duplicateNames"));
                    downloads[name] = item.File;
                    files.Add(new DownloadFileRequest(Path.Combine(work, name), ModRepositoryClient.DownloadSources(item.File.DownloadUri!, source), item.File.Size > 0 ? item.File.Size : null, item.File.Sha1));
                }

                stage.ConfigureStageWeights([1, Math.Max(1, files.Sum(LauncherTaskContext.EstimatedSize)), 1]);

                async Task<bool> IncludeAsync(ModDownloadItem item, CancellationToken cancellationToken)
                {
                    var key = (item.Project.Platform, item.Project.Id);
                    if (planned.TryGetValue(key, out string? previous))
                    {
                        if (previous is not null && previous != item.File.Id) throw new InvalidDataException(CommunityMods.L("updateConflict"));
                        return false;
                    }
                    planned.Add(key, item.File.Id);
                    if (selected.TryGetValue(key, out var request) && request.Original is not null)
                    {
                        if (request.Item.File.Id != item.File.Id) throw new InvalidDataException(CommunityMods.L("updateConflict"));
                        return true;
                    }
                    var old = installed.GetValueOrDefault(key) ?? [];
                    if (old.Length == 0 || old.Length == 1 && string.Equals(old[0].Sha1, item.File.Sha1, StringComparison.OrdinalIgnoreCase)) return true;

                    string before = string.Join(", ", old.Select(mod => string.IsNullOrWhiteSpace(mod.Version) ? mod.FileName : mod.Version).Distinct());
                    string after = item.File.VersionNumber ?? (string.IsNullOrWhiteSpace(item.File.Name) ? item.File.FileName : item.File.Name);
                    var choice = await dispatcher.InvokeAsync(() => LauncherDialogs.ChooseAsync(CommunityMods.L("replaceTitle"),
                            string.Format(CommunityMods.L("replacePrompt"), item.Project.Name, before, after, old.Length),
                            LauncherDialogLevel.Warning, cancellationToken, CommunityMods.L("replace"), CommunityMods.L("ignoreReplacement")),
                        DispatcherPriority.Normal, cancellationToken).Task.Unwrap();
                    if (choice is null) stage.Owner.Cancellation.Cancel();
                    cancellationToken.ThrowIfCancellationRequested();
                    App.Logger.Information("Mods", $"处理已有 Mods: {item.Project.Name}, 旧版本={before}, 新版本={after}, 替换={choice == 0}.");
                    if (choice != 0)
                    {
                        planned[key] = null;
                        return false;
                    }
                    replacements.Add(key, old);
                    return true;
                }
            }),
            Stage("downloadFiles", stage =>
            {
                stage.ConfigureDownloadPlan(files, files);
                return files.Count == 0 ? Task.CompletedTask : stage.DownloadAsync(new DownloadTaskRequest(title, files), options);
            }),
            Stage("installFiles", async stage =>
            {
                foreach (var request in files)
                {
                    var metadata = downloads[Path.GetFileName(request.DestinationPath)];
                    if (metadata.Sha512 is not { Length: > 0 } expected) continue;
                    await using var stream = File.OpenRead(request.DestinationPath);
                    string actual = Convert.ToHexStringLower(await SHA512.HashDataAsync(stream, stage.CancellationToken));
                    if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(CommunityMods.L("checksumFailed"));
                }

                if (files.Count > 0)
                    await ModFileReplacement.InstallAsync(directory, files.Select(item => item.DestinationPath).ToArray(),
                        replacements.Values.SelectMany(old => old).DistinctBy(old => old.Path, StringComparer.OrdinalIgnoreCase).ToArray(),
                        stage.CancellationToken);
                foreach (var item in plan)
                    if (item.File.Sha1 is { Length: > 0 } hash)
                        await CommunityMods.RememberProjectAsync(hash, item.Project);
                await Cleanup();
                App.Logger.Information("Mods", $"Mods 安装完成: {title}, 文件={files.Count}, 目录={directory}.");
                CommunityMods.NotifyInstalled(directory);
            })
        ], directory, cleanupOnFailure: Cleanup);
    }
}
