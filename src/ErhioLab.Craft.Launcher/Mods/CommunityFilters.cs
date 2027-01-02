using ErhioLab.Craft.Launcher.Core.Mods;

namespace ErhioLab.Craft.Launcher.Mods;

// 同组取并集, 不同组同时生效. 每次筛选独占一个分页会话.
internal sealed record CommunityFilters(string[] Versions, string[] Loaders, ModCategory[] Categories)
{
    // 相邻展示页和预取页常来自同一批上游结果, 仅保留当前筛选的有限前缀.
    private readonly Dictionary<ModSearchRequest, ModSearchResult> _prefix = [];

    internal int Count => Math.Max(1, Versions.Length) * Math.Max(1, Loaders.Length) * Math.Max(1, Categories.Length);

    internal async Task<ModSearchResult> SearchAsync(
        Func<ModSearchRequest, CancellationToken, Task<ModSearchResult>> fetch, ModSearchRequest request, CancellationToken token)
    {
        var queries = (from version in Versions.DefaultIfEmpty()
                       from loader in Loaders.DefaultIfEmpty()
                       from category in Categories.DefaultIfEmpty()
                       select request with { GameVersion = version, Loader = loader, Category = category }).ToArray();
        if (queries.Length == 1) return await fetch(queries[0], token);

        var projects = queries.Select(_ => new List<ModProject>()).ToArray();
        var errors = new Dictionary<ModPlatform, Exception>();
        var remaining = Enumerable.Range(0, queries.Length).ToArray();
        int end = (request.Page + 1) * request.PageSize;
        ModProject[] ordered = [];
        bool success = false;
        for (int page = 0; remaining.Length > 0 && page < 500; page++)
        {
            var more = new bool[queries.Length];
            await Parallel.ForEachAsync(remaining, new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = token },
                async (index, ct) =>
                {
                    var query = queries[index] with { Page = page, PageSize = 50 };
                    try
                    {
                        ModSearchResult? result;
                        lock (_prefix) _prefix.TryGetValue(query, out result);
                        if (result is null)
                        {
                            result = await fetch(query, ct);
                            if (result.FailedPlatforms.Count == 0)
                            {
                                lock (_prefix)
                                {
                                    if (_prefix.Count < 24) _prefix[query] = result;
                                }
                            }
                        }
                        projects[index].AddRange(result.Projects);
                        more[index] = result.HasMore && result.Projects.Count > 0;
                        lock (errors)
                        {
                            success = true;
                            foreach (var pair in result.SourceErrors) errors.TryAdd(pair.Key, pair.Value);
                        }
                    }
                    catch (AggregateException error) when (!ct.IsCancellationRequested)
                    {
                        lock (errors) errors.TryAdd(query.Platform, error);
                    }
                });
            if (!success) throw new AggregateException(errors.Values);
            remaining = remaining.Where(index => more[index]).ToArray();
            var ranked = projects.SelectMany(list => list.Select((item, rank) => (item, rank)))
                .OrderBy(pair => pair.rank).Select(pair => pair.item).DistinctBy(item => (item.Platform, item.Id));
            ordered = (request.SortOrder == ModSortOrder.Downloads
                ? ranked.OrderByDescending(item => item.Downloads).ThenBy(item => item.Id, StringComparer.Ordinal)
                : ranked).ToArray();
            // 所有尚未读完的分支都要覆盖本页边界, 否则翻页时合并顺序会改变.
            if (ordered.Length > end && (request.SortOrder == ModSortOrder.Relevance
                ? remaining.All(i => projects[i].Count >= end)
                : remaining.All(i => projects[i][^1].Downloads <= ordered[end - 1].Downloads))) break;
        }
        return new(ordered.Skip(end - request.PageSize).Take(request.PageSize).ToArray(), ordered.Length,
            ordered.Length > end || remaining.Length != 0, errors.Keys.ToArray()) { SourceErrors = errors };
    }
}
