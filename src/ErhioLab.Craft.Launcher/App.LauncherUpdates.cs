using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.Tasks;
using ErhioLab.Craft.Launcher.Updates;

namespace ErhioLab.Craft.Launcher;

public partial class App
{
    private const string LauncherUpdatesLog = "LauncherUpdate";
    private static readonly CancellationTokenSource LauncherUpdateLifetime = new();
    private static bool _checkingLauncherUpdate;

    internal static string LauncherVersion { get; } = (typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? typeof(App).Assembly.GetName().Version?.ToString(3) ?? "0.0.0").Split('+', 2)[0];

    /// <summary>在界面线程合并检查、确认和重启操作, 两个手动入口共享同一个更新流程.</summary>
    internal static async Task CheckLauncherUpdatesAsync(bool manual)
    {
        if (_checkingLauncherUpdate)
        {
            if (manual) LauncherToasts.Information(LocalizationManager.Get("launcherUpdate.busy"));
            return;
        }

        if (!manual && Settings.LauncherUpdates == LauncherUpdateMode.Disabled) return;

        _checkingLauncherUpdate = true;
        bool installRequested = false;
        CancellationToken token = LauncherUpdateLifetime.Token;
        try
        {
            Logger.Information(LauncherUpdatesLog, $"开始检查启动器更新: 手动={manual}, 当前={LauncherVersion}.");
            if (manual) LauncherToasts.Information(LocalizationManager.Get("launcherUpdate.checking"));
            using var http = new HttpClient();
            http.Timeout = Timeout.InfiniteTimeSpan;
            http.DefaultRequestHeaders.UserAgent.ParseAdd(LauncherHttpUserAgent.Value);
            http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
            var source = new GitHubLauncherReleases(http, Downloads, LauncherDownloadPolicy.Capture());
            var currentVersion = Version.Parse(LauncherVersion);
            var release = await source.FindLatestAsync(currentVersion, Settings.ReceiveLauncherPreviews, LauncherUpdateInstaller.Distribution,
                error => Logger.Error(LauncherUpdatesLog, "按标签补查更新失败, 保留发布列表的结果.", error), token);
            token.ThrowIfCancellationRequested();

            if (release is null || (release.IsPreview && !Settings.ReceiveLauncherPreviews))
            {
                Logger.Information(LauncherUpdatesLog, "没有符合当前更新设置的发布版本.");
                if (manual) LauncherToasts.Information(LocalizationManager.Get("launcherUpdate.noRelease"));
                return;
            }

            int comparison = release.Version.CompareTo(currentVersion);
            if (comparison <= 0)
            {
                Logger.Information(LauncherUpdatesLog, $"无需更新: 当前={LauncherVersion}, 渠道最新={release.Tag}.");
                if (manual)
                {
                    if (comparison < 0) LauncherToasts.Information(LocalizationManager.Get("launcherUpdate.aheadOfLatest"));
                    else LauncherToasts.Success(LocalizationManager.Get("launcherUpdate.upToDate"));
                }

                return;
            }

            Logger.Information(LauncherUpdatesLog, $"发现启动器更新: {release.Tag}, 测试版={release.IsPreview}, 来自标签补查={release.FoundViaTag}.");
            if (!manual && Settings.LauncherUpdates == LauncherUpdateMode.Disabled) return;

            bool canInstall = LauncherUpdateInstaller.CanInstall;
            bool requiresConfirmation = !canInstall || (manual && Settings.LauncherUpdates == LauncherUpdateMode.Disabled)
                                                    || Settings.LauncherUpdates == LauncherUpdateMode.Notify;
            if (requiresConfirmation)
            {
                string message = string.Format(LocalizationManager.Get(canInstall ? "launcherUpdate.confirmMessage" : "launcherUpdate.externalMessage"), release.Tag);
                if (!await LauncherDialogs.ConfirmAsync(LocalizationManager.Get("launcherUpdate.available"), message,
                        LauncherDialogLevel.Information, LocalizationManager.Get(canInstall ? "launcherUpdate.install" : "launcherUpdate.openRelease")))
                {
                    Logger.Information(LauncherUpdatesLog, $"玩家取消更新: {release.Tag}.");
                    return;
                }
            }

            token.ThrowIfCancellationRequested();
            if (!canInstall)
            {
                using var browser = Process.Start(new ProcessStartInfo($"{GitHubLauncherReleases.ReleasesPage}/tag/{release.Tag}") { UseShellExecute = true });
                return;
            }

            installRequested = true;
            LauncherToasts.Information(string.Format(LocalizationManager.Get("launcherUpdate.downloading"), release.Tag));
            Logger.Information(LauncherUpdatesLog, $"开始下载启动器更新: {release.Tag}, {LauncherUpdateInstaller.Distribution}.");
            using var prepared = await LauncherUpdateInstaller.PrepareAsync(source, release, token);
            Logger.Information(LauncherUpdatesLog, $"启动器更新下载和 SHA-256 校验完成: {release.Tag}.");
            if (Tasks.Tasks.Any(task => task.IsActive))
            {
                LauncherToasts.Information(LocalizationManager.Get("launcherUpdate.waitingForTasks"));
                while (Tasks.Tasks.Any(task => task.IsActive))
                    await Task.Delay(1000, token);
            }

            token.ThrowIfCancellationRequested();
            if ((!manual && !requiresConfirmation && Settings.LauncherUpdates != LauncherUpdateMode.Automatic)
                || (release.IsPreview && !Settings.ReceiveLauncherPreviews))
            {
                Logger.Information(LauncherUpdatesLog, "更新设置已变更, 取消本次替换.");
                return;
            }

            prepared.StartWorker();
            Logger.Information(LauncherUpdatesLog, $"准备退出并替换启动器: {release.Tag}.");
            Current.Shutdown();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            /* 启动器正在退出. */
        }
        catch (Exception error) when (LauncherUpdateInstaller.IsUpdateFailure(error) || error is HttpRequestException or JsonException or OperationCanceledException or FormatException or AggregateException)
        {
            _logger?.Error(LauncherUpdatesLog, installRequested ? "启动器更新失败." : "检查启动器更新失败.", error);
            if (!token.IsCancellationRequested && (manual || installRequested))
                LauncherToasts.Error(LocalizationManager.Get(installRequested ? "launcherUpdate.installFailed" : "launcherUpdate.checkFailed"));
        }
        finally
        {
            _checkingLauncherUpdate = false;
        }
    }

    internal static void StartLauncherUpdates(string[] args)
    {
        try
        {
            if (LauncherUpdateInstaller.TakeResult(args) is { } result)
            {
                if (result.Success)
                {
                    Logger.Information(LauncherUpdatesLog, $"启动器更新成功: {LauncherVersion}.");
                    LauncherToasts.Success(string.Format(LocalizationManager.Get("launcherUpdate.installed"), LauncherVersion));
                }
                else
                {
                    Logger.Error(LauncherUpdatesLog, $"启动器更新未完成: {result.Error}");
                    LauncherToasts.Error(LocalizationManager.Get("launcherUpdate.installFailed"));
                }

                return;
            }
        }
        catch (Exception error) when (LauncherUpdateInstaller.IsUpdateFailure(error))
        {
            Logger.Error(LauncherUpdatesLog, "无法读取上一次更新结果.", error);
            return;
        }

        _ = CheckLauncherUpdatesAsync(manual: false);
    }
}
