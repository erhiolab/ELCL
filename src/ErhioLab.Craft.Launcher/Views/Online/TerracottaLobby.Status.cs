using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

using Microsoft.Win32;

using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Online;
using ErhioLab.Craft.Launcher.Settings;

namespace ErhioLab.Craft.Launcher.Views.Online;

public partial class TerracottaLobby
{
    private void Render()
    {
        bool coreReady = _session.Current is not null;
        bool waiting = _state is null || _state.State == "waiting";
        bool canEnter = !_busy && waiting;
        var invite = HostInvite();
        var address = GuestAddress();
        RenderStartupProgress();
        VersionText.Text = _meta is { } meta ? string.Format(CultureInfo.CurrentCulture, L("versionLine"), meta.Version, meta.EasyTierVersion, meta.Target) : "";
        VersionText.Visibility = _meta is null ? Visibility.Collapsed : Visibility.Visible;
        StartButton.IsEnabled = !_busy && !coreReady;
        StartButton.Visibility = coreReady ? Visibility.Collapsed : Visibility.Visible;
        WebButton.IsEnabled = LogButton.IsEnabled = StopButton.IsEnabled = !_busy && coreReady;
        WebButton.Visibility = LogButton.Visibility = StopButton.Visibility = coreReady ? Visibility.Visible : Visibility.Collapsed;
        PlayerBox.IsEnabled = RoomBox.IsEnabled = HostButton.IsEnabled = JoinButton.IsEnabled = canEnter;
        LeaveButton.IsEnabled = !_busy && coreReady && !waiting;
        LeaveButton.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
        SessionCard.Visibility = waiting ? Visibility.Collapsed : Visibility.Visible;
        CopyInviteButton.Visibility = invite is null ? Visibility.Collapsed : Visibility.Visible;
        CopyAddressButton.Visibility = QuickJoinButton.Visibility = address is null ? Visibility.Collapsed : Visibility.Visible;
        QuickJoinButton.IsEnabled = !_busy;

        if (_state is not { } state) return;
        string status = state.State switch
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
        var lines = new List<string> { status };
        if (state.State != "exception" && state.Room is { Length: > 0 } room)
            lines.Add(string.Format(CultureInfo.CurrentCulture, L("inviteLine"), room));
        if (address is not null)
            lines.Add(string.Format(CultureInfo.CurrentCulture, L("addressLine"), state.Address));
        if (state.State.StartsWith("guest-", StringComparison.Ordinal) && Difficulty() is { } difficulty)
            lines.Add(string.Format(CultureInfo.CurrentCulture, L("difficultyLine"), difficulty));
        RoomStatusText.Text = string.Join(Environment.NewLine, lines);
        PlayerList.ItemsSource = state.Profiles?.Where(profile => profile is not null).Select((profile, i) =>
        {
            string kind = profile.Kind switch { "HOST" => L("roleHost"), "LOCAL" => L("roleLocal"), _ => L("roleGuest") };
            if (i == state.ProfileIndex && profile.Kind == "HOST") kind += " · " + L("roleLocal");
            string name = string.IsNullOrWhiteSpace(profile.Name) ? L("anonymous") : profile.Name;
            return string.Format(CultureInfo.CurrentCulture, L("memberLine"), name, kind, profile.Vendor ?? "—");
        }).ToArray();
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

    private static void Copy(string? text)
    {
        if (text is null) return;
        try
        {
            Clipboard.SetText(text);
            LauncherToasts.Success(L("copied"));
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
