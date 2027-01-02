using System.IO;

using ErhioLab.Craft.Launcher.Core.Mods;

namespace ErhioLab.Craft.Launcher.Mods;

internal sealed class ModInstallSelection(ModBrowserContext target, bool autoDependencies)
{
    internal sealed record Entry(ModDownloadItem Item, bool Skipped, bool Pinned, bool Primary);

    private readonly Dictionary<string, ModFile> _choices = [];
    private readonly HashSet<string> _skipped = [];
    private readonly Dictionary<(string, string), List<ModDownloadItem>> _children = [];

    internal void Select(ModProject project, ModFile? file)
    {
        if (file is null) _skipped.Add(project.Id);
        else
        {
            _skipped.Remove(project.Id);
            _choices[project.Id] = file;
        }
    }

    internal async Task<Entry[]> ResolveAsync(ModDownloadItem main, CancellationToken token)
    {
        Dictionary<string, Entry> entries = [];
        await Visit(main, true);
        return entries.Values.ToArray();

        async Task Visit(ModDownloadItem item, bool pinned)
        {
            token.ThrowIfCancellationRequested();
            string id = item.Project.Id;
            bool skipped = id != main.Project.Id && _skipped.Contains(id);
            if (entries.TryGetValue(id, out var seen))
            {
                if (pinned && !skipped && seen.Item.File.Id != item.File.Id)
                    throw new InvalidDataException(CommunityMods.L("updateConflict"));
                if (pinned) entries[id] = seen with { Pinned = true };
                return;
            }
            if (entries.Count >= 128) throw new InvalidDataException(CommunityResourceCatalog.L("tooManyDependencies"));
            if (!pinned && _choices.TryGetValue(id, out var selected)) item = new(item.Project, selected);
            entries.Add(id, new(item, skipped, pinned && id != main.Project.Id, id == main.Project.Id));
            if (skipped || !autoDependencies || item.File.RequiredDependencies.Count == 0) return;

            // 只向核心请求直接前置, 继续按玩家选定的文件递归, 跳过的分支不展开.
            var key = (id, item.File.Id);
            if (!_children.TryGetValue(key, out var children))
            {
                children = [];
                await CommunityMods.Client().CreateDownloadPlanAsync(item.Project, item.File, target.GameVersion,
                    target.Loader, null, (child, _) =>
                    {
                        if (child.Project.Id == id) return Task.FromResult(true);
                        children.Add(child);
                        return Task.FromResult(false);
                    }, token);
                _children.Add(key, children);
            }
            foreach (var child in children)
            {
                bool exact = item.Project.Platform == ModPlatform.Modrinth &&
                    item.File.RequiredDependencies.Any(dep => dep.VersionId == child.File.Id);
                await Visit(child, exact);
            }
        }
    }
}
