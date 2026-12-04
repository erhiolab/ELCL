using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;

using ErhioLab.Craft.Launcher.Caching;

namespace ErhioLab.Craft.Launcher.Bedrock;

internal enum BedrockCatalogUpdate
{
    Unchanged,
    Updated,
    OlderSource
}

internal sealed record BedrockCatalogCheck(BedrockCatalogUpdate Update, Version? Release = null, Version? Preview = null);

/// <summary>基岩版下载清单按包类型独立保留, 同时到达的同类请求共享一次刷新.</summary>
internal sealed class LauncherBedrockVersionCatalog(
    LauncherCache cache,
    string architecture,
    Func<BedrockPackageKind, CancellationToken, Task<JsonDocument>> fetch,
    Action<string, Exception?> log,
    CancellationToken lifetime)
{
    private readonly BedrockVersionCatalogCache _disk = new(cache, architecture);
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<BedrockPackageKind, IReadOnlyList<BedrockVersion>> _current = new();
    private readonly Dictionary<BedrockPackageKind, Task> _loads = [];
    private readonly Dictionary<BedrockPackageKind, Task<BedrockCatalogCheck>> _refreshes = [];

    internal IReadOnlyList<BedrockVersion>? Current(BedrockPackageKind kind) => _current.GetValueOrDefault(kind);

    internal Task LoadCachedAsync(BedrockPackageKind kind)
    {
        lock (_gate)
        {
            if (_loads.TryGetValue(kind, out var existing)) return existing;
            return _loads[kind] = Task.Run(() =>
            {
                try
                {
                    if (_disk.Load(kind) is not { } cached) return;
                    _current[kind] = cached;
                    log($"已从缓存加载基岩版列表: {kind}, 数量={cached.Count}.", null);
                }
                catch (Exception error) when (CacheFileTree.IsFileSystemError(error) || error is JsonException or InvalidDataException)
                {
                    log($"读取基岩版列表缓存失败, 将尝试联网: {kind}.", error);
                }
            }, lifetime);
        }
    }

    internal Task<BedrockCatalogCheck> RefreshAsync(BedrockPackageKind kind, bool force = false)
    {
        lock (_gate)
        {
            if (_refreshes.TryGetValue(kind, out var existing) && (!existing.IsCompleted || !force)) return existing;
            return _refreshes[kind] = RefreshCoreAsync(kind);
        }
    }

    private async Task<BedrockCatalogCheck> RefreshCoreAsync(BedrockPackageKind kind)
    {
        await LoadCachedAsync(kind).ConfigureAwait(false);
        if (architecture.Length == 0)
        {
            _current[kind] = [];
            return new(BedrockCatalogUpdate.Unchanged);
        }

        try
        {
            log($"开始获取基岩版列表: {kind}.", null);
            using var document = await fetch(kind, lifetime).ConfigureAwait(false);
            var updated = BedrockCatalog.Parse(document.RootElement, kind, architecture);
            lifetime.ThrowIfCancellationRequested();
            var result = Compare(Current(kind), updated);
            if (result.Update == BedrockCatalogUpdate.Updated)
            {
                // 不用空清单覆盖磁盘缓存. 写入失败仍可在本次运行使用已获取的版本.
                if (updated.Count > 0)
                {
                    try
                    {
                        await _disk.SaveAsync(kind, document, lifetime).ConfigureAwait(false);
                    }
                    catch (Exception error) when (CacheFileTree.IsFileSystemError(error))
                    {
                        log($"保存基岩版列表缓存失败: {kind}.", error);
                    }
                }

                lifetime.ThrowIfCancellationRequested();
                _current[kind] = updated;
            }

            log($"基岩版列表获取完成: {kind}, 数量={updated.Count}, 结果={result.Update}, 新正式版={result.Release}, 新预览版={result.Preview}.", null);
            return result;
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception error)
        {
            log($"无法获取基岩版列表: {kind}.", error);
            throw;
        }
    }

    private static BedrockCatalogCheck Compare(IReadOnlyList<BedrockVersion>? current, IReadOnlyList<BedrockVersion> updated)
    {
        if (current is null) return new(BedrockCatalogUpdate.Updated);
        // 两个频道分别比较, 避免来源漏掉一个频道或给出更旧的最新版本.
        foreach (var channel in current.DistinctBy(row => row.Preview))
        {
            var newest = updated.FirstOrDefault(row => row.Preview == channel.Preview);
            if (newest is null || newest.GameVersion < channel.GameVersion) return new(BedrockCatalogUpdate.OlderSource);
        }

        if (current.Count == updated.Count && current.Zip(updated).All(pair =>
                pair.First == (pair.Second with { Sources = pair.First.Sources }) && pair.First.Sources.SequenceEqual(pair.Second.Sources)))
            return new(BedrockCatalogUpdate.Unchanged);

        // 首次获取某个频道只建立基线, 只有最新游戏版本向前推进才提示.
        Version? NewVersion(bool preview) =>
            current.FirstOrDefault(row => row.Preview == preview)?.GameVersion is { } before
            && updated.FirstOrDefault(row => row.Preview == preview)?.GameVersion is { } after && after > before
                ? after
                : null;

        return new(BedrockCatalogUpdate.Updated, NewVersion(preview: false), NewVersion(preview: true));
    }
}
