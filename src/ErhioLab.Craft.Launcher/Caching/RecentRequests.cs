namespace ErhioLab.Craft.Launcher.Caching;

/// <summary>合并同键并发请求. 仅保留最近成功的结果, 不驱逐尚未完成的请求.</summary>
internal sealed class RecentRequests<T>(int capacity) where T : class
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Task<T?>> _pending = [];
    private readonly Dictionary<string, LinkedListNode<(string Key, Task<T?> Value)>> _index = [];
    private readonly LinkedList<(string Key, Task<T?> Value)> _recent = [];

    internal Task<T?> Get(string key, Func<Task<T?>> fetch)
    {
        TaskCompletionSource<T?> source;
        lock (_gate)
        {
            if (_index.TryGetValue(key, out var node))
            {
                _recent.Remove(node);
                _recent.AddLast(node);
                return node.Value.Value;
            }
            if (_pending.TryGetValue(key, out var pending)) return pending;
            source = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending.Add(key, source.Task);
        }
        _ = CompleteAsync(key, fetch, source);
        return source.Task;
    }

    // 只丢弃已完成且较久未访问的结果, 保留在途请求和最近一批记录.
    internal void Trim(int keep)
    {
        lock (_gate)
        {
            while (_recent.Count > keep && _recent.First is { } first)
            {
                _index.Remove(first.Value.Key);
                _recent.RemoveFirst();
            }
        }
    }

    internal void Set(string key, T value)
    {
        lock (_gate)
        {
            _pending.Remove(key);
            Remember(key, Task.FromResult<T?>(value));
        }
    }

    private async Task CompleteAsync(string key, Func<Task<T?>> fetch, TaskCompletionSource<T?> source)
    {
        try { source.TrySetResult(await fetch().ConfigureAwait(false)); }
        catch (OperationCanceledException error) { source.TrySetCanceled(error.CancellationToken); }
        catch (Exception error) { source.TrySetException(error); }
        lock (_gate)
        {
            // 手动关联已替换旧请求时, 迟到的结果不能覆盖关联记录.
            if (!_pending.TryGetValue(key, out var current) || current != source.Task) return;
            _pending.Remove(key);
            if (current.IsCompletedSuccessfully && current.Result is not null) Remember(key, current);
        }
    }

    private void Remember(string key, Task<T?> task)
    {
        if (_index.Remove(key, out var old)) _recent.Remove(old);
        _index.Add(key, _recent.AddLast((key, task)));
        if (_index.Count <= capacity) return;
        _index.Remove(_recent.First!.Value.Key);
        _recent.RemoveFirst();
    }
}
