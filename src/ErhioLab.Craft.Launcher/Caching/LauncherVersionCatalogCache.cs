using System.IO;
using System.Text.Json;

using ErhioLab.Craft.Launcher.Core.Minecraft;

namespace ErhioLab.Craft.Launcher.Caching;

internal static class LauncherVersionCatalogCache
{
    internal static MinecraftVersionCatalog? Load(LauncherCache cache)
    {
        string path = cache.Catalog;
        if (!File.Exists(path) || CacheFileTree.IsLinked(path)) return null;
        var catalog = JsonSerializer.Deserialize<MinecraftVersionCatalog>(File.ReadAllBytes(path));
        // 反序列化不会保证数组元素非空, 不能直接信任缓存中的版本条目.
        IReadOnlyList<MinecraftVersion?>? versions = catalog?.Versions;
        if (
            catalog is null || versions is not { Count: > 0 } ||
            versions.Any(version => version is null) ||
            string.IsNullOrWhiteSpace(catalog.LatestReleaseId) || string.IsNullOrWhiteSpace(catalog.LatestPreviewId) ||
            versions.All(version => version?.Id != catalog.LatestReleaseId) ||
            versions.All(version => version?.Id != catalog.LatestPreviewId)
        )
            throw new JsonException("游戏版本列表缓存不完整.");
        return catalog;
    }

    internal static async Task SaveAsync(LauncherCache cache, MinecraftVersionCatalog catalog, Action<Exception> onError, CancellationToken token)
    {
        try
        {
            await LauncherCache.WriteAsync(cache.Catalog, JsonSerializer.SerializeToUtf8Bytes(catalog), token).ConfigureAwait(false);
        }
        catch (Exception error) when (CacheFileTree.IsFileSystemError(error))
        {
            onError(error);
        }
    }
}
