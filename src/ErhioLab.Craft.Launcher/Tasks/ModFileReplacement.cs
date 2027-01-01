using System.IO;
using System.Security.Cryptography;

using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Mods;
using ErhioLab.Craft.Launcher.Notifications;

namespace ErhioLab.Craft.Launcher.Tasks;

internal static class ModFileReplacement
{
    internal static async Task InstallAsync(string directory, string[] downloaded, IReadOnlyList<LocalModInfo> oldFiles, CancellationToken token)
    {
        if (oldFiles.Count == 0)
        {
            await LocalModManager.InstallAsync(directory, downloaded, token);
            return;
        }

        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (CacheFileTree.IsLinked(root)) throw new IOException(CommunityMods.L("linkedDownloadDirectory"));
        // 先在目标卷准备新文件, 再移动旧文件. 缩短旧文件暂时不在原位置的时间.
        string staging = Path.Combine(root, ".elcl-replace-" + Guid.NewGuid().ToString("N"));
        if (CacheFileTree.IsLinked(staging)) throw new IOException(CommunityMods.L("linkedDownloadDirectory"));
        Directory.CreateDirectory(staging);
        string pending = Path.Combine(staging, "new");
        IReadOnlyList<string> ready = [];
        var moved = new List<(string Original, string Backup)>();
        var published = new List<(string Path, string Staged)>();
        try
        {
            ready = await LocalModManager.InstallAsync(pending, downloaded, token);
            foreach (var old in oldFiles)
            {
                token.ThrowIfCancellationRequested();
                string path = Path.GetFullPath(old.Path);
                if (!string.Equals(Path.GetDirectoryName(path), root, StringComparison.OrdinalIgnoreCase) ||
                    CacheFileTree.IsLinked(path) || !File.Exists(path)) throw Changed(old);

                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                var hash = Convert.ToHexStringLower(await SHA1.HashDataAsync(stream, token));
                if (!hash.Equals(old.Sha1, StringComparison.OrdinalIgnoreCase)) throw Changed(old);
                string backup = Path.Combine(staging, Path.GetFileName(path));
                File.Move(path, backup);
                moved.Add((path, backup));
            }

            foreach (string source in ready)
            {
                token.ThrowIfCancellationRequested();
                string target = Path.Combine(root, Path.GetFileName(source));
                string enabled = target.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase) ? target[..^9]
                    : target.EndsWith(".disable", StringComparison.OrdinalIgnoreCase) ? target[..^8] : target;
                foreach (string path in new[] { enabled, enabled + ".disabled", enabled + ".disable" })
                    if (File.Exists(path) || Directory.Exists(path) || CacheFileTree.IsLinked(path))
                        throw new IOException(string.Format(CommunityMods.L("fileExists"), Path.GetFileName(path)));
                File.Move(source, target);
                published.Add((target, source));
            }
            token.ThrowIfCancellationRequested();
        }
        catch
        {
            bool restored = true;
            foreach (var (path, source) in published)
            {
                try { File.Move(path, source); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    restored = false;
                    App.Logger.Error("Mods", $"无法撤回新安装的 Mods: {path}.", error);
                }
            }

            foreach (var (original, backup) in moved)
            {
                try { File.Move(backup, original); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    restored = false;
                    App.Logger.Error("Mods", $"无法还原原有 Mods: {original}, 暂存文件={backup}.", error);
                }
            }

            if (restored) Clean(staging, pending, ready);
            else LauncherToasts.Error(string.Format(CommunityMods.L("replacementBackupKept"), staging));
            throw;
        }

        Clean(staging, pending, moved.Select(item => item.Backup));
    }

    private static IOException Changed(LocalModInfo old) => new(string.Format(CommunityMods.L("replacementChanged"), old.FileName));

    private static void Clean(string directory, string pending, IEnumerable<string> files)
    {
        try
        {
            if (CacheFileTree.IsLinked(pending)) throw new IOException(CommunityMods.L("linkedDownloadDirectory"));
            foreach (string file in files) File.Delete(file);
            if (Directory.Exists(pending)) Directory.Delete(pending);
            Directory.Delete(directory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            App.Logger.Error("Mods", $"无法清理替换 Mods 的暂存文件: {directory}.", error);
            LauncherToasts.Error(string.Format(CommunityMods.L("replacementBackupKept"), directory));
        }
    }
}
