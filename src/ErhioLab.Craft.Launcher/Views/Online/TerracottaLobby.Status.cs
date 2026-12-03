using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

using Microsoft.Win32;

using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Online;
using ErhioLab.Craft.Launcher.Settings;

namespace ErhioLab.Craft.Launcher.Views.Online;

public partial class TerracottaLobby
{
    private RoomPlayer[] _players = [];

    private void Render()
    {
        bool coreReady = _session.Current is not null;
        bool waiting = _state is null || _state.State == "waiting";
        RenderStartupProgress();
        VersionText.Text = _meta is { } meta ? string.Format(CultureInfo.CurrentCulture, L("versionLine"), meta.Version, meta.EasyTierVersion, meta.Target) : "";
        VersionText.Visibility = _meta is null ? Visibility.Collapsed : Visibility.Visible;
        StartButton.IsEnabled = !_busy && !coreReady;
        StartButton.Visibility = coreReady ? Visibility.Collapsed : Visibility.Visible;
        WebButton.IsEnabled = LogButton.IsEnabled = StopButton.IsEnabled = !_busy && coreReady;
        WebButton.Visibility = LogButton.Visibility = StopButton.Visibility = coreReady ? Visibility.Visible : Visibility.Collapsed;
        PlayerBox.IsEnabled = HostRoomBox.IsEnabled = JoinRoomBox.IsEnabled = HostButton.IsEnabled = CanEnterRoom;
        UpdateJoinButton();
        EntryCard.Visibility = waiting ? Visibility.Visible : Visibility.Collapsed;
        LeaveButton.IsEnabled = !_busy && coreReady && !waiting;
        SessionCard.Visibility = PlayersCard.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
        UpdatePlayers(waiting ? null : _state);

        if (waiting || _state is not { } state) return;
        var invite = HostInvite();
        var address = GuestAddress();
        InvitePanel.Visibility = invite is null ? Visibility.Collapsed : Visibility.Visible;
        InviteText.Text = invite ?? "";
        AddressPanel.Visibility = QuickJoinButton.Visibility = address is null ? Visibility.Collapsed : Visibility.Visible;
        AddressText.Text = address is null ? "" : state.Address ?? "";
        QuickJoinButton.IsEnabled = !_busy && coreReady;

        RoomStatusText.Text = state.State switch
        {
            "host-scanning" => L("hostScanning"),
            "host-starting" => L("hostStarting"),
            "host-ok" => L("hostReady"),
            "guest-connecting" => L("guestConnecting"),
            "guest-starting" => L("guestStarting"),
            "guest-ok" => L("guestReady"),
            "exception" => StateError(state),
            _ => L("waiting")
        };
        string? difficulty = state.State.StartsWith("guest-", StringComparison.Ordinal) ? Difficulty() : null;
        DifficultyText.Visibility = difficulty is null ? Visibility.Collapsed : Visibility.Visible;
        DifficultyText.Text = difficulty is null ? "" : string.Format(CultureInfo.CurrentCulture, L("difficultyLine"), difficulty);
    }

    private void UpdatePlayers(TerracottaState? state)
    {
        var players = new List<RoomPlayer>();
        if (state?.Profiles is { } profiles)
        {
            for (int index = 0; index < profiles.Length; index++)
            {
                if (profiles[index] is not { } profile) continue;
                string? name = string.IsNullOrWhiteSpace(profile.Name) ? null : profile.Name;
                bool isLocal = index == state.ProfileIndex || profile.Kind == "LOCAL";
                bool isHost = profile.Kind == "HOST";
                string display = name ?? L("anonymous");
                string label = string.Format(CultureInfo.CurrentCulture, L("copyPlayerLabel"), display);
                players.Add(new RoomPlayer(display, name, L(isHost ? "roleHost" : "roleGuest"), isLocal, label));
            }
        }

        PlayersCard.Header = string.Format(CultureInfo.CurrentCulture, L("playerList"), players.Count);
        NoPlayersText.Visibility = players.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // 人员未变化时保留原来的行和按钮焦点.
        if (_players.SequenceEqual(players)) return;
        _players = players.ToArray();
        PlayerList.ItemsSource = _players;
    }

