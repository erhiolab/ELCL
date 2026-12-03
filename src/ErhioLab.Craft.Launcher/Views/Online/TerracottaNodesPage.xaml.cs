using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;
using ErhioLab.Craft.Launcher.Online;

namespace ErhioLab.Craft.Launcher.Views.Online;

public partial class TerracottaNodesPage
{
    private string[] _nodes = [];
    private readonly TerracottaNodeRow[] _publicRows = TerracottaNodes.BuiltIn.Select(address => new TerracottaNodeRow(address)).ToArray();
    private TerracottaNodeRow[] _customRows = [];
    private CancellationTokenSource? _probe;
    private DateTimeOffset _lastCompleted;
    private bool _busy;
    private bool _ready;

    public TerracottaNodesPage()
    {
        InitializeComponent();
        BuiltinList.ItemsSource = _publicRows;
        UpdateButtons();
    }

    private static string L(string key) => LocalizationManager.Get("online." + key);

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _ready = false;
        bool changed = false;
        await RunAsync(async () =>
        {
            var values = await TerracottaNodes.LoadAsync();
            changed = !_nodes.SequenceEqual(values);
            if (changed) PopulateCustomRows(values);
            _ready = true;
        });
        if (changed || DateTimeOffset.UtcNow - _lastCompleted > TimeSpan.FromSeconds(30))
            await RefreshAsync();
    }

    private void Page_Unloaded(object sender, RoutedEventArgs e) => _probe?.Cancel();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(userInitiated: true);

    private async Task RefreshAsync(bool userInitiated = false)
    {
        if (!IsLoaded) return;
        _probe?.Cancel();
        using var request = new CancellationTokenSource();
        _probe = request;
        UpdateButtons();
        var token = request.Token;
        var rows = _publicRows.Concat(_customRows).ToArray();
        using var slots = new SemaphoreSlim(4);
        if (userInitiated) App.Logger.Information("Terracotta", $"开始检查联机节点, 数量={rows.Length}.");
        try
        {
            var checks = new Task[rows.Length];
            for (var index = 0; index < rows.Length; index++)
                checks[index] = ProbeRowAsync(rows[index], slots, token);
            await Task.WhenAll(checks);
            token.ThrowIfCancellationRequested();
            _lastCompleted = DateTimeOffset.UtcNow;
            if (userInitiated)
            {
                int reachable = rows.Count(row => row.Status == NodeReachability.Reachable);
                App.Logger.Information("Terracotta", $"联机节点检查完成, 节点可达={reachable}/{rows.Length}.");
                LauncherToasts.Information(string.Format(L("nodeRefreshDone"), reachable, rows.Length));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (ReferenceEquals(_probe, request))
                foreach (var row in rows.Where(row => row.Status == NodeReachability.Checking))
                    row.Update(default);
        }
        finally
        {
            if (ReferenceEquals(_probe, request)) _probe = null;
            UpdateButtons();
        }
    }

    private static async Task ProbeRowAsync(TerracottaNodeRow row, SemaphoreSlim slots, CancellationToken token)
    {
        row.Update(new NodeProbeResult(NodeReachability.Checking));
        await slots.WaitAsync(token);
        try
        {
            var result = await TerracottaNodeProbe.CheckAsync(row.Address, token);
            if (!token.IsCancellationRequested) row.Update(result);
        }
        finally
        {
            slots.Release();
        }
    }

    private void NodesList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        AddButton.IsEnabled = _ready && !_busy && _nodes.Length < TerracottaNodes.Limit;
        EditButton.IsEnabled = RemoveButton.IsEnabled = _ready && !_busy && NodesList.SelectedItem is TerracottaNodeRow;
        if (RefreshButton is not null) RefreshButton.IsEnabled = _probe is null;
    }

    private async void Add_Click(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (NodesList.SelectedItem is TerracottaNodeRow selected) await EditAsync(selected.Address);
    }

    private async Task EditAsync(string? previous)
    {
        if (_busy || !_ready || (previous is null && _nodes.Length >= TerracottaNodes.Limit)) return;
        await RunAsync(async () =>
        {
            string? address = await LauncherDialogs.InputAsync(L(previous is null ? "addNode" : "editNode"), L("nodePrompt"), previous ?? "", value =>
            {
                string trimmed = value.Trim();
                if (!TerracottaNodes.Valid(trimmed)) return L("invalidNode");
                if (TerracottaNodes.BuiltIn.Contains(trimmed, StringComparer.OrdinalIgnoreCase)
                    || _nodes.Any(item => item != previous && item.Equals(trimmed, StringComparison.OrdinalIgnoreCase))) return L("duplicateNode");
                return null;
            });
            if (address is null) return;
            string[] proposed = previous is null ? [.. _nodes, address] : _nodes.Select(node => node == previous ? address : node).ToArray();
            await SaveAsync(proposed, address);
        });
    }

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (NodesList.SelectedItem is not TerracottaNodeRow row) return;
        await RunAsync(() => SaveAsync(_nodes.Where(node => node != row.Address).ToArray(), null));
    }

    private async Task SaveAsync(string[] values, string? selection)
    {
        App.Logger.Information("Terracotta", "开始保存自定义联机节点.");
        await TerracottaNodes.SaveAsync(values);
        PopulateCustomRows(values);
        NodesList.SelectedItem = _customRows.FirstOrDefault(row => row.Address == selection);
        App.Logger.Information("Terracotta", $"已保存自定义联机节点, 数量={values.Length}.");
        LauncherToasts.Success(L("nodesSaved"));
        _ = RefreshAsync();
    }

    private void PopulateCustomRows(string[] values)
    {
        var existing = _customRows.ToDictionary(row => row.Address);
        _nodes = values;
        _customRows = values.Select(address => existing.GetValueOrDefault(address) ?? new TerracottaNodeRow(address)).ToArray();
        NodesList.ItemsSource = _customRows;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        UpdateButtons();
        try
        {
            await action();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            App.Logger.Error("Terracotta", "无法读取或保存自定义联机节点.", error);
            LauncherToasts.Error(L("nodesError"));
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }
}

internal sealed class TerracottaNodeRow(string address) : INotifyPropertyChanged
{
    public string Address { get; } = address;
    public string Protocol { get; } = new Uri(address).Scheme.ToUpperInvariant();
    public NodeReachability Status { get; private set; }
    public long? Milliseconds { get; private set; }
    public event PropertyChangedEventHandler? PropertyChanged;

    internal void Update(NodeProbeResult result)
    {
        (Status, Milliseconds) = (result.Status, result.Milliseconds);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Milliseconds)));
    }
}
