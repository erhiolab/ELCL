using System.Net.Http;

using ErhioLab.Craft.Launcher.Bedrock;
using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.Versions;

namespace ErhioLab.Craft.Launcher;

public partial class App
{
    private static readonly CancellationTokenSource GameCatalogLifetime = new();
    private static readonly HttpClient GameCatalogHttp = CreateGameCatalogHttpClient();
    private static readonly MinecraftVersionCatalogClient GameCatalogClient = new(GameCatalogHttp);
    private static readonly HashSet<(bool Preview, Version Version)> AnnouncedBedrockVersions = [];

    internal static LauncherGameVersionCatalog GameVersionCatalog { get; } = new(LauncherCache.Shared,
        GameCatalogClient.GetCatalogAsync, (message, error) =>
        {
            if (error is null) _logger?.Information("VersionCatalog", message);
            else _logger?.Error("VersionCatalog", message, error);
        }, GameCatalogLifetime.Token);

    internal static LauncherBedrockVersionCatalog BedrockVersions { get; } = new(LauncherCache.Shared,
        BedrockCatalog.ArchitectureName, BedrockCatalog.FetchAsync, (message, error) =>
        {
            if (error is null) _logger?.Information("Bedrock", message);
            else _logger?.Error("Bedrock", message, error);
        }, GameCatalogLifetime.Token);

    internal static MinecraftManifestSource GameCatalogPreference => Settings.VersionListSource == VersionListSource.MirrorFirst
        ? MinecraftManifestSource.Mirror
        : MinecraftManifestSource.Official;

    private static HttpClient CreateGameCatalogHttpClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd(LauncherHttpUserAgent.Value);
        return client;
    }

    private static async Task CheckGameVersionsOnStartupAsync()
    {
        try
        {
            await RefreshGameVersionsAsync(GameCatalogPreference, force: true, announce: true, GameCatalogLifetime.Token);
        }
        catch (OperationCanceledException) when (GameCatalogLifetime.IsCancellationRequested)
        {
        }
        catch (Exception)
        {
            /* 获取失败已由版本清单服务记录, 不打断启动. */
        }
    }

    private static async Task CheckBedrockVersionsOnStartupAsync()
    {
        var results = await Task.WhenAll(CheckAsync(BedrockPackageKind.Gdk), CheckAsync(BedrockPackageKind.Uwp));
        if (!GameCatalogLifetime.IsCancellationRequested) TryShowBedrockUpdateNotice(results);

        static async Task<BedrockCatalogCheck?> CheckAsync(BedrockPackageKind kind)
        {
            try { return await BedrockVersions.RefreshAsync(kind).ConfigureAwait(false); }
            catch (Exception)
            {
                /* 单个清单刷新失败不影响另一种安装包的检查结果. */
                return null;
            }
        }
    }

    internal static bool TryShowBedrockUpdateNotice(params BedrockCatalogCheck?[] results)
    {
        if (Current.MainWindow is not MainWindow { IsVisible: true } window
            || FormatBedrockUpdateNotice(results, Settings, AnnouncedBedrockVersions) is not { } details) return false;
        _ = ShowGameUpdateAsync(window, details);
        return true;
    }

    internal static async Task<GameVersionCheck> RefreshGameVersionsAsync(MinecraftManifestSource preferred,
        bool force, bool announce, CancellationToken token)
    {
        var result = await GameVersionCatalog.RefreshAsync(preferred, force).WaitAsync(token);
        token.ThrowIfCancellationRequested();
        if (announce && Current.MainWindow is MainWindow { IsVisible: true } window
                     && FormatGameUpdateNotice(result, Settings) is { } details && result.TryClaimNotice())
            _ = ShowGameUpdateAsync(window, details);
        return result;
    }

    internal static string? FormatGameUpdateNotice(GameVersionCheck result, LauncherSettings settings)
    {
        List<string> lines = [];
        if (settings.NotifyGameReleases && result.Release is { } release)
            lines.Add(string.Format(LocalizationManager.Get("gameUpdate.release"), release));
        if (settings.NotifyGamePreviews && result.Preview is { } preview)
            lines.Add(string.Format(LocalizationManager.Get("gameUpdate.preview"), preview));
        return lines.Count > 0 ? string.Join(Environment.NewLine, lines) : null;
    }

    // 只由界面线程汇总. GDK/UWP 同时发现同一版本或手动刷新复用后台请求时不重复提醒.
    internal static string? FormatBedrockUpdateNotice(IReadOnlyList<BedrockCatalogCheck?> results, LauncherSettings settings,
        HashSet<(bool Preview, Version Version)> announced)
    {
        List<string> lines = [];
        if (settings.NotifyBedrockReleases && results.Max(result => result?.Release) is { } release && announced.Add((false, release)))
            lines.Add(string.Format(LocalizationManager.Get("gameUpdate.bedrockRelease"), release));
        if (settings.NotifyBedrockPreviews && results.Max(result => result?.Preview) is { } preview && announced.Add((true, preview)))
            lines.Add(string.Format(LocalizationManager.Get("gameUpdate.bedrockPreview"), preview));
        return lines.Count > 0 ? string.Join(Environment.NewLine, lines) : null;
    }

    private static async Task ShowGameUpdateAsync(MainWindow window, string details)
    {
        try
        {
            await window.ShowDialogAsync(LocalizationManager.Get("gameUpdate.title"), details,
                LauncherDialogLevel.Information, false, LocalizationManager.Get("dialog.gotIt"));
        }
        catch (Exception error)
        {
            _logger?.Error("VersionCatalog", "无法显示游戏更新提示.", error);
        }
    }
}
