using System.IO;
using System.Security.Cryptography;

using ErhioLab.Craft.Launcher.Core.Downloads;
using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Mods;
using ErhioLab.Craft.Launcher.Caching;

namespace ErhioLab.Craft.Launcher.Tasks;

internal static class CommunityArchiveTasks
{
    internal static bool CanDownload(ModFile file, ModProjectKind kind) => file.DownloadUri is not null && (kind switch
    {
        ModProjectKind.Mod => true,
        ModProjectKind.Modpack => Path.GetExtension(file.FileName).ToLowerInvariant() is ".zip" or ".mrpack",
        _ => Path.GetExtension(file.FileName).Equals(".zip", StringComparison.OrdinalIgnoreCase)
    });

    internal static string ArchiveName(ModFile file, ModProjectKind kind)
    {
        string name = file.FileName;
        if (!CanDownload(file, kind) || string.IsNullOrWhiteSpace(name) || name != Path.GetFileName(name)
            || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new InvalidDataException(CommunityResourceCatalog.L("invalidArchive"));
        return name;
    }

    internal static async Task DownloadAsync(ModFile file, string path, LauncherTaskContext context, DownloadOptions options, CommunitySource source)
    {
        var request = new DownloadFileRequest(path, ModRepositoryClient.DownloadSources(file.DownloadUri!, source),
            file.Size > 0 ? file.Size : null, file.Sha1);
        await context.DownloadAsync(new DownloadTaskRequest(file.FileName, [request]), options);
        if (!string.IsNullOrEmpty(file.Sha512))
        {
            await using var input = File.OpenRead(path);
            var sha512 = await SHA512.HashDataAsync(input, context.CancellationToken);
            if (!Convert.ToHexString(sha512).Equals(file.Sha512, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(CommunityMods.L("checksumFailed"));
        }
    }

    internal static LauncherTask StartMap(ModProject project, ModFile file, string versionDirectory)
    {
        if (project.Kind != ModProjectKind.Map || project.Platform != ModPlatform.CurseForge || !project.CanDownload ||
            file.Platform != project.Platform || file.ProjectId != project.Id)
            throw new InvalidOperationException(CommunityMods.L("invalidFile"));
        string name = ArchiveName(file, project.Kind);
        string saves = Path.Combine(versionDirectory, "saves");
        void ValidateTarget()
        {
            if (!Directory.Exists(versionDirectory) || CacheFileTree.IsLinked(versionDirectory) || CacheFileTree.IsLinked(saves))
                throw new InvalidOperationException(CommunityResourceCatalog.L("targetChanged"));
        }
        ValidateTarget();
        if (App.Tasks.Tasks.Any(task => task.IsActive && string.Equals(task.TargetPath, versionDirectory, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(LocalizationManager.Get("worlds.versionBusy"));

        var options = LauncherDownloadPolicy.Capture();
        var source = CommunityMods.Source;
        string work = LauncherCache.Shared.Workspace("map-download");
        string archive = Path.Combine(work, name);
        Task Cleanup()
        {
            LauncherCache.Shared.RemoveWorkspace(work, (path, error) => App.Logger.Error("Worlds", $"清理地图下载目录失败: {path}.", error));
            return Task.CompletedTask;
        }
        string Title() => string.Format(CommunityResourceCatalog.L("task"), project.Name);
        string Download() => CommunityResourceCatalog.L("downloadArchive");
        string Import() => CommunityResourceCatalog.L("installMap");
        var download = new LauncherTaskStage(Download(), context => DownloadAsync(file, archive, context, options, source))
            { PlannedBytes = Math.Max(1, file.Size), LocalizedName = Download };
        var import = new LauncherTaskStage(Import(), async context =>
        {
            ValidateTarget();
            string world = await LocalMinecraftWorldManager.ImportAsync(saves, archive, context.CancellationToken);
            App.Logger.Information("Worlds", $"地图导入完成: {project.Id}, 世界={world}.");
            await Cleanup();
        }) { LocalizedName = Import };
        App.Logger.Information("Worlds", $"下载并导入地图: {project.Id}, 文件={file.Id}, 版本={versionDirectory}.");
        var task = App.Tasks.Start(Title(), [download, import], versionDirectory, cleanupOnFailure: Cleanup);
        task.LocalizedTitle = Title;
        return task;
    }

    internal static LauncherTask Start(ModProject project, ModFile file, string destination, LocalModInfo? replace = null, bool notifyInstalled = true)
    {
        ArchiveName(file, project.Kind);
        destination = Path.GetFullPath(destination);
        if (replace is not null && (!string.Equals(replace.Path, destination, StringComparison.OrdinalIgnoreCase)
            || project.Kind is ModProjectKind.Modpack or ModProjectKind.Mod || CacheFileTree.IsLinked(destination)
            || file.Sha1 is not { Length: 40 } && file.Sha512 is not { Length: 128 }))
            throw new InvalidOperationException(CommunityMods.L("updateChanged"));
        if ((replace is null && File.Exists(destination)) || Directory.Exists(destination)) throw new IOException(CommunityResourceCatalog.L("fileExists"));
        if (App.Tasks.Tasks.Any(task => task.IsActive && string.Equals(task.TargetPath, destination, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException(CommunityResourceCatalog.L("downloadBusy"));
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, ".elcl-resource-" + Guid.NewGuid().ToString("N"));
        var options = LauncherDownloadPolicy.Capture();
        var source = CommunityMods.Source;
        string Title() => string.Format(CommunityResourceCatalog.L("task"), project.Name);
        string StageName() => CommunityResourceCatalog.L("downloadArchive");
        var stage = new LauncherTaskStage(StageName(), async context =>
        {
            await DownloadAsync(file, temporary, context, options, source);
            context.CancellationToken.ThrowIfCancellationRequested();
            await PublishAsync(temporary, destination, replace, context.CancellationToken);
        }) { LocalizedName = StageName, PlannedBytes = Math.Max(1, file.Size) };
        var task = App.Tasks.Start(Title(), [stage], destination,
            onCompleted: notifyInstalled ? () => CommunityMods.NotifyInstalled(Path.GetDirectoryName(destination)!) : null, cleanupOnFailure: () =>
        {
            File.Delete(temporary);
            return Task.CompletedTask;
        });
        task.LocalizedTitle = Title;
        App.Logger.Information("Mods", $"创建社区资源下载任务: 类型={project.Kind}, 项目={project.Name}, 目标={destination}.");
        return task;
    }

    internal static async Task PublishAsync(string temporary, string destination, LocalModInfo? replace, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (replace is null) File.Move(temporary, destination);
        else
        {
            // 保持资源包文件名, 避免游戏中已启用的资源包失效.
            if (CacheFileTree.IsLinked(destination)) throw new IOException(CommunityMods.L("updateChanged"));
            await using var current = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            string hash = Convert.ToHexStringLower(await SHA1.HashDataAsync(current, token));
            if (!hash.Equals(replace.Sha1, StringComparison.OrdinalIgnoreCase)) throw new IOException(CommunityMods.L("updateChanged"));
            token.ThrowIfCancellationRequested();
            File.Replace(temporary, destination, null);
        }
    }
}
