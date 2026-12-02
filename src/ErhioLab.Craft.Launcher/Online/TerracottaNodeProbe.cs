using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;

namespace ErhioLab.Craft.Launcher.Online;

internal enum NodeReachability
{
    Unchecked,
    Checking,
    Reachable,
    Unreachable,
    SourceOnly,
    Unsupported
}

internal readonly record struct NodeProbeResult(NodeReachability Status, long? Milliseconds = null);

internal static class TerracottaNodeProbe
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false });
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(4);

    internal static async Task<NodeProbeResult> CheckAsync(string address, CancellationToken token)
    {
        if (!TerracottaNodes.Valid(address) || !Uri.TryCreate(address, UriKind.Absolute, out var uri))
            return new(NodeReachability.Unsupported);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(Deadline);
        try
        {
            return uri.Scheme switch
            {
                "http" or "https" => await CheckSourceAsync(uri, timeout.Token).ConfigureAwait(false),
                "tcp" => await CheckTcpAsync(uri, timeout.Token).ConfigureAwait(false),
                "ws" or "wss" => await CheckSocketAsync(uri, timeout.Token).ConfigureAwait(false),
                _ => new(NodeReachability.Unsupported)
            };
        }
        catch (Exception error) when (error is HttpRequestException or SocketException or WebSocketException or IOException or OperationCanceledException)
        {
            token.ThrowIfCancellationRequested();
            return new(NodeReachability.Unreachable);
        }
    }

    private static async Task<NodeProbeResult> CheckTcpAsync(Uri uri, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        using var client = new TcpClient();
        await client.ConnectAsync(uri.IdnHost, uri.Port, token).ConfigureAwait(false);
        return new(NodeReachability.Reachable, watch.ElapsedMilliseconds);
    }

    private static async Task<NodeProbeResult> CheckSocketAsync(Uri uri, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(uri, token).ConfigureAwait(false);
        return new(NodeReachability.Reachable, watch.ElapsedMilliseconds);
    }

    private static async Task<NodeProbeResult> CheckSourceAsync(Uri uri, CancellationToken token)
    {
        var watch = Stopwatch.StartNew();
        using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        long sourceTime = watch.ElapsedMilliseconds;
        if ((int)response.StatusCode is >= 300 and < 400) return new(NodeReachability.SourceOnly, sourceTime);
        if (!response.IsSuccessStatusCode) return new(NodeReachability.Unreachable);
        var sourceOnly = new NodeProbeResult(NodeReachability.SourceOnly, sourceTime);
        byte[] buffer = new byte[8193];
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        int read = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, token).ConfigureAwait(false);
        if (read == buffer.Length) return sourceOnly;

        // HTTP 节点可返回一行一个节点地址. 仅探测有限个公开 TCP 地址, 不跟随重定向访问内网.
        var candidates = Encoding.UTF8.GetString(buffer, 0, read).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.StartsWith("tcp://", StringComparison.OrdinalIgnoreCase) && TerracottaNodes.Valid(line))
            .Select(line => new Uri(line)).Distinct().Take(2);
        foreach (var peer in candidates)
        {
            using var peerTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            peerTimeout.CancelAfter(TimeSpan.FromSeconds(1.5));
            var peerToken = peerTimeout.Token;
            try
            {
                var addresses = await Dns.GetHostAddressesAsync(peer.IdnHost, peerToken).ConfigureAwait(false);
                foreach (var address in addresses.Where(IsPublic).Take(2))
                {
                    using var client = new TcpClient(address.AddressFamily);
                    var peerWatch = Stopwatch.StartNew();
                    await client.ConnectAsync(address, peer.Port, peerToken).ConfigureAwait(false);
                    return new(NodeReachability.Reachable, peerWatch.ElapsedMilliseconds);
                }
            }
            catch (Exception error) when (error is SocketException or OperationCanceledException)
            {
                if (token.IsCancellationRequested) break;
            }
        }

        return sourceOnly;
    }

    private static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        // IPv6 只允许全局单播, 排除 ULA、链路本地等地址.
        if (bytes.Length == 16) return (bytes[0] & 0xE0) == 0x20;
        return bytes[0] is > 0 and < 224 and not (10 or 127)
               && !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
               && !(bytes[0] == 169 && bytes[1] == 254)
               && !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
               && !(bytes[0] == 192 && bytes[1] is 0 or 168)
               && !(bytes[0] == 198 && bytes[1] is 18 or 19);
    }
}
