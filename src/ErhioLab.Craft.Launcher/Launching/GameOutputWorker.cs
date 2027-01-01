using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace ErhioLab.Craft.Launcher.Launching;

internal static class GameOutputWorker
{
    internal const string Argument = "--elcl-game-output";
    private sealed record Streams(long Output, long Error, long Log, string[] Secrets);

    internal static Process? Start(Process game, Stream log, string[] secrets)
    {
        Process? worker = null;
        try
        {
            string executable = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定启动器路径.");
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true,
                StandardInputEncoding = new UTF8Encoding(false), WorkingDirectory = AppContext.BaseDirectory
            };
            if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, typeof(App).Assembly.GetName().Name + ".dll"));
            start.ArgumentList.Add(Argument);
            worker = Process.Start(start) ?? throw new IOException("无法启动游戏日志进程.");
            // 仅经匿名管道传递脱敏参数, 不写入命令行或会话记录.
            using var input = worker.StandardInput;
            var streams = new Streams(Copy(game.StandardOutput.BaseStream, worker), Copy(game.StandardError.BaseStream, worker), Copy(log, worker), secrets);
            input.WriteLine(JsonSerializer.Serialize(streams));
            return worker;
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            worker?.Dispose();
            App.Logger.Error("Launch", "独立日志读取不可用, 本次由启动器读取游戏输出.", error);
            return null;
        }
    }

    private static long Copy(Stream stream, Process worker)
    {
        SafeHandle handle = stream switch
        {
            FileStream file => file.SafeFileHandle,
            PipeStream pipe => pipe.SafePipeHandle,
            _ => throw new NotSupportedException("不支持的进程流.")
        };
        const uint sameAccess = 2;
        if (!DuplicateHandle(new IntPtr(-1), handle, worker.SafeHandle, out var copy, 0, false, sameAccess))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return copy.ToInt64();
    }

    internal static async Task<int> RunAsync()
    {
        try
        {
            using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            if (await input.ReadLineAsync() is not { } line || JsonSerializer.Deserialize<Streams>(line) is not { } data) return 1;
            using var output = new StreamReader(Open(data.Output, FileAccess.Read), Encoding.UTF8);
            using var error = new StreamReader(Open(data.Error, FileAccess.Read), Encoding.UTF8);
            using var log = new StreamWriter(Open(data.Log, FileAccess.Write), new UTF8Encoding(false)) { AutoFlush = true };
            await RunningGame.DrainAsync(output, error, log, data.Secrets);
            return 0;
        }
        catch (Exception)
        {
            // 不输出包含敏感参数的管道内容, 由启动器接管读取.
            return 1;
        }
    }

    private static FileStream Open(long handle, FileAccess access) => new(new SafeFileHandle(new IntPtr(handle), true), access);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DuplicateHandle(IntPtr source, SafeHandle handle, SafeProcessHandle target, out IntPtr copy,
        uint access, bool inherit, uint options);
}
