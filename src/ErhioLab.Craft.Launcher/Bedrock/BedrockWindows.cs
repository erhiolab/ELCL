using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Xml;
using System.Xml.Linq;

using ErhioLab.Craft.Launcher.Icons;
using ErhioLab.Craft.Launcher.Localization;

namespace ErhioLab.Craft.Launcher.Bedrock;

internal sealed record BedrockInstalledPackage(string Name, string PackageVersion, string? ApplicationId, bool? IsGdk)
{
    public string? PackageFullName { get; init; }
    public string Channel => LocalizationManager.Get(Name == BedrockCatalog.PreviewName ? "bedrock.preview" : "bedrock.release");
    public string PackageKind => IsGdk switch { true => "GDK", false => "UWP", _ => LocalizationManager.Get("bedrock.unknownKind") };
    public Geometry Icon => Name == BedrockCatalog.PreviewName ? LauncherIcons.VersionPreview : LauncherIcons.VersionRelease;
    public string Description => Channel + " · " + PackageKind;
    public bool CanLaunch => !string.IsNullOrWhiteSpace(ApplicationId);
    public bool CanUninstall => !string.IsNullOrWhiteSpace(PackageFullName);
}

internal enum BedrockUninstallResult
{
    Removed,
    NoLongerInstalled,
    GameRunning
}

