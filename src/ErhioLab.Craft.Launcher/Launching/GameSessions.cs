using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ErhioLab.Craft.Launcher.Launching;

/// <summary>仅保存已显示游戏窗口的本机实例, 不保存账户和启动参数.</summary>
internal sealed class GameSessions : IDisposable
{
    private sealed record Entry(int Pid, long Started, string Java, string Name, string VersionDirectory);
    private static readonly string Root = Path.Combine(AppContext.BaseDirectory, "ELCL", "running-games");
    private readonly string _file;
    private readonly EventWaitHandle _stop;

    private GameSessions(string file)
    {
        _file = file;
        _stop = new(false, EventResetMode.ManualReset, "ELCL-Stop-" + Path.GetFileNameWithoutExtension(file));
    }

    internal bool Stopping => _stop.WaitOne(0);

    internal static GameSessions? Register(RunningGame game, string name, string directory)
    {
        string file = Path.Combine(Root, Path.GetFileNameWithoutExtension(game.LogPath) + ".session");
        try
        {
            var process = game.Process;
            var entry = new Entry(process.Id, process.StartTime.ToUniversalTime().Ticks,
                process.MainModule?.FileName ?? throw new IOException("无法读取 Java 路径."), name, directory);
            Directory.CreateDirectory(Root);
            byte[] data = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(entry), Binding(file), DataProtectionScope.CurrentUser);
            using var sessionFile = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            sessionFile.Write(data);
            return new GameSessions(file);
        }
        catch (Exception error) when (IsSessionError(error))
        {
            App.Logger.Error("Launch", "无法登记游戏实例, 本次仅在当前启动器中跟踪.", error);
            return null;
        }
    }

    internal static async Task MonitorAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            do
            {
                var known = App.Tasks.Tasks.Where(t => t.IsRunningGame && t.IsActive)
                    .Select(t => Path.GetFileNameWithoutExtension(t.GameLogPath)).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var files = await Task.Run(() => FindFiles(known), token);
                foreach (string file in files)
                {
                    if (token.IsCancellationRequested) return;
                    await RestoreAsync(file, token);
                }
            } while (await timer.WaitForNextTickAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private static string[] FindFiles(HashSet<string?> known)
    {
        try
        {
            return Directory.Exists(Root)
                ? Directory.GetFiles(Root, "*.session").Where(path => !known.Contains(Path.GetFileNameWithoutExtension(path))).ToArray()
                : [];
        }
        catch (Exception error) when (IsSessionError(error))
        {
            App.Logger.Error("Launch", "无法读取运行中的游戏列表.", error);
            return [];
        }
    }

    private static byte[] Binding(string file) => Encoding.UTF8.GetBytes(file.ToUpperInvariant());

    private static Entry? ReadEntry(string file)
    {
        using var stream = File.OpenRead(file);
        if (stream.Length is 0 or > 131072) return null;
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        return JsonSerializer.Deserialize<Entry>(ProtectedData.Unprotect(data, Binding(file), DataProtectionScope.CurrentUser));
    }

    private static async Task RestoreAsync(string file, CancellationToken token)
    {
        Process? process = null;
        try
        {
            string id = Path.GetFileNameWithoutExtension(file);
            if (id.Length != 24 || id[8] != '-' || id[15] != '-' || !id[16..].All(char.IsAsciiHexDigit)) return;
            var entry = await Task.Run(() => ReadEntry(file), token);
            if (token.IsCancellationRequested) return;
            if (entry is null || entry.Pid <= 0 || string.IsNullOrEmpty(entry.Name) ||
                string.IsNullOrEmpty(entry.VersionDirectory) || string.IsNullOrEmpty(entry.Java) ||
                !Path.IsPathFullyQualified(entry.VersionDirectory) || !Path.IsPathFullyQualified(entry.Java)) return;
            string log = Path.Combine(AppContext.BaseDirectory, "ELCL", "logs", "game", id + ".log");
            if (App.Tasks.Tasks.Any(t => t.IsRunningGame && t.IsActive && t.GameLogPath == log)) return;
            try { process = Process.GetProcessById(entry.Pid); }
            catch (ArgumentException) { File.Delete(file); return; }
            // 固定进程句柄, 不能仅凭可复用的 PID 认领或结束进程.
            _ = process.SafeHandle;
            if (process.HasExited || process.StartTime.ToUniversalTime().Ticks != entry.Started)
            {
                File.Delete(file);
                return;
            }
            if (!string.Equals(process.MainModule?.FileName, entry.Java, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(entry.Java).ToLowerInvariant() is not ("java.exe" or "javaw.exe")
                || App.Tasks.Tasks.Any(t => t.IsRunningGame && t.IsActive && t.ProcessId == entry.Pid)) return;
            var session = new GameSessions(file);
            var game = process;
            var task = App.Tasks.TrackRunningGame(entry.Name, entry.VersionDirectory, entry.Pid,
                task => session.ObserveAsync(game, task), () => session.StopAsync(game), log);
            task.JavaExecutablePath = entry.Java;
            process = null;
        }
        catch (FileNotFoundException) { }
        catch (CryptographicException)
        {
            // 记录来自其他 Windows 用户或已损坏时, 不接管进程, 也不删除其他用户的记录.
        }
        catch (Exception error) when (IsSessionError(error))
        {
            App.Logger.Error("Launch", $"无法恢复游戏实例: {file}.", error);
        }
        finally { process?.Dispose(); }
    }

    private async Task<int> ObserveAsync(Process game, Tasks.LauncherTask task)
    {
        using (this)
        using (game)
        {
            await game.WaitForExitAsync();
            return Stopping && !task.IsStopping ? 0 : game.ExitCode;
        }
    }

    internal Task StopAsync(Process game)
    {
        if (game.HasExited) return Task.CompletedTask;
        _stop.Set();
        try { game.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (game.HasExited) { }
        catch
        {
            _stop.Reset();
            throw;
        }
        return Task.CompletedTask;
    }

    private static bool IsSessionError(Exception error) => error is IOException or UnauthorizedAccessException or
        Win32Exception or InvalidOperationException or ArgumentException or JsonException or NotSupportedException or CryptographicException;

    public void Dispose()
    {
        _stop.Dispose();
        try { File.Delete(_file); }
        catch (Exception error) when (IsSessionError(error)) { App.Logger.Error("Launch", "清理已退出游戏记录失败.", error); }
    }
}
