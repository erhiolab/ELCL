using System.IO;
using System.Text;
using System.Text.Json;

using ErhioLab.Craft.Launcher.Bedrock;

namespace ErhioLab.Craft.Launcher.Caching;

internal sealed class BedrockVersionCatalogCache(LauncherCache cache, string architecture)
{
    private string PathFor(BedrockPackageKind kind) => cache.BedrockCatalogPath(kind.ToString().ToLowerInvariant(), architecture);

    internal IReadOnlyList<BedrockVersion>? Load(BedrockPackageKind kind)
    {
        if (architecture.Length == 0) return null;
        string path = PathFor(kind);
        if (CacheFileTree.IsLinked(path) || !File.Exists(path)) return null;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (stream.Length > BedrockCatalog.MaxCatalogBytes) throw new InvalidDataException("基岩版版本缓存超出大小限制.");
        using var document = JsonDocument.Parse(stream);
        // 重用官方地址、包身份和架构检查, 不直接信任缓存里的安装包链接.
        var versions = BedrockCatalog.Parse(document.RootElement, kind, architecture);
        return versions.Count > 0 ? versions : throw new InvalidDataException("基岩版版本缓存没有适用条目.");
    }

    internal Task SaveAsync(BedrockPackageKind kind, JsonDocument document, CancellationToken token) => LauncherCache.WriteAsync(PathFor(kind), Encoding.UTF8.GetBytes(document.RootElement.GetRawText()), token);
}
