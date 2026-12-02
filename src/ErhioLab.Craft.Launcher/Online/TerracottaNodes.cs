using System.IO;
using System.Text.Json;

using ErhioLab.Craft.Launcher.Caching;

namespace ErhioLab.Craft.Launcher.Online;

internal static class TerracottaNodes
{
    internal const int Limit = 16;
    private static readonly string FilePath = Path.Combine(TerracottaInstallation.DataDirectory, "nodes.json");
    private static readonly HashSet<string> Schemes = new(StringComparer.OrdinalIgnoreCase) { "tcp", "udp", "wg", "ws", "wss", "quic", "http", "https" };

    // 陶瓦会自行合并内置节点, ELCL 不重复传入.
    internal static IReadOnlyList<string> BuiltIn { get; } =
    [
        "https://etnode.zkitefly.eu.org/node1", "https://etnode.zkitefly.eu.org/node2"
    ];

    internal static bool Valid(string address) => address.Length is > 0 and <= 512
                                                  && !address.Any(character => char.IsWhiteSpace(character) || char.IsControl(character))
                                                  && Uri.TryCreate(address, UriKind.Absolute, out var uri) && Schemes.Contains(uri.Scheme)
                                                  && !string.IsNullOrWhiteSpace(uri.Host) && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0
                                                  && (uri.Port is > 0 and <= 65535 || uri.Scheme is "ws" or "wss");

    internal static async Task<string[]> LoadAsync()
    {
        ValidatePath();
        if (!File.Exists(FilePath)) return [];
        string?[] values = JsonSerializer.Deserialize<string?[]>(await File.ReadAllTextAsync(FilePath).ConfigureAwait(false)) ?? [];
        return values.OfType<string>().Where(Valid).Distinct(StringComparer.OrdinalIgnoreCase).Take(Limit).ToArray();
    }

    internal static async Task SaveAsync(IEnumerable<string> nodes)
    {
        ValidatePath();
        Directory.CreateDirectory(TerracottaInstallation.DataDirectory);
        string temporary = Path.Combine(TerracottaInstallation.DataDirectory, $"nodes-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(nodes)).ConfigureAwait(false);
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static void ValidatePath()
    {
        if (CacheFileTree.IsLinked(TerracottaInstallation.DataDirectory) || CacheFileTree.IsLinked(FilePath))
            throw new IOException("不能通过链接目录读取陶瓦节点设置.");
    }
}
