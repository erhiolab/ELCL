using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace ErhioLab.Craft.Launcher.Online;

internal sealed record TerracottaMetadata(
    [property: JsonPropertyName("version")]
    string? Version,
    [property: JsonPropertyName("compile_timestamp")]
    string? CompileTimestamp,
    [property: JsonPropertyName("easytier_version")]
    string? EasyTierVersion,
    [property: JsonPropertyName("yggdrasil_port")]
    int ScaffoldingPort,
    [property: JsonPropertyName("target_tuple")]
    string Target,
    [property: JsonPropertyName("target_arch")]
    string? Architecture,
    [property: JsonPropertyName("target_vendor")]
    string? Vendor,
    [property: JsonPropertyName("target_os")]
    string? Os,
    [property: JsonPropertyName("target_env")]
    string? Environment);

internal sealed record TerracottaProfile(
    [property: JsonPropertyName("machine_id")]
    string? MachineId,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("vendor")] string? Vendor,
    [property: JsonPropertyName("kind")] string? Kind);

internal sealed record TerracottaState(
    [property: JsonPropertyName("index")] long Index,
    [property: JsonPropertyName("state")] string State,
    [property: JsonPropertyName("room")] string? Room,
    [property: JsonPropertyName("url")] string? Address,
    [property: JsonPropertyName("difficulty")]
    string? Difficulty,
    [property: JsonPropertyName("type")] int? ErrorType,
    [property: JsonPropertyName("profile_index")]
    int? ProfileIndex,
    [property: JsonPropertyName("profiles")]
    TerracottaProfile?[]? Profiles);

internal sealed class TerracottaApi(int port)
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(3),
        MaxResponseContentBufferSize = 32 * 1024 * 1024
    };

    internal Uri WebAddress { get; } = new($"http://127.0.0.1:{port.ToString(CultureInfo.InvariantCulture)}/");

    internal Task<TerracottaMetadata> MetadataAsync(CancellationToken token) => JsonAsync<TerracottaMetadata>("meta", token);
    internal Task<TerracottaState> StateAsync(CancellationToken token) => JsonAsync<TerracottaState>("state", token);
    internal Task ResetAsync(CancellationToken token) => CommandAsync("state/ide", token);
    internal Task ShutdownAsync(CancellationToken token) => CommandAsync("panic?peaceful=true", token);
    internal Task<byte[]> LogsAsync(CancellationToken token) => Client.GetByteArrayAsync(new Uri(WebAddress, "log?fetch=true"), token);

    internal Task HostAsync(string? room, string? player, IEnumerable<string> nodes, CancellationToken token) =>
        CommandAsync(RoomRoute("state/scanning", room, player, nodes), token);

    internal Task JoinAsync(string room, string? player, IEnumerable<string> nodes, CancellationToken token) =>
        CommandAsync(RoomRoute("state/guesting", room, player, nodes), token);

    private static string RoomRoute(string route, string? room, string? player, IEnumerable<string> nodes)
    {
        List<string> query = [];
        if (!string.IsNullOrWhiteSpace(room)) query.Add("room=" + Uri.EscapeDataString(room));
        if (!string.IsNullOrWhiteSpace(player)) query.Add("player=" + Uri.EscapeDataString(player));
        query.AddRange(nodes.Select(node => "public_nodes=" + Uri.EscapeDataString(node)));
        return query.Count == 0 ? route : route + "?" + string.Join('&', query);
    }

    private async Task<T> JsonAsync<T>(string route, CancellationToken token) where T : class =>
        await Client.GetFromJsonAsync<T>(new Uri(WebAddress, route), token).ConfigureAwait(false)
        ?? throw new InvalidDataException("陶瓦联机返回了空响应.");

    private async Task CommandAsync(string route, CancellationToken token)
    {
        using var response = await Client.GetAsync(new Uri(WebAddress, route), token).ConfigureAwait(false);
        // 不将含邀请码、显示名或自定义节点的请求 URI 放入异常.
        if (!response.IsSuccessStatusCode) throw new HttpRequestException($"陶瓦联机拒绝操作 (HTTP {(int)response.StatusCode}).", null, response.StatusCode);
    }
}
