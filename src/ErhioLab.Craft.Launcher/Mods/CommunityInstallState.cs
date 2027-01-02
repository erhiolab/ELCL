using System.IO;
using System.Text.Json;

using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Core.Storage;

namespace ErhioLab.Craft.Launcher.Mods;

internal sealed class CommunityInstallState
{
    internal sealed record PackOrigin(ModPlatform Platform, string ProjectId, string FileId, DateTimeOffset? Published, string ReleaseType);
    internal sealed record Match(LocalModInfo? Local, ModFile? Update);
    private readonly Dictionary<string, (long Length, DateTime Modified, LocalModInfo Info)> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ModPlatform, (DateTime Time, string[] Hashes, IReadOnlyDictionary<string, string> Ids)> _identified = [];
    private readonly SemaphoreSlim _gate = new(1);

    private static string OriginPath(string directory) => Path.Combine(directory, "ELCL", "modpack-source.json");

    internal static void RecordPack(string directory, ModFile file)
    {
        try
        {
            string path = OriginPath(directory);
            if (CacheFileTree.IsLinked(path)) throw new IOException(CommunityMods.L("linkedDownloadDirectory"));
            new JsonFileStore<PackOrigin>(path).Save(new(file.Platform, file.ProjectId, file.Id, file.Published, file.ReleaseType));
            CommunityMods.NotifyInstalled(directory);
        }
        catch (Exception error)
        {
            App.Logger.Error("Modpacks", "整合包已安装, 记录在线来源失败.", error);
        }
    }

    internal static string? DirectoryFor(ModProjectKind kind, ModBrowserContext target) =>
        target.VersionDirectory is not { } root ? null : kind switch
        {
            ModProjectKind.Mod => Path.Combine(root, "mods"),
            ModProjectKind.Map => Path.Combine(root, "saves"),
            ModProjectKind.Modpack => root,
            ModProjectKind.DataPack => target.WorldDataPacksDirectory,
            ModProjectKind.ResourcePack => Path.Combine(root, "resourcepacks"),
            _ => Path.Combine(root, "shaderpacks")
        };

    private async Task<LocalModInfo[]> ReadFilesAsync(string directory, ModProjectKind kind, CancellationToken token)
    {
        await _gate.WaitAsync(token);
        try
        {
            var paths = (kind == ModProjectKind.Mod ? LocalModManager.EnumerateFiles(directory, token)
                : Directory.EnumerateFiles(directory, "*.zip")).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string stale in _files.Keys.Where(path => !paths.Contains(path)).ToArray()) _files.Remove(stale);
            foreach (string path in paths)
            {
                token.ThrowIfCancellationRequested();
                var file = new FileInfo(path);
                if (!file.Exists || CacheFileTree.IsLinked(path)) { _files.Remove(path); continue; }
                if (_files.TryGetValue(path, out var known) && known.Length == file.Length && known.Modified == file.LastWriteTimeUtc) continue;
                _files.Remove(path);
                try
                {
                    var item = await LocalModManager.ReadIdentityAsync(path, token);
                    _files[path] = (file.Length, file.LastWriteTimeUtc, item);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
                {
                    App.Logger.Error("Mods", $"无法识别本地文件: {path}.", error);
                }
            }
            return _files.Values.Select(value => value.Info).ToArray();
        }
        finally { _gate.Release(); }
    }

    private async Task<IReadOnlyDictionary<string, string>> IdentifyAsync(ModRepositoryClient client, ModPlatform platform,
        LocalModInfo[] files, CancellationToken token)
    {
        var hashes = files.Select(item => item.Sha1).ToArray();
        lock (_identified)
        {
            if (_identified.TryGetValue(platform, out var entry) && DateTime.UtcNow - entry.Time < TimeSpan.FromMinutes(3)
                && hashes.SequenceEqual(entry.Hashes)) return entry.Ids;
        }
        var ids = await client.IdentifyInstalledProjectsAsync(platform, files, token);
        token.ThrowIfCancellationRequested();
        lock (_identified) _identified[platform] = (DateTime.UtcNow, hashes, ids);
        return ids;
    }

    internal sealed record PackUpdate(LocalModInfo Original, ModProject Project, ModFile Current, ModFile Next);

