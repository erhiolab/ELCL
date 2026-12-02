using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;

using ErhioLab.Craft.Launcher.Caching;

namespace ErhioLab.Craft.Launcher.Online;

internal sealed class TerracottaSession
{
    internal static TerracottaSession Shared { get; } = new();
    private readonly SemaphoreSlim _gate = new(1);
    private readonly CancellationTokenSource _lifetime = new();
    private TerracottaApi? _api;
    internal TerracottaApi? Current => Volatile.Read(ref _api);

    internal async Task<TerracottaApi> StartAsync(IProgress<TerracottaStartProgress>? progress = null)
    {
        var token = _lifetime.Token;
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (Current is { } current) return current;
            string binary = await TerracottaInstallation.EnsureAsync(progress, token).ConfigureAwait(false);
            progress?.Report(new(TerracottaStartStage.Launching));
            string runtime = Path.Combine(TerracottaInstallation.DataDirectory, "runtime");
            if (CacheFileTree.IsLinked(runtime)) throw new IOException("不能通过链接目录保存陶瓦联机运行数据.");
            Directory.CreateDirectory(runtime);

            string handshake = LauncherCache.Shared.Workspace("terracotta-start");
            try
            {
                Directory.CreateDirectory(handshake);
                string portFile = Path.Combine(handshake, "port.json");
                var start = new ProcessStartInfo(binary) { WorkingDirectory = Path.GetDirectoryName(binary)!, UseShellExecute = false, CreateNoWindow = true };
                // 单独的临时目录隔离陶瓦的单实例锁和日志, 不关闭其他启动器的联机核心.
                start.Environment["TEMP"] = runtime;
                start.Environment["TMP"] = runtime;
                start.ArgumentList.Add("--hmcl");
                start.ArgumentList.Add(portFile);
                token.ThrowIfCancellationRequested();
                using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动陶瓦联机核心.");
                var watchdog = Stopwatch.StartNew();
                while (!File.Exists(portFile))
                {
                    if (process.HasExited && process.ExitCode != 0)
                        throw new IOException($"陶瓦联机引导进程退出, 代码={process.ExitCode}.");
                    if (watchdog.Elapsed >= TimeSpan.FromSeconds(12)) throw new TimeoutException("陶瓦联机核心启动超时.");
                    await Task.Delay(100, token).ConfigureAwait(false);
                }

                using var document = JsonDocument.Parse(await File.ReadAllTextAsync(portFile, token).ConfigureAwait(false));
                if (!document.RootElement.TryGetProperty("port", out var property) || !property.TryGetInt32(out int port)
                                                                                   || port is < 1 or > 65535) throw new InvalidDataException("陶瓦联机返回了无效的控制端口.");
                var api = new TerracottaApi(port);
                var meta = await api.MetadataAsync(token).ConfigureAwait(false);
                if (meta.Version?.TrimStart('v') != TerracottaInstallation.Version || string.IsNullOrWhiteSpace(meta.EasyTierVersion))
                    throw new InvalidDataException("本机联机核心的版本与 ELCL 支持的版本不符.");
                Volatile.Write(ref _api, api);
                App.Logger.Information("Terracotta", $"联机核心已就绪: {meta.Version}, EasyTier={meta.EasyTierVersion}.");
                return api;
            }
            finally
            {
                LauncherCache.Shared.RemoveWorkspace(handshake, (path, error) => App.Logger.Error("Terracotta", $"无法清理握手目录: {path}.", error));
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    internal void Forget(TerracottaApi api) => Interlocked.CompareExchange(ref _api, null, api);

    internal async Task StopAsync(CancellationToken token = default)
    {
        await _gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (Current is not { } api) return;
            App.Logger.Information("Terracotta", "开始关闭联机核心.");
            // 上游退出处理可能在写出响应前关闭连接.
            try
            {
                await api.ShutdownAsync(token).ConfigureAwait(false);
            }
            catch (HttpRequestException error) when (error.StatusCode is null)
            {
                App.Logger.Warning("Terracotta", "联机核心关闭了控制连接.");
            }

            Forget(api);
            App.Logger.Information("Terracotta", "已关闭联机核心.");
        }
        finally
        {
            _gate.Release();
        }
    }

    internal void StopOnExit()
    {
        _lifetime.Cancel();
        using var exit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            StopAsync(exit.Token).GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is OperationCanceledException or HttpRequestException)
        {
            App.Logger.Error("Terracotta", "退出时未能确认联机核心已关闭.", error);
        }
    }
}
