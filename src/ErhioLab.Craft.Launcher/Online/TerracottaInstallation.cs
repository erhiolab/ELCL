using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Core.Downloads;
using ErhioLab.Craft.Launcher.Tasks;

namespace ErhioLab.Craft.Launcher.Online;

internal enum TerracottaStartStage
{
    Preparing,
    Downloading,
    Verifying,
    Launching
}

internal readonly record struct TerracottaStartProgress(TerracottaStartStage Stage, long Received = 0, long Total = 0);

internal static class TerracottaInstallation
{
    internal const string Version = "0.4.2";
    private const string RuntimeLibrary = "VCRUNTIME140.DLL";
    internal static string DataDirectory { get; } = Path.Combine(AppContext.BaseDirectory, "ELCL", "terracotta");

    internal static async Task<string> EnsureAsync(IProgress<TerracottaStartProgress>? progress, CancellationToken token)
    {
        var (arch, size, sha256) = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64 => ("x86_64", 8135914L, "07EBE139E3CA5F74576E58B1A96EFE59ABDFBE148D3F1A49BFDCA8B6F70745F0"),
            Architecture.Arm64 => ("arm64", 7211225L, "ACFAB0A87A02DEDC6DAB7C05303186C8907F56F815548B693FB3324358DA7D14"),
            _ => throw new PlatformNotSupportedException("陶瓦联机没有适用于该架构的 Windows 发行包.")
        };
        var package = $"terracotta-{Version}-windows-{arch}";
        var target = Path.Combine(DataDirectory, "core", package);
        var executable = Path.Combine(target, package + ".exe");
        var runtime = Path.Combine(target, RuntimeLibrary);
        if (CacheFileTree.IsLinked(target) || CacheFileTree.IsLinked(executable) || CacheFileTree.IsLinked(runtime))
            throw new IOException("不能从链接目录启动陶瓦联机核心.");
        if (File.Exists(executable) && File.Exists(runtime)) return executable;

        var work = LauncherCache.Shared.Workspace("terracotta");
        var archive = Path.Combine(work, package + "-pkg.tar.gz");
        var source = new Uri($"https://github.com/burningtnt/Terracotta/releases/download/v{Version}/{Path.GetFileName(archive)}");
        App.Logger.Information("Terracotta", $"开始下载陶瓦联机核心 v{Version}, 架构={arch}.");
        try
        {
            var request = new DownloadTaskRequest("Terracotta", [new DownloadFileRequest(archive, [source], size)]);
            progress?.Report(new(TerracottaStartStage.Downloading, 0, size));
            var reporter = progress is null ? null : new DownloadProgressRelay(progress, size);
            await App.Downloads.Enqueue(request, LauncherDownloadPolicy.Capture(), reporter, token).Completion.ConfigureAwait(false);
            progress?.Report(new(TerracottaStartStage.Verifying));
            await ExtractAsync(archive, work, package + ".exe", sha256, token).ConfigureAwait(false);
            Directory.CreateDirectory(target);
            File.Move(Path.Combine(work, RuntimeLibrary), runtime, overwrite: true);
            File.Move(Path.Combine(work, package + ".exe"), executable, overwrite: true);
            App.Logger.Information("Terracotta", $"已安装并校验陶瓦联机核心 v{Version}, 架构={arch}.");
            return executable;
        }
        finally
        {
            LauncherCache.Shared.RemoveWorkspace(work, (path, error) => App.Logger.Error("Terracotta", $"无法清理下载工作目录: {path}.", error));
        }
    }

    private sealed class DownloadProgressRelay(IProgress<TerracottaStartProgress> target, long total) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) =>
            target.Report(new(TerracottaStartStage.Downloading, Math.Clamp(value.BytesReceived, 0, total), total));
    }

    private static async Task ExtractAsync(string archive, string work, string executable, string expected, CancellationToken token)
    {
        await using var input = File.OpenRead(archive);
        if (!Convert.ToHexString(await SHA256.HashDataAsync(input, token).ConfigureAwait(false)).Equals(expected, StringComparison.Ordinal))
            throw new InvalidDataException("陶瓦联机安装包的 SHA-256 与上游发行版不符.");

        input.Position = 0;
        await using var gzip = new GZipStream(input, CompressionMode.Decompress);
        await using var reader = new TarReader(gzip);
        HashSet<string> pending = new(StringComparer.OrdinalIgnoreCase) { executable, RuntimeLibrary };
        while (await reader.GetNextEntryAsync(cancellationToken: token).ConfigureAwait(false) is { } entry)
        {
            if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile)
                || entry.DataStream is not { } file || !pending.Remove(entry.Name))
                throw new InvalidDataException("陶瓦联机安装包包含未识别的文件.");
            string fileName = entry.Name.Equals(executable, StringComparison.OrdinalIgnoreCase) ? executable : RuntimeLibrary;
            await using var output = File.Create(Path.Combine(work, fileName));
            await file.CopyToAsync(output, token).ConfigureAwait(false);
        }

        if (pending.Count != 0) throw new InvalidDataException("陶瓦联机安装包不完整.");
    }
}