    internal async Task<IReadOnlyDictionary<string, PackUpdate>> CheckPacksAsync(string directory, ModProjectKind kind,
        ModBrowserContext target, CancellationToken token)
    {
        var updates = new System.Collections.Concurrent.ConcurrentDictionary<string, PackUpdate>(StringComparer.OrdinalIgnoreCase);
        if (kind is not (ModProjectKind.ResourcePack or ModProjectKind.ShaderPack) ||
            string.IsNullOrWhiteSpace(target.GameVersion) || !Directory.Exists(directory) || CacheFileTree.IsLinked(directory)) return updates;

        var files = await ReadFilesAsync(directory, kind, token);
        if (files.Length == 0) return updates;
        var client = CommunityMods.Client();
        var matched = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var platform in new[] { ModPlatform.Modrinth, ModPlatform.CurseForge })
        {
            token.ThrowIfCancellationRequested();
            var remaining = files.Where(file => !matched.ContainsKey(file.Path)).ToArray();
            if (remaining.Length == 0) break;
            IReadOnlyDictionary<string, string> ids;
            try { ids = await IdentifyAsync(client, platform, remaining, token); }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                App.Logger.Error("Packs", $"识别本地包失败: {platform}.", error);
                continue;
            }
            var groups = remaining.Where(file => ids.ContainsKey(file.Sha1)).GroupBy(file => ids[file.Sha1]);
            await Parallel.ForEachAsync(groups, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = token },
                async (group, ct) =>
                {
                    try
                    {
                        var project = await client.GetProjectAsync(platform, group.Key, ct);
                        if (project.Kind != kind || project.Id != group.Key || !project.CanDownload) return;
                        var candidates = await CompatibleAsync(project, target, ct);
                        foreach (var local in group)
                        {
                            var current = candidates.FirstOrDefault(file => local.Sha1.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase));
                            if (current is null) continue;
                            matched[local.Path] = true;
                            var next = FindUpdate(candidates.Where(file => !local.Sha1.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase)),
                                current.Published, current.ReleaseType);
                            if (next is not null) updates[local.Path] = new(local, project, current, next);
                        }
                    }
                    catch (Exception error) when (!ct.IsCancellationRequested)
                    {
                        App.Logger.Error("Packs", $"检查本地包更新失败: {platform}/{group.Key}.", error);
                    }
                });
        }
        return updates;
    }

    internal async Task InspectAsync(ModProject[] projects, ModBrowserContext target,
        Action<(ModProject Project, Match? Match, bool Failed)> report, CancellationToken token)
    {
        if (projects.Length == 0) return;
        var kind = projects[0].Kind;
        string? directory = DirectoryFor(kind, target);
        if (kind == ModProjectKind.Map || directory is null || !Directory.Exists(directory))
        {
            foreach (var item in projects) report((item, null, false));
            return;
        }

        if (CacheFileTree.IsLinked(directory)) throw new IOException(CommunityMods.L("linkedDownloadDirectory"));
        PackOrigin? origin = null;
        LocalModInfo[] files = [];
        if (kind == ModProjectKind.Modpack)
        {
            string path = OriginPath(directory);
            if (File.Exists(path) && !CacheFileTree.IsLinked(path) && new FileInfo(path).Length < 4096)
                origin = JsonSerializer.Deserialize<PackOrigin>(await File.ReadAllBytesAsync(path, token));
        }
        else files = await ReadFilesAsync(directory, kind, token);
        var client = CommunityMods.Client();
        foreach (var source in projects.GroupBy(item => item.Platform))
        {
            IReadOnlyDictionary<string, string> ids;
            try { ids = await IdentifyAsync(client, source.Key, files, token); }
            catch (Exception error) when (!token.IsCancellationRequested)
            {
                App.Logger.Error("Mods", $"识别本地资源失败: {source.Key}.", error);
                foreach (var item in source) report((item, null, true));
                continue;
            }
            await Parallel.ForEachAsync(source, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = 2 }, async (item, ct) =>
            {
                var local = files.FirstOrDefault(file => ids.GetValueOrDefault(file.Sha1) == item.Id);
                if (local is null && (origin?.Platform != item.Platform || origin.ProjectId != item.Id))
                {
                    report((item, null, false));
                    return;
                }
                try
                {
                    var candidates = await CompatibleAsync(item, target, ct, kind == ModProjectKind.Modpack);
                    var current = candidates.FirstOrDefault(file => local is null ? file.Id == origin?.FileId :
                        local.Sha1.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase));
                    var next = FindUpdate(candidates, current?.Published ?? origin?.Published, current?.ReleaseType ?? origin?.ReleaseType);
                    report((item, new Match(local, next), false));
                }
                catch (Exception error) when (!ct.IsCancellationRequested)
                {
                    App.Logger.Error("Mods", $"检查资源更新失败: {item.Id}.", error);
                    report((item, null, true));
                }
            });
        }
    }

    internal static ModFile? FindUpdate(IEnumerable<ModFile> files, DateTimeOffset? published, string? release)
    {
        if (published is null || release is null) return null;
        int channel = ModUpdateChecker.Channel(release);
        return files.Where(file => file.Published > published && ModUpdateChecker.Channel(file.ReleaseType) is >= 0 and var rank
            && rank <= channel && file.Sha1 is { Length: 40 }).OrderByDescending(file => file.Published).FirstOrDefault();
    }

    internal static async Task<ModFile[]> CompatibleAsync(ModProject project, ModBrowserContext target, CancellationToken token, bool packUpdate = false)
    {
        string? version = packUpdate ? null : target.GameVersion;
        string? loader = !packUpdate && CommunityResourceCatalog.HasLoaderFilter(project.Kind) ? target.Loader : null;
        var files = await CommunityMods.Client().GetAllFilesAsync(project, version, loader, cancellationToken: token);
        return files.Where(file => file.Platform == project.Platform && file.ProjectId == project.Id
            && (version is null || file.GameVersions.Contains(version))
            && (loader is null || file.Loaders.Contains(loader, StringComparer.OrdinalIgnoreCase))
            && Tasks.CommunityArchiveTasks.CanDownload(file, project.Kind))
            .OrderBy(file => file.ReleaseType == "release" ? 0 : 1).ThenByDescending(file => file.Published).ToArray();
    }
}
