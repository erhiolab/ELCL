using System.IO;
using System.Text.Json;

using ErhioLab.Craft.Launcher.Caching;

namespace ErhioLab.Craft.Launcher.Mods;

internal sealed record AutoModpackGroup(string Key, string Name, bool Current, string? ModsDirectory, string? Head);
internal sealed record PackModFile(string Path, string Name);

internal static class AutoModpackCatalog
{
    internal static List<AutoModpackGroup> Discover(string version, CancellationToken token)
    {
        List<AutoModpackGroup> groups = [];
        string root = Path.Combine(version, "automodpack");
        string client = Path.Combine(root, "client");
        string active = Path.Combine(client, "active", "mods");
        using var state = Read(Path.Combine(client, "active-state.json"));
        var manifest = Field(state?.RootElement ?? default, "manifest");
        string id = Text(state?.RootElement ?? default, "modpackId") ?? Text(manifest, "modpackId") ?? "";
        if (Directory.Exists(active) && !CacheFileTree.IsLinked(active))
            groups.Add(new("pack/" + id, Text(manifest, "modpackName") ?? ServerName(client, id), true, active, null));

        foreach (string folder in Folders(Path.Combine(client, "data", "packs")))
        {
            token.ThrowIfCancellationRequested();
            string key = Path.GetFileName(folder);
            if (groups.Count > 0 && key.Equals(id, StringComparison.OrdinalIgnoreCase)) continue;
            string path = Path.Combine(client, "history", key, "head.json");
            using var head = Read(path);
            if (head is null) continue;
            var policy = Field(head.RootElement, "policy");
            if (Field(policy, "categories").ValueKind != JsonValueKind.Object) continue;
            groups.Add(new("pack/" + key, Text(policy, "modpackName") ?? ServerName(client, key), false, null, path));
        }

        foreach (string folder in Folders(Path.Combine(root, "modpacks")))
        {
            token.ThrowIfCancellationRequested();
            string mods = Path.Combine(folder, "mods");
            if (Directory.Exists(mods) && !CacheFileTree.IsLinked(mods))
                groups.Add(new("folder/" + Path.GetFileName(folder), Path.GetFileName(folder), false, mods, null));
        }
        return groups;
    }

    private static string ServerName(string client, string id)
    {
        // 活动包 ID 来自清单, 只允许单个目录名. 仅显示玩家连接时使用的地址.
        if (id.Length == 0 || id.EndsWith('.') || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return "";
        using var data = Read(Path.Combine(client, "data", "packs", id, "connection.json"));
        string? origin = Text(Field(data?.RootElement ?? default, "connection"), "origin");
        if (origin is not { Length: > 0 and <= 261 } || origin.Any(char.IsWhiteSpace) || origin.Any(char.IsControl)
            || origin.IndexOfAny(['/', '\\', '@', '?', '#']) >= 0) return id;
        return Uri.TryCreate("minecraft://" + origin, UriKind.Absolute, out var uri)
            && uri.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6 ? origin : id;
    }

    internal static IEnumerable<PackModFile> Files(string version, AutoModpackGroup group, CancellationToken token)
    {
        if (group.ModsDirectory is { } directory)
        {
            if (CacheFileTree.IsLinked(directory)) yield break;
            foreach (string path in Core.Mods.LocalModManager.EnumerateFiles(directory, token))
                if (!CacheFileTree.IsLinked(path)) yield return new(path, Path.GetFileName(path));
            yield break;
        }

        // 非活动包只按当前清单和 PRESENT 记录定位对象, 不枚举缓存或使用历史版本.
        using var head = Read(group.Head!);
        if (head is null) yield break;
        var entries = Field(Field(head.RootElement, "ownershipLedger"), "entries");
        if (entries.ValueKind != JsonValueKind.Array) yield break;
        HashSet<string> present = new(StringComparer.Ordinal);
        foreach (var entry in entries.EnumerateArray())
        {
            token.ThrowIfCancellationRequested();
            if (Text(entry, "currentStatus") == "PRESENT" && Text(entry, "logicalPath") is { } path)
                present.Add(path);
        }
        string objects = Path.Combine(version, "automodpack", "client", "data", "objects");
        foreach (var category in Fields(Field(Field(head.RootElement, "policy"), "categories")))
        foreach (var option in Fields(category.Value))
        foreach (var file in Fields(Field(option.Value, "files")))
        {
            token.ThrowIfCancellationRequested();
            string logical = file.Name;
            if (!logical.StartsWith("mods/", StringComparison.Ordinal) || !present.Contains(logical)) continue;
            string name = logical[5..];
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                !(name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".litemod", StringComparison.OrdinalIgnoreCase))) continue;
            if (Text(file.Value, "sha1") is not { Length: 40 } hash || !hash.All(char.IsAsciiHexDigit)) continue;
            string path = Path.Combine(objects, hash[..2], hash[2..]);
            if (!File.Exists(path) || CacheFileTree.IsLinked(path)) continue;
            present.Remove(logical);
            yield return new(path, name);
        }
    }

    private static string[] Folders(string path)
    {
        if (!Directory.Exists(path) || CacheFileTree.IsLinked(path)) return [];
        return Directory.EnumerateDirectories(path).Where(item => !CacheFileTree.IsLinked(item)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static JsonDocument? Read(string path)
    {
        try
        {
            if (!File.Exists(path) || CacheFileTree.IsLinked(path)) return null;
            using var stream = File.OpenRead(path);
            if (stream.Length > 32 * 1024 * 1024) return null;
            return JsonDocument.Parse(stream);
        }
        catch (Exception error) when (error is JsonException || CacheFileTree.IsFileSystemError(error))
        {
            App.Logger.Error("Mods", "读取 AutoModpack 清单失败.", error);
            return null;
        }
    }

    private static IEnumerable<JsonProperty> Fields(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object ? value.EnumerateObject() : [];

    private static JsonElement Field(JsonElement value, string key) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(key, out var field) ? field : default;

    private static string? Text(JsonElement value, string key) =>
        Field(value, key) is { ValueKind: JsonValueKind.String } field && field.GetString()?.Trim() is { Length: > 0 } text ? text : null;
}
