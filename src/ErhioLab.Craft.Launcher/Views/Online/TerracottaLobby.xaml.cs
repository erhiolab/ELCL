using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Online;

namespace ErhioLab.Craft.Launcher.Views.Online;

public partial class TerracottaLobby
{
    private readonly TerracottaSession _session = TerracottaSession.Shared;
    private readonly DispatcherTimer _poll;
    private TerracottaApi? _activeApi;
    private TerracottaState? _state;
    private TerracottaMetadata? _meta;
    private string? _difficulty;
    private bool _busy;
    private bool _polling;
    private bool _starting;
    private TerracottaStartProgress _startProgress;
    private int _startupGeneration;
    private int _pollErrors;

    public TerracottaLobby()
    {
        InitializeComponent();
        _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _poll.Tick += async (_, _) => await PollAsync();
        LocalizationManager.Changed += (_, _) =>
        {
            if (IsLoaded) Render();
        };
        Render();
    }

    private static string L(string key) => LocalizationManager.Get("online." + key);

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        Render();
        _poll.Start();
        await PollAsync();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e) => _poll.Stop();

    private async Task PollAsync()
    {
        if (_polling || _busy || !IsLoaded || _session.Current is not { } api) return;
        _polling = true;
        try
        {
            if (!ReferenceEquals(api, _activeApi))
            {
                ResetView();
                _activeApi = api;
            }

            bool metadataLoaded = _meta is null;
            _meta ??= await api.MetadataAsync(default);
            var state = await api.StateAsync(default);
            if (!ReferenceEquals(api, _session.Current)) return;
            _pollErrors = 0;
            if (_state is not null && state.Index <= _state.Index)
            {
                if (metadataLoaded) Render();
                return;
            }

            if (state.State != _state?.State)
            {
                App.Logger.Information("Terracotta", $"联机房间状态: {state.State}.");
                if (state.State == "host-ok") LauncherToasts.Success(L("hostReady"));
                if (state.State == "guest-ok") LauncherToasts.Success(L("guestReady"));
                if (state.State == "exception") LauncherToasts.Error(StateError(state));
            }

            if (state.State is "waiting" or "host-scanning") _difficulty = null;
            _difficulty = state.Difficulty ?? _difficulty;
            _state = state;
            Render();
        }
        catch (Exception error) when (error is HttpRequestException or IOException or JsonException or OperationCanceledException)
        {
            if (!ReferenceEquals(api, _session.Current) || ++_pollErrors < 5) return;
            App.Logger.Error("Terracotta", "无法继续获取联机核心状态.", error);
            _session.Forget(api);
            ResetView();
            Render();
            LauncherToasts.Error(L("connectionLost"));
        }
        finally
        {
            _polling = false;
        }
    }

    private async Task RunAsync(string logAction, Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        Render();
        App.Logger.Information("Terracotta", $"开始操作: {logAction}.");
        try
        {
            await action();
            App.Logger.Information("Terracotta", $"完成操作: {logAction}.");
        }
        catch (Exception error) when (error is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or OperationCanceledException or TimeoutException or AggregateException or InvalidOperationException or NotSupportedException or ExternalException)
        {
            App.Logger.Error("Terracotta", $"操作失败: {logAction}.", error);
            LauncherToasts.Error(error is HttpRequestException { StatusCode: HttpStatusCode.BadRequest } ? L("invalidRoom") : L("operationFailed"));
        }
        finally
        {
            _busy = false;
            Render();
            await PollAsync();
        }
    }

    private async Task<TerracottaApi> EnsureCoreAsync()
    {
        if (_session.Current is { } current) return current;
        _starting = true;
        _startProgress = default;
        int generation = ++_startupGeneration;
        Render();
        LauncherToasts.Information(L("starting"));
        try
        {
            var progress = new StartupProgressReporter(Dispatcher, value =>
            {
                if (!_starting || generation != _startupGeneration || value.Stage < _startProgress.Stage
                    || (value.Stage == _startProgress.Stage && value.Received < _startProgress.Received)) return;
                _startProgress = value;
                RenderStartupProgress();
            });
            var api = await _session.StartAsync(progress);
            LauncherToasts.Success(L("coreReady"));
            return api;
        }
        finally
        {
            _starting = false;
        }
    }

    private sealed class StartupProgressReporter(Dispatcher dispatcher, Action<TerracottaStartProgress> update) : IProgress<TerracottaStartProgress>
    {
        public void Report(TerracottaStartProgress value) => _ = dispatcher.InvokeAsync(() => update(value), DispatcherPriority.DataBind);
    }

    private void ResetView() => (_activeApi, _state, _meta, _difficulty, _pollErrors) = (null, null, null, null, 0);

    private async void Start_Click(object sender, RoutedEventArgs e) => await RunAsync("启动联机核心", async () => { await EnsureCoreAsync(); });
    private async void Host_Click(object sender, RoutedEventArgs e) => await RoomActionAsync(host: true);
    private async void Join_Click(object sender, RoutedEventArgs e) => await RoomActionAsync(host: false);

    private void JoinRoomBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (JoinButton is not null) UpdateJoinButton();
    }

    private async void JoinRoomBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !JoinButton.IsEnabled) return;
        e.Handled = true;
        await RoomActionAsync(host: false);
    }

    private bool CanEnterRoom => !_busy && (_state is null || _state.State == "waiting");

    private void UpdateJoinButton() => JoinButton.IsEnabled = CanEnterRoom && !string.IsNullOrWhiteSpace(JoinRoomBox.Text);

    private Task RoomActionAsync(bool host)
    {
        if (!CanEnterRoom) return Task.CompletedTask;

        var codeBox = host ? HostRoomBox : JoinRoomBox;
        string room = codeBox.Text.Trim();
        if ((!host && room.Length == 0) || room.Any(char.IsControl))
        {
            LauncherToasts.Error(L("invalidRoom"));
            codeBox.Focus();
            return Task.CompletedTask;
        }

        string? player = PlayerBox.Text.Trim() is { Length: > 0 } name ? name : App.Accounts.SelectedAccount?.UserName;
        return RunAsync(host ? "创建房间" : "加入房间", async () =>
        {
            var api = await EnsureCoreAsync();
            if ((await api.StateAsync(default)).State != "waiting")
            {
                LauncherToasts.Error(L("leaveFirst"));
                return;
            }

            string[] nodes = await TerracottaNodes.LoadAsync();
            LauncherToasts.Information(L(host ? "sendingHost" : "sendingJoin"));
            if (host) await api.HostAsync(room, player, nodes, default);
            else await api.JoinAsync(room, player, nodes, default);
        });
    }

    private async void Leave_Click(object sender, RoutedEventArgs e) => await RunAsync("离开房间", async () =>
    {
        if (_session.Current is not { } api) return;
        await api.ResetAsync(default);
        LauncherToasts.Success(L("leftRoom"));
    });

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !await LauncherDialogs.ConfirmAsync(L("stopCore"), L("stopConfirm"))) return;
        await RunAsync("关闭联机核心", async () =>
        {
            await _session.StopAsync();
            ResetView();
            LauncherToasts.Success(L("stopped"));
        });
    }
}
