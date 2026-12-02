using System.IO;
using System.Windows;
using System.Windows.Controls;

using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Views.Launch;

namespace ErhioLab.Craft.Launcher.Views.Online;

internal sealed class TerracottaGameServers : ContentControl
{
    private readonly VersionServersPage _servers = new();
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap };
    private int _generation;

    internal TerracottaGameServers()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        SetResourceReference(BackgroundProperty, "PageSurfaceBrush");
        _message.SetResourceReference(MarginProperty, "FormPageContentMargin");
        _message.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        _message.SetResourceReference(TextBlock.TextProperty, "I18n.online.loadingServers");
        Content = _message;
        _servers.JoinRequested += JoinAsync;
        Loaded += (_, _) => _ = RefreshAsync();
        Unloaded += (_, _) => _generation++;
    }

    private string? _directory;
    private LocalMinecraftVersion? _version;

    private Task JoinAsync(MinecraftServerAddress address) => _directory is { } directory && _version is { } version
        ? App.GameLauncher.StartServerAsync(directory, version, address)
        : Task.CompletedTask;

    internal async Task RefreshAsync()
    {
        if (!IsLoaded) return;
        int request = ++_generation;
        try
        {
            var (directory, version) = await ResolveCurrentAsync();
            if (request != _generation || !IsLoaded) return;
            (_directory, _version) = (directory, version);
            if (version is null)
            {
                _message.SetResourceReference(TextBlock.TextProperty, "I18n.online.noVersion");
                Content = _message;
                return;
            }

            _servers.SetVersion(version);
            Content = _servers;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            App.Logger.Error("Terracotta", "无法读取当前游戏版本的服务器列表.", error);
            if (request != _generation || !IsLoaded) return;
            _message.SetResourceReference(TextBlock.TextProperty, "I18n.online.serversError");
            Content = _message;
        }
    }

    internal static async Task<(string? Directory, LocalMinecraftVersion? Version)> ResolveCurrentAsync()
    {
        var settings = App.Settings;
        if (settings.SelectedGameFolderPath is not { Length: > 0 } directory || settings.SelectedVersionPath is not { Length: > 0 } selected)
            return (null, null);
        var version = await Task.Run(() => LocalMinecraftVersionScanner.Scan(directory)
            .FirstOrDefault(item => item.IsValid && item.FolderPath.Equals(selected, StringComparison.OrdinalIgnoreCase)));
        return (directory, version);
    }
}
