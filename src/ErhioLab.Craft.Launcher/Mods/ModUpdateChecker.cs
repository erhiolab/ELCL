using ErhioLab.Craft.Launcher.Core.Mods;

namespace ErhioLab.Craft.Launcher.Mods;

internal static class ModUpdateChecker
{
    // 只比较同一来源的发布时间, 不猜测作者自定义版本号的顺序.
    internal static int Channel(string type) => type switch { "alpha" => 2, "beta" => 1, "release" => 0, _ => -1 };

    internal static async Task<Dictionary<string, ModDownloadItem?>> CheckAsync(ModRepositoryClient client,
        LocalModInfo[] mods, string gameVersion, string loader, IProgress<int> progress, CancellationToken token)
    {
        // 缺少记录表示无法确认, 空值表示已确认没有更新.
        Dictionary<string, ModDownloadItem?> results = new(StringComparer.OrdinalIgnoreCase);
        foreach (var platform in new[] { ModPlatform.Modrinth, ModPlatform.CurseForge })
        {
            var pending = mods.Where(mod => mod.Error is null && mod.Sha1.Length == 40 && !results.ContainsKey(mod.Sha1))
                .DistinctBy(mod => mod.Sha1, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var batch in pending.Chunk(100))
            {
                token.ThrowIfCancellationRequested();
                IReadOnlyDictionary<string, string> matches;
                try
                {
                    matches = await client.IdentifyInstalledProjectsAsync(platform, batch, token);
                }
                catch (Exception error) when (!token.IsCancellationRequested)
                {
                    App.Logger.Error("Mods", $"检查更新时识别文件失败: {platform}.", error);
                    continue;
                }

                var groups = batch.Where(mod => matches.ContainsKey(mod.Sha1)).GroupBy(mod => matches[mod.Sha1]);
                await Parallel.ForEachAsync(groups, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token },
                    async (group, ct) =>
                    {
                        try
                        {
                            var project = await client.GetProjectAsync(platform, group.Key, ct);
                            if (project.Id != group.Key || !project.CanDownload || project.Kind != ModProjectKind.Mod) return;
                            var files = await client.GetAllFilesAsync(project, gameVersion, loader, cancellationToken: ct);
                            var compatible = files.Where(file => file.ProjectId == group.Key && file.Published.HasValue
                                && file.GameVersions.Contains(gameVersion) && file.Loaders.Contains(loader, StringComparer.OrdinalIgnoreCase)
                                && Channel(file.ReleaseType) >= 0).OrderByDescending(file => file.Published).ToArray();
                            foreach (var mod in group)
                            {
                                var current = compatible.FirstOrDefault(file => mod.Sha1.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase));
                                if (current is null) continue;
                                var next = compatible.FirstOrDefault(file => file.Published > current.Published
                                    && Channel(file.ReleaseType) <= Channel(current.ReleaseType));
                                if (next is not null && (next.DownloadUri is null || next.Sha1 is not { Length: 40 })) continue;
                                lock (results)
                                {
                                    results[mod.Sha1] = next is null ? null : new(project, next);
                                    progress.Report(results.Count);
                                }
                            }
                        }
                        catch (Exception error) when (!ct.IsCancellationRequested)
                        {
                            App.Logger.Error("Mods", $"检查更新失败: {platform}/{group.Key}.", error);
                        }
                    });
            }
        }
        token.ThrowIfCancellationRequested();
        return results;
    }
}