internal static class BedrockWindows
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    internal static bool IsUninstalling { get; private set; }

    // 只扫描当前 Windows 用户下微软签名的两个基岩版包族, 不访问或重定向游戏数据.
    private const string ListScript = """
                                      $items = @(foreach ($name in @('Microsoft.MinecraftUWP', 'Microsoft.MinecraftWindowsBeta')) {
                                          foreach ($package in @(Get-AppxPackage -Name $name)) {
                                              if ($package.Name -ne $name -or $package.PublisherId -ne '8wekyb3d8bbwe' -or $package.IsFramework -or $package.IsResourcePackage) { continue }
                                              $appId = $null
                                              $gdk = $null
                                              try {
                                                  $manifest = Get-AppxPackageManifest -Package $package.PackageFullName
                                                  $apps = @($manifest.Package.Applications.Application | Where-Object { $_.Id })
                                                  $appId = ($apps | Where-Object { $_.Executable -like '*Minecraft.Windows.exe' } | Select-Object -First 1).Id
                                                  if (-not $appId) { $appId = ($apps | Where-Object { $_.Id -eq 'App' -or $_.Executable -like '*GameLaunchHelper.exe' } | Select-Object -First 1).Id }
                                                  if (($apps | Where-Object { $_.Executable -like '*GameLaunchHelper.exe' }) -or ($package.InstallLocation -and
                                                      (Test-Path -LiteralPath (Join-Path $package.InstallLocation 'MicrosoftGame.Config') -PathType Leaf))) { $gdk = $true }
                                                  elseif ($apps | Where-Object { $_.Id -eq $appId -and $_.EntryPoint -and $_.EntryPoint -ne 'Windows.FullTrustApplication' }) { $gdk = $false }
                                              } catch { }
                                              if (-not $appId) {
                                                  $startApp = Get-StartApps | Where-Object { $_.AppId -like ($package.PackageFamilyName + '!*') } | Select-Object -First 1
                                                  if ($startApp) { $appId = ($startApp.AppId -split '!', 2)[1] }
                                              }
                                              [PSCustomObject]@{ Name = $name; PackageVersion = $package.Version.ToString(); ApplicationId = $appId; IsGdk = $gdk; PackageFullName = $package.PackageFullName }
                                          }
                                      })
                                      ConvertTo-Json -InputObject $items -Compress
                                      """;

    // 让 Windows 自己验证签名和部署. MSIXVC 交由 Gaming Services, 不解包、重签或修改注册信息.
    private const string GdkInstallScript = """
                                            Add-Type -AssemblyName System.Runtime.WindowsRuntime
                                            $manager = [Windows.Management.Deployment.PackageManager, Windows.Management.Deployment, ContentType=WindowsRuntime]::new()
                                            $result = [Windows.Management.Deployment.DeploymentResult, Windows.Management.Deployment, ContentType=WindowsRuntime]
                                            $progress = [Windows.Management.Deployment.DeploymentProgress, Windows.Management.Deployment, ContentType=WindowsRuntime]
                                            $options = [Windows.Management.Deployment.DeploymentOptions, Windows.Management.Deployment, ContentType=WindowsRuntime]::None
                                            $convert = [System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
                                                $_.Name -eq 'AsTask' -and $_.GetGenericArguments().Count -eq 2 -and $_.GetParameters().Count -eq 1 -and
                                                    $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperationWithProgress`2'
                                            } | Select-Object -First 1
                                            $operation = $manager.AddPackageAsync([Uri]::new($env:ELCL_BEDROCK_PACKAGE), $null, $options)
                                            $task = $convert.MakeGenericMethod($result, $progress).Invoke($null, @($operation))
                                            $deployment = $task.GetAwaiter().GetResult()
                                            if ($deployment.ExtendedErrorCode) { throw $deployment.ExtendedErrorCode }
                                            """;

    // 在当前用户下再次核对包名、完整标识和发布者. 不接触其他安装或游戏数据目录.
    private const string UninstallScript = """
                                           $name = $env:ELCL_BEDROCK_NAME
                                           $fullName = $env:ELCL_BEDROCK_FULL_NAME
                                           if ($name -notin @('Microsoft.MinecraftUWP', 'Microsoft.MinecraftWindowsBeta') -or -not $fullName) {
                                               throw 'Invalid Minecraft package identity.'
                                           }
                                           function Find-TargetPackage {
                                               Get-AppxPackage -Name $name | Where-Object {
                                                   $_.Name -eq $name -and $_.PublisherId -eq '8wekyb3d8bbwe' -and
                                                   $_.PackageFullName -eq $fullName -and -not $_.IsFramework -and -not $_.IsResourcePackage
                                               }
                                           }
                                           $target = Find-TargetPackage | Select-Object -First 1
                                           if (-not $target) { 'missing'; return }
                                           if (Get-Process -Name 'Minecraft.Windows' -ErrorAction SilentlyContinue) { 'running'; return }
                                           Remove-AppxPackage -Package $target.PackageFullName
                                           if (Find-TargetPackage) { throw 'Minecraft package is still installed.' }
                                           'removed'
                                           """;

    internal static async Task<IReadOnlyList<BedrockInstalledPackage>> ListAsync(CancellationToken token)
    {
        string output = await InvokeAsync(ListScript, "readFailed", token).ConfigureAwait(false);
        return JsonSerializer.Deserialize<BedrockInstalledPackage[]>(output, Json) ?? [];
    }

    internal static async Task CheckGamingServicesAsync(CancellationToken token)
    {
        string installed = await InvokeAsync("[bool](Get-AppxPackage -Name Microsoft.GamingServices | Where-Object PublisherId -eq '8wekyb3d8bbwe')", "readFailed", token)
            .ConfigureAwait(false);
        if (!bool.TryParse(installed, out bool ready) || !ready) throw new InvalidOperationException(LocalizationManager.Get("bedrock.missingGamingServices"));
    }

    internal static async Task InstallAsync(string path, BedrockPackageKind kind)
    {
        string script = kind == BedrockPackageKind.Gdk ? GdkInstallScript : "Add-AppxPackage -Path $env:ELCL_BEDROCK_PACKAGE";
        await InvokeAsync(script, "installFailed", CancellationToken.None,
            command => command.Environment["ELCL_BEDROCK_PACKAGE"] = Path.GetFullPath(path)).ConfigureAwait(false);
    }

    internal static async Task<BedrockUninstallResult> UninstallAsync(BedrockInstalledPackage package)
    {
        if (IsUninstalling || BedrockInstall.Busy) throw new InvalidOperationException(LocalizationManager.Get("bedrock.packageOperationBusy"));
        if (package.Name is not (BedrockCatalog.ReleaseName or BedrockCatalog.PreviewName) ||
            string.IsNullOrWhiteSpace(package.PackageFullName) ||
            !Version.TryParse(package.PackageVersion, out var version) || version.Revision < 0 ||
            !package.PackageFullName.StartsWith($"{package.Name}_{version}_", StringComparison.OrdinalIgnoreCase) ||
            !package.PackageFullName.EndsWith("_" + BedrockCatalog.PublisherId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(LocalizationManager.Get("bedrock.selectionUnavailable"));

        IsUninstalling = true;
        try
        {
            // 系统开始部署变更后, 切页不应取消或终止卸载进程.
            string result = await InvokeAsync(UninstallScript, "uninstallFailed", CancellationToken.None, command =>
            {
                command.Environment["ELCL_BEDROCK_NAME"] = package.Name;
                command.Environment["ELCL_BEDROCK_FULL_NAME"] = package.PackageFullName;
            });
            return result switch
            {
                "removed" => BedrockUninstallResult.Removed,
                "missing" => BedrockUninstallResult.NoLongerInstalled,
                "running" => BedrockUninstallResult.GameRunning,
                _ => throw new IOException(LocalizationManager.Get("bedrock.uninstallFailed"))
            };
        }
        finally { IsUninstalling = false; }
    }

    internal static (string Identity, Version Version, bool Bundle) InspectUwp(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        bool bundle = archive.GetEntry("AppxMetadata/AppxBundleManifest.xml") is not null;
        var entry = archive.GetEntry(bundle ? "AppxMetadata/AppxBundleManifest.xml" : "AppxManifest.xml");
        if (entry is not { Length: > 0 and <= 2 * 1024 * 1024 } || archive.GetEntry("AppxSignature.p7x") is null)
            throw new InvalidDataException(LocalizationManager.Get("bedrock.badPackage"));
        using var reader = XmlReader.Create(entry.Open(), new XmlReaderSettings { CloseInput = true, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 2 * 1024 * 1024 });
        var manifest = XDocument.Load(reader);
        var identity = manifest.Root?.Elements().FirstOrDefault(item => item.Name.LocalName == "Identity");
        if (
            identity is null ||
            !string.Equals((string?)identity.Attribute("Name"), BedrockCatalog.ReleaseName, StringComparison.OrdinalIgnoreCase) ||
            !Version.TryParse((string?)identity.Attribute("Version"), out var version) ||
            !string.Equals((string?)identity.Attribute("Publisher"), "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US", StringComparison.OrdinalIgnoreCase)
        )
            throw new InvalidDataException(LocalizationManager.Get("bedrock.badPackage"));
        return (BedrockCatalog.ReleaseName, version, bundle);
    }

    internal static void Launch(BedrockInstalledPackage package)
    {
        string name = package.Name;
        var id = package.ApplicationId;
        if (name is not (BedrockCatalog.ReleaseName or BedrockCatalog.PreviewName) || string.IsNullOrWhiteSpace(id)
                                                                                   || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'))
            throw new InvalidOperationException(LocalizationManager.Get("bedrock.noActivationId"));
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = false };
        start.ArgumentList.Add($"shell:AppsFolder\\{name}_{BedrockCatalog.PublisherId}!{id}");
        using var process = Process.Start(start) ?? throw new IOException(LocalizationManager.Get("bedrock.launchFailed"));
    }

    private static async Task<string> InvokeAsync(string script, string failureKey, CancellationToken token, Action<ProcessStartInfo>? configure = null)
    {
        token.ThrowIfCancellationRequested();
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string system = Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess ? "Sysnative" : "System32";
        var command = new ProcessStartInfo(Path.Combine(windows, system, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (string argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand" }) command.ArgumentList.Add(argument);
        const string prefix = "[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false); $ErrorActionPreference = 'Stop'; $ProgressPreference = 'SilentlyContinue'; ";
        command.ArgumentList.Add(Convert.ToBase64String(Encoding.Unicode.GetBytes(prefix + script)));
        configure?.Invoke(command);
        using var process = Process.Start(command) ?? throw new IOException("无法打开 Windows 应用包管理.");
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited) process.Kill();
            }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception)
            {
            }

            throw;
        }

        string result = await output.ConfigureAwait(false);
        string errorText = (await errors.ConfigureAwait(false)).Trim();
        if (process.ExitCode != 0)
            throw new IOException(LocalizationManager.Get("bedrock." + failureKey), new IOException(errorText));
        return result.Trim();
    }
}
