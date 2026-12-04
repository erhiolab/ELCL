using System.IO;

using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Core.Downloads;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Tasks;

namespace ErhioLab.Craft.Launcher.Bedrock;

internal static class BedrockInstall
{
    private static LauncherTask? _active;

    internal static bool Busy => _active is { IsActive: true };

    internal static LauncherTask Start(BedrockVersion version)
    {
        if (Busy || BedrockWindows.IsUninstalling) throw new InvalidOperationException(L("packageOperationBusy"));
        var options = LauncherDownloadPolicy.Capture();
        string work = LauncherCache.Shared.Workspace("bedrock-install");
        string file = Path.Combine(work, version.Kind == BedrockPackageKind.Uwp ? "Minecraft.appx" : "Minecraft.msixvc");
        string name = version.Preview ? BedrockCatalog.PreviewName : BedrockCatalog.ReleaseName;
        var expected = version.PackageVersion;
        IReadOnlyList<Uri> urls = version.Sources;

        Task Cleanup()
        {
            LauncherCache.Shared.RemoveWorkspace(work, (path, error) => App.Logger.Error("Bedrock", $"无法清理基岩版安装缓存: {path}.", error));
            return Task.CompletedTask;
        }

        var stages = new LauncherTaskStage[]
        {
            new(L("resolve"), async context =>
            {
                if (version.Kind == BedrockPackageKind.Gdk)
                {
                    await BedrockWindows.CheckGamingServicesAsync(context.CancellationToken);
                    await RejectDowngradeAsync(name, expected!, context.CancellationToken);
                }
                else urls = await BedrockCatalog.ResolveUwpAsync(version, options, context.CancellationToken);
            }),
            new(L("download"), context => context.DownloadAsync(
                new DownloadTaskRequest(Path.GetFileName(file), [new DownloadFileRequest(file, urls)]), options)),
            new(L("install"), async context =>
            {
                try
                {
                    var token = context.CancellationToken;
                    string package = file;
                    if (version.Kind == BedrockPackageKind.Uwp)
                    {
                        var info = await Task.Run(() => BedrockWindows.InspectUwp(file), token);
                        expected = info.Version;
                        if (info.Bundle)
                        {
                            package = Path.ChangeExtension(file, ".appxbundle");
                            File.Move(file, package);
                        }
                    }

                    await RejectDowngradeAsync(name, expected!, token);
                    token.ThrowIfCancellationRequested();
                    await BedrockWindows.InstallAsync(package, version.Kind);
                    var installed = await BedrockWindows.ListAsync(CancellationToken.None);
                    if (!installed.Any(item => item.Name == name && Version.TryParse(item.PackageVersion, out var actual) && actual == expected))
                        throw new InvalidDataException(L("versionMismatch"));
                }
                finally
                {
                    await Cleanup();
                }
            })
        };
        return _active = App.Tasks.Start(string.Format(L("task"), version.GameVersion, version.Kind == BedrockPackageKind.Uwp ? "UWP" : "GDK"),
            stages, cleanupOnFailure: Cleanup);
    }

    private static async Task RejectDowngradeAsync(string name, Version expected, CancellationToken token)
    {
        var installed = await BedrockWindows.ListAsync(token);
        if (installed.Any(item => item.Name == name && Version.TryParse(item.PackageVersion, out var actual) && actual > expected))
            throw new InvalidOperationException(L("downgrade"));
    }

    private static string L(string key) => LocalizationManager.Get("bedrock." + key);
}
