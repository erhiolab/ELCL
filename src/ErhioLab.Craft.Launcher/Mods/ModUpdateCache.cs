using System.IO;
using System.Text.Json;

using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Core.Mods;

namespace ErhioLab.Craft.Launcher.Mods;

internal static class ModUpdateCache
{
    private static string Location(ModBrowserContext context, string hash) =>
        LauncherCache.Shared.Community("mod-updates", $"{context.GameVersion}\n{context.Loader}\n{hash.ToLowerInvariant()}", ".json");

    internal static async Task<ModDownloadItem?> ReadAsync(ModBrowserContext context, LocalModInfo mod, CancellationToken token)
    {
        if (mod.Error is not null || mod.Sha1.Length != 40) return null;
        string path = Location(context, mod.Sha1);
        try
        {
            if (!File.Exists(path) || CacheFileTree.IsLinked(path) || File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-1)) return null;
            var item = JsonSerializer.Deserialize<ModDownloadItem>(await File.ReadAllBytesAsync(path, token));
            if (item is not { Project.Id.Length: > 0, File.Id.Length: > 0, File.Sha1.Length: 40 }
                || item.Project.Id != item.File.ProjectId || item.Project.Platform != item.File.Platform) return null;
            return item;
        }
        catch (Exception error) when (error is JsonException or NotSupportedException || CacheFileTree.IsFileSystemError(error))
        {
            App.Logger.Error("Cache", $"读取 Mods 更新缓存失败: {mod.FileName}.", error);
            return null;
        }
    }

    internal static Task SaveAsync(ModBrowserContext context, Dictionary<string, ModDownloadItem?> results, CancellationToken token) =>
        Parallel.ForEachAsync(results, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = token }, async (pair, ct) =>
        {
            string path = Location(context, pair.Key);
            try
            {
                // 只保存可用的更新. 来源确认没有更新时清除旧提示, 无法确认时保留原缓存.
                if (pair.Value is not null)
                    await LauncherCache.WriteAsync(path, JsonSerializer.SerializeToUtf8Bytes(pair.Value), ct);
                else if (File.Exists(path) && !CacheFileTree.IsLinked(path)) File.Delete(path);
            }
            catch (Exception error) when (error is JsonException or NotSupportedException || CacheFileTree.IsFileSystemError(error))
            {
                App.Logger.Error("Cache", $"写入 Mods 更新缓存失败: {pair.Key}.", error);
            }
        });
}