    internal sealed record RoomPlayer(string DisplayName, string? Name, string Role, bool IsLocal, string CopyLabel)
    {
        public bool CanCopy => Name is not null;
        public Visibility LocalBadge => IsLocal ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderStartupProgress()
    {
        var progress = _startProgress;
        StatusText.Text = L(!_starting
            ? (_session.Current is null ? "notStarted" : "coreReady")
            : progress.Stage switch
            {
                TerracottaStartStage.Downloading => "coreDownloading",
                TerracottaStartStage.Verifying => "coreVerifying",
                TerracottaStartStage.Launching => "coreLaunching",
                _ => "corePreparing"
            });
        bool downloading = _starting && progress is { Stage: TerracottaStartStage.Downloading, Total: > 0 };
        CoreProgressBar.Visibility = _starting ? Visibility.Visible : Visibility.Collapsed;
        CoreProgressText.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        CoreProgressBar.IsIndeterminate = _starting && !downloading;
        CoreProgressBar.Value = downloading ? 100.0 * progress.Received / progress.Total : 0;
        if (!downloading) return;
        var unit = App.Settings.MemoryUnit;
        CoreProgressText.Text = string.Format(CultureInfo.CurrentCulture, L("coreDownloadedBytes"),
            DataSizeFormatter.Format(progress.Received, unit, minimumPower: 0),
            DataSizeFormatter.Format(progress.Total, unit, minimumPower: 0), CoreProgressBar.Value / 100);
    }

    private string? Difficulty() => _difficulty switch
    {
        "EASIEST" => L("difficultyEasiest"), "SIMPLE" => L("difficultySimple"), "MEDIUM" => L("difficultyMedium"),
        "TOUGH" => L("difficultyTough"), "UNKNOWN" => L("difficultyUnknown"), _ => null
    };

    private static string StateError(TerracottaState state) => state.ErrorType is >= 0 and <= 5 ? L($"error{state.ErrorType}") : L("unknownError");
    private string? HostInvite() => _state is { State: "host-ok", Room.Length: > 0 } ? _state.Room : null;

    private MinecraftServerAddress? GuestAddress() => _state is { State: "guest-ok" }
                                                      && MinecraftServerAddress.TryParse(_state.Address, out var address) && address.Host == "127.0.0.1"
        ? address
        : null;

    private void CopyInvite_Click(object sender, RoutedEventArgs e) => Copy(HostInvite());
    private void CopyAddress_Click(object sender, RoutedEventArgs e) => Copy(GuestAddress() is not null ? _state?.Address : null);
    private void CopyPlayer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: RoomPlayer player }) Copy(player.Name, "playerCopied");
    }

    private static void Copy(string? text, string success = "copied")
    {
        if (text is null) return;
        try
        {
            Clipboard.SetText(text);
            LauncherToasts.Success(L(success));
        }
        catch (ExternalException error)
        {
            App.Logger.Error("Terracotta", "无法复制联机信息.", error);
            LauncherToasts.Error(L("operationFailed"));
        }
    }

    private async void QuickJoin_Click(object sender, RoutedEventArgs e) => await RunAsync("启动游戏加入联机房间", async () =>
    {
        if (GuestAddress() is not { } address) return;
        var (directory, version) = await TerracottaGameServers.ResolveCurrentAsync();
        if (version is null || directory is null)
        {
            LauncherToasts.Error(L("noVersion"));
            return;
        }

        await App.GameLauncher.StartServerAsync(directory, version, address);
    });

    private async void Web_Click(object sender, RoutedEventArgs e) => await RunAsync("打开本地联机控制台", () =>
    {
        if (_session.Current is not { } api) return Task.CompletedTask;
        using var process = Process.Start(new ProcessStartInfo(api.WebAddress.AbsoluteUri) { UseShellExecute = true });
        return Task.CompletedTask;
    });

    private async void Log_Click(object sender, RoutedEventArgs e)
    {
        if (_session.Current is not { } api) return;
        var dialog = new SaveFileDialog { FileName = "terracotta.log", DefaultExt = ".log", Filter = L("logFilter") };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        await RunAsync("导出联机日志", async () =>
        {
            var log = await api.LogsAsync(default);
            await File.WriteAllBytesAsync(dialog.FileName, log);
            LauncherToasts.Success(L("logSaved"));
        });
    }
}
