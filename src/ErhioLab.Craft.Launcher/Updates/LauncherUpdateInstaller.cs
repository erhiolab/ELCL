using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ErhioLab.Craft.Launcher.Updates;

/// <summary>使用当前单文件 EXE 的临时副本, 在旧进程退出后替换文件.</summary>
internal static class LauncherUpdateInstaller
{
    private const string WorkspacePrefix = ".elcl-update-";
    private const string WorkerArgument = "--apply-launcher-update";
    private const string ResultArgument = "--launcher-update-result";
    private const string WorkerName = "updater.exe";
    private const string CandidateName = "candidate.exe";
    private const string PreviousName = "previous.exe";
    private const string ErrorName = "update-error.txt";

    internal static string? Distribution { get; } = RuntimeInformation.ProcessArchitecture == Architecture.X64
        ? typeof(App).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "ElclDistribution")?.Value
        : null;

    internal static bool CanInstall => Distribution is "self-contained" or "framework-dependent" && Environment.ProcessPath is { } path && Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(path).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase);

    internal static async Task<PreparedUpdate> PrepareAsync(GitHubLauncherReleases source, LauncherRelease release, CancellationToken token)
    {
        string executable = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定当前程序路径.");
        if (!CanInstall) throw new InvalidOperationException("当前构建不支持自更新.");
        VerifyRegularFile(executable);
        string directory = Path.Combine(Path.GetDirectoryName(executable)!, WorkspacePrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            string checksum = await source.DownloadAsync(release, Distribution!, Path.Combine(directory, CandidateName), token).ConfigureAwait(false);
            await using (var original = File.OpenRead(executable))
            await using (var helper = new FileStream(Path.Combine(directory, WorkerName), FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
                await original.CopyToAsync(helper, token).ConfigureAwait(false);
            return new PreparedUpdate(directory, executable, checksum);
        }
        catch
        {
            TryDeleteWorkspace(directory);
            throw;
        }
    }

    internal sealed class PreparedUpdate(string directory, string executable, string checksum) : IDisposable
    {
        private bool _launched;

        internal void StartWorker()
        {
            using var current = Process.GetCurrentProcess();
            var start = CreateStart(Path.Combine(directory, WorkerName), Path.GetDirectoryName(executable)!);
            start.ArgumentList.Add(WorkerArgument);
            AddProcessIdentity(start, current);
            start.ArgumentList.Add(Path.GetFileName(executable));
            start.ArgumentList.Add(checksum);
            using var worker = Process.Start(start) ?? throw new IOException("无法启动更新程序.");
            _launched = true;
        }

        public void Dispose()
        {
            if (!_launched) TryDeleteWorkspace(directory);
        }
    }

    internal static bool IsWorkerInvocation(string[] args) => args is [WorkerArgument, ..];

    internal static int RunWorker(string[] args)
    {
        string? worker = Environment.ProcessPath;
        string? directory = worker is null ? null : Path.GetDirectoryName(worker);
        if (
            directory is null ||
            !IsWorkspaceName(Path.GetFileName(directory)) ||
            Path.GetFileName(worker) != WorkerName ||
            !Directory.Exists(directory) ||
            IsReparsePoint(directory) ||
            args is not [WorkerArgument, var pidText, var ticksText, var fileName, var checksum] ||
            !int.TryParse(pidText, out int pid) ||
            pid <= 0 ||
            pid == Environment.ProcessId ||
            !long.TryParse(ticksText, out long ticks) ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            !GitHubLauncherReleases.IsSha256(checksum)
        ) return 1;

        string parentDirectory = Path.GetDirectoryName(directory)!;
        string target = Path.Combine(parentDirectory, fileName);
        string candidate = Path.Combine(directory, CandidateName);
        string previous = Path.Combine(directory, PreviousName);
        bool canRestart = false;
        bool replaced = false;
        try
        {
            WaitForExit(pid, ticks, target);
            canRestart = true;
            VerifyRegularFile(target);
            VerifyRegularFile(candidate);
            using (var stream = File.OpenRead(candidate))
                if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(checksum, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("替换前的 SHA-256 校验失败.");

            // 同卷替换, 原程序另存为备份, 不移动配置或游戏目录.
            File.Replace(candidate, target, previous);
            replaced = true;
            StartLauncher(target, directory, success: true);
            return 0;
        }
        catch (Exception error) when (IsUpdateFailure(error))
        {
            try
            {
                if (File.Exists(previous) && (replaced || !File.Exists(target)))
                    File.Move(previous, target, overwrite: true);
                File.WriteAllText(Path.Combine(directory, ErrorName), error.ToString());
                if (canRestart) StartLauncher(target, directory, success: false);
            }
            catch (Exception recoveryError) when (IsUpdateFailure(recoveryError))
            {
                try
                {
                    File.WriteAllText(Path.Combine(directory, ErrorName), $"{error}\n{recoveryError}");
                }
                catch (Exception loggingError) when (IsUpdateFailure(loggingError))
                {
                    /* 无法写入时保留更新目录. */
                }
            }

            return 1;
        }
    }

    internal static (bool Success, string? Error)? TakeResult(string[] args)
    {
        int index = Array.IndexOf(args, ResultArgument);
        if (index < 0 || index + 2 >= args.Length || !IsWorkspaceName(args[index + 1]) || args[index + 2] is not ("ok" or "failed")) return null;
        string directory = Path.Combine(AppContext.BaseDirectory, args[index + 1]);
        if (!Directory.Exists(directory) || IsReparsePoint(directory)) return null;
        bool success = args[index + 2] == "ok";
        string? error = null;
        string report = Path.Combine(directory, ErrorName);
        if (!success && File.Exists(report) && !IsReparsePoint(report)) error = File.ReadAllText(report);
        TryDeleteWorkspace(directory);
        return (success, error);
    }

    private static void StartLauncher(string executable, string directory, bool success)
    {
        using var current = Process.GetCurrentProcess();
        var start = CreateStart(executable, Path.GetDirectoryName(executable)!);
        start.ArgumentList.Add("--restart-parent");
        AddProcessIdentity(start, current);
        start.ArgumentList.Add(ResultArgument);
        start.ArgumentList.Add(Path.GetFileName(directory));
        start.ArgumentList.Add(success ? "ok" : "failed");
        using var next = Process.Start(start) ?? throw new IOException("更新后无法启动 ELCL.");
    }

    private static ProcessStartInfo CreateStart(string file, string directory) => new(file)
    {
        WorkingDirectory = directory,
        UseShellExecute = false,
        CreateNoWindow = true
    };

    private static void AddProcessIdentity(ProcessStartInfo start, Process process)
    {
        start.ArgumentList.Add(process.Id.ToString(CultureInfo.InvariantCulture));
        start.ArgumentList.Add(process.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
    }

    private static void WaitForExit(int pid, long ticks, string target)
    {
        try
        {
            using var parent = Process.GetProcessById(pid);
            if (parent.HasExited || parent.StartTime.ToUniversalTime().Ticks != ticks) return;
            if (!string.Equals(parent.MainModule?.FileName, target, StringComparison.OrdinalIgnoreCase))
                throw new IOException("启动更新的进程与目标程序不一致.");
            if (!parent.WaitForExit(60_000)) throw new IOException("等待旧程序退出超时, 未替换文件.");
        }
        catch (ArgumentException)
        {
            /* 旧进程已经退出. */
        }
        catch (InvalidOperationException)
        {
            /* 查询时旧进程恰好退出. */
        }
    }

    private static bool IsWorkspaceName(string name) => name.StartsWith(WorkspacePrefix, StringComparison.Ordinal)
                                                        && Guid.TryParseExact(name.AsSpan(WorkspacePrefix.Length), "N", out _);

    private static bool IsReparsePoint(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static void VerifyRegularFile(string path)
    {
        if (!File.Exists(path) || IsReparsePoint(path)) throw new IOException($"更新文件不存在或不是普通文件: {path}.");
    }

    private static void TryDeleteWorkspace(string directory)
    {
        try
        {
            if (!Directory.Exists(directory) || IsReparsePoint(directory)) return;
            foreach (string name in new[] { CandidateName, PreviousName, ErrorName, WorkerName })
                File.Delete(Path.Combine(directory, name));
            Directory.Delete(directory);
        }
        catch (Exception error) when (IsUpdateFailure(error))
        {
            /* 仅清理本次生成的文件. */
        }
    }

    internal static bool IsUpdateFailure(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException
        or Win32Exception or InvalidOperationException;
}
