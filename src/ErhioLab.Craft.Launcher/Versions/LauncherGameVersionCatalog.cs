using System.Text.Json;

using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Core.Minecraft;

namespace ErhioLab.Craft.Launcher.Versions;

internal sealed record GameVersionCheck(bool Changed, bool OlderSource = false, string? Release = null, string? Preview = null)
{
    private int _noticeClaimed;
    internal bool NoticeClaimed => Volatile.Read(ref _noticeClaimed) != 0;
    internal bool TryClaimNotice() => Interlocked.Exchange(ref _noticeClaimed, 1) == 0;
}

/// <summary>统一读取/刷新游戏版本缓存, 同一来源的同时请求共享结果.</summary>
internal sealed class LauncherGameVersionCatalog(
    LauncherCache cache,
    Func<MinecraftManifestSource, CancellationToken, Task<MinecraftVersionCatalog>> fetch,
    Action<string, Exception?> log,
    CancellationToken lifetime)
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _refreshGate = new(1);
    private readonly Dictionary<MinecraftManifestSource, Task<GameVersionCheck>> _checks = [];
    private Task? _cacheLoad;
    private MinecraftVersionCatalog? _current;
    private MinecraftManifestSource? _lastRequested;

    internal MinecraftVersionCatalog? Current => Volatile.Read(ref _current);
    internal event Action? Changed;

    internal Task LoadCachedAsync()
    {
        lock (_sync)
            return _cacheLoad ??= Task.Run(() =>
            {
                try
                {
                    if (LauncherVersionCatalogCache.Load(cache) is not { } saved) return;
                    log($"已从缓存加载 {saved.Versions.Count} 个游戏版本.", null);
                    Publish(saved);
                }
                catch (Exception error) when (CacheFileTree.IsFileSystemError(error) || error is JsonException or NotSupportedException)
                {
                    log("读取游戏版本缓存失败, 将尝试联网获取.", error);
                }
            }, lifetime);
    }

    internal Task<GameVersionCheck> RefreshAsync(MinecraftManifestSource preferred, bool force = true)
    {
        lock (_sync)
        {
            bool samePreference = _lastRequested == preferred;
            _lastRequested = preferred;
            if (_checks.TryGetValue(preferred, out var existing) && (!existing.IsCompleted || !force && samePreference)) return existing;
            var next = RefreshCoreAsync(preferred);
            _checks[preferred] = next;
            return next;
        }
    }

    internal async Task<MinecraftVersion?> FindAsync(string id, MinecraftManifestSource preferred, CancellationToken token)
    {
        await LoadCachedAsync().WaitAsync(token).ConfigureAwait(false);
        if (Current?.Versions.FirstOrDefault(version => version.Id == id) is { } known) return known;
        await RefreshAsync(preferred).WaitAsync(token).ConfigureAwait(false);
        return Current?.Versions.FirstOrDefault(version => version.Id == id);
    }

    private async Task<GameVersionCheck> RefreshCoreAsync(MinecraftManifestSource preferred)
    {
        await _refreshGate.WaitAsync(lifetime).ConfigureAwait(false);
        try
        {
            await LoadCachedAsync().ConfigureAwait(false);
            log($"开始获取游戏版本列表, 首选来源: {preferred}.", null);
            var updated = await fetch(preferred, lifetime).ConfigureAwait(false);
            var result = Compare(Current, updated);
            if (result.Changed)
            {
                await LauncherVersionCatalogCache.SaveAsync(cache, updated,
                    error => log("保存游戏版本列表缓存失败.", error), lifetime).ConfigureAwait(false);
                lifetime.ThrowIfCancellationRequested();
                Publish(updated);
            }

            log($"游戏版本列表获取完成, 来源: {updated.Source}, 数量: {updated.Versions.Count}, "
                + $"更新: {result.Changed}, 来源较旧: {result.OlderSource}, 新正式版: {result.Release}, 新快照版: {result.Preview}.", null);
            return result;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            log("获取游戏版本列表失败.", error);
            throw;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private void Publish(MinecraftVersionCatalog catalog)
    {
        Volatile.Write(ref _current, catalog);
        Changed?.Invoke();
    }

    internal static GameVersionCheck Compare(MinecraftVersionCatalog? current, MinecraftVersionCatalog updated)
    {
        if (current is null) return new(Changed: true);
        var previousRelease = current.Versions.First(version => version.Id == current.LatestReleaseId);
        var previousPreview = current.Versions.First(version => version.Id == current.LatestPreviewId);
        var release = updated.Versions.First(version => version.Id == updated.LatestReleaseId);
        var preview = updated.Versions.First(version => version.Id == updated.LatestPreviewId);
        if (release.ReleaseTime < previousRelease.ReleaseTime || preview.ReleaseTime < previousPreview.ReleaseTime)
            return new(Changed: false, OlderSource: true);

        bool changed = previousRelease.Id != release.Id || previousPreview.Id != preview.Id
                                                        || !current.Versions.SequenceEqual(updated.Versions);
        if (!changed) return new(Changed: false);

        // 切换来源/补录历史版本不提醒, 快照标识指向正式版时也不重复提示.
        string? NewId(MinecraftVersion latest, MinecraftVersionKind kind) => latest.Kind == kind && !current.Versions.Any(version => version.Id == latest.Id)
            ? latest.Id
            : null;

        return new(Changed: true, Release: NewId(release, MinecraftVersionKind.Release),
            Preview: NewId(preview, MinecraftVersionKind.Preview));
    }
}
