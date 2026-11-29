using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Dialogs;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Navigation;
using ErhioLab.Craft.Launcher.Notifications;

namespace ErhioLab.Craft.Launcher.Views.Launch;

public partial class WorldChunkEditorPage : IBackNavigation
{
    private readonly string _saves;
    private readonly string _world;
    private readonly Func<MinecraftWorldDimension, MinecraftChunkPosition[], Task<bool>> _remove;
    private readonly DispatcherTimer _viewportTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(110) };
    private CancellationTokenSource? _scan;
    private CancellationTokenSource? _preview;
    private MainWindow? _backgroundOwner;
    private Task _tileWork = Task.CompletedTask;
    private bool _ready;
    private bool _applying;
    private bool _scanning;
    private int? _ceiling;
    private (int X, int Z)? _pointer;

    internal event Action? BackRequested;

    internal WorldChunkEditorPage(string saves, LocalMinecraftWorld world, Func<MinecraftWorldDimension, MinecraftChunkPosition[], Task<bool>> remove)
    {
        _saves = saves;
        _world = Path.GetFileName(world.DirectoryPath);
        _remove = remove;
        InitializeComponent();
        WorldTitle.Text = world.Name;
        WorldTitle.ToolTip = world.Name;
        DimensionBox.SelectedIndex = 0;
        Map.SelectionChanged += RefreshSelection;
        Map.ViewportChanged += QueuePreview;
        Map.PointerChanged += (x, z) =>
        {
            _pointer = (x, z);
            RefreshPointer();
        };
        _viewportTimer.Tick += (_, _) => StartPreview();
        Loaded += (_, _) =>
        {
            _backgroundOwner = Window.GetWindow(this) as MainWindow;
            _backgroundOwner?.SetBackgroundPlaybackPaused(this, true);
            _ = ScanAsync(recenter: true);
        };
        Unloaded += (_, _) =>
        {
            _scan?.Cancel();
            StopPreview();
            _backgroundOwner?.SetBackgroundPlaybackPaused(this, false);
            _backgroundOwner = null;
        };
        _ready = true;
        RefreshSelection();
        RefreshPointer();
    }

    private MinecraftWorldDimension Dimension => (MinecraftWorldDimension)DimensionBox.SelectedIndex;

    internal Task RefreshAsync() => _applying ? Task.CompletedTask : ScanAsync(recenter: false);

    private async Task ScanAsync(bool recenter)
    {
        StopPreview();
        _scan?.Cancel();
        using var request = new CancellationTokenSource();
        _scan = request;
        var dimension = Dimension;
        _scanning = true;
        PointerText.ToolTip = null;
        Map.SetRegions([], recenter);
        ShowNotice(L("loading"));
        App.Logger.Information("Worlds", $"开始读取世界区块: {_world}, 维度={dimension}.");
        try
        {
            var regions = await LocalMinecraftWorldManager.ScanChunksAsync(_saves, _world, dimension, request.Token);
            request.Token.ThrowIfCancellationRequested();
            Map.SetRegions(regions, recenter);
            ShowNotice(regions.Count == 0 ? L("empty") : null);
            App.Logger.Information("Worlds", $"世界区块已读取: {_world}, 维度={dimension}, 区域={regions.Count}.");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            /* 已切换维度或离开页面. */
        }
        catch (Exception error) when (IsReadError(error))
        {
            if (request.IsCancellationRequested) return;
            ShowNotice(L("readFailed"));
            LauncherToasts.Error(L("readFailed"));
            App.Logger.Error("Worlds", $"无法读取世界区块: {_world}, 维度={dimension}.", error);
        }
        finally
        {
            if (ReferenceEquals(_scan, request))
            {
                _scan = null;
                _scanning = false;
                QueuePreview();
            }
        }
    }

    private void QueuePreview()
    {
        if (!_ready || !IsLoaded || _applying || _scanning) return;
        StopPreview();
        if (Map.CanLoadTerrain) _viewportTimer.Start();
        RefreshPointer();
    }

    private void StopPreview()
    {
        _viewportTimer.Stop();
        _preview?.Cancel();
    }

    private void StartPreview()
    {
        _viewportTimer.Stop();
        if (!IsLoaded || _applying || _scanning || !Map.CanLoadTerrain) return;
        var request = new CancellationTokenSource();
        _preview = request;
        _tileWork = RenderVisibleAsync(_tileWork, request, Dimension, _ceiling);
    }

    private async Task RenderVisibleAsync(Task previous, CancellationTokenSource request, MinecraftWorldDimension dimension, int? ceiling)
    {
        try
        {
            await previous;
            request.Token.ThrowIfCancellationRequested();
            var regions = Map.UnrenderedVisibleRegions().ToArray();
            int unreadable = 0;
            foreach (var region in regions)
            {
                request.Token.ThrowIfCancellationRequested();
                try
                {
                    var tile = await LocalMinecraftWorldManager.RenderChunkRegionAsync(_saves, _world, dimension, region.X, region.Z, ceiling, request.Token);
                    request.Token.ThrowIfCancellationRequested();
                    Map.SetTile(region.X, region.Z, tile);
                    unreadable += tile.UnreadableChunks;
                }
                catch (Exception error) when (IsReadError(error))
                {
                    unreadable += region.Chunks.Count;
                    if (request.IsCancellationRequested) return;
                    App.Logger.Error("Worlds", $"无法渲染区域: {_world}, 维度={dimension}, 区域={region.X},{region.Z}.", error);
                }
            }

            if (unreadable > 0)
            {
                App.Logger.Warning("Worlds", $"部分区块未能渲染: {_world}, 维度={dimension}, 数量={unreadable}.");
                PointerText.ToolTip = L("partialPreview");
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            /* 已离开当前视野. */
        }
        finally
        {
            if (ReferenceEquals(_preview, request)) _preview = null;
            request.Dispose();
        }
    }

    private void Dimension_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || DimensionBox.SelectedIndex < 0) return;
        _ceiling = Dimension == MinecraftWorldDimension.Nether ? 120 : null;
        HeightBox.Text = _ceiling?.ToString(CultureInfo.CurrentCulture) ?? "";
        _pointer = null;
        _ = ScanAsync(recenter: true);
    }

    private void Height_Click(object sender, RoutedEventArgs e) => ApplyHeight();

    private void Height_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyHeight();
            e.Handled = true;
        }
    }

    private void ApplyHeight()
    {
        int? ceiling = null;
        if (!string.IsNullOrWhiteSpace(HeightBox.Text))
        {
            if (!int.TryParse(HeightBox.Text, out int value) || value is < -32768 or > 32768)
            {
                LauncherToasts.Error(L("badHeight"));
                return;
            }

            ceiling = value;
        }

        if (_ceiling == ceiling) return;
        _ceiling = ceiling;
        PointerText.ToolTip = null;
        StopPreview();
        Map.ResetTiles();
    }

    private void Locate_Click(object sender, RoutedEventArgs e) => Locate();

    private void Coordinates_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Locate();
            e.Handled = true;
        }
    }

    private void Locate()
    {
        if (int.TryParse(XBox.Text, out int x) && int.TryParse(ZBox.Text, out int z)) Map.CenterAt(x, z);
        else LauncherToasts.Error(L("badCoordinates"));
    }

    private void Clear_Click(object sender, RoutedEventArgs e) => Map.ClearSelection();
    private void Back_Click(object sender, RoutedEventArgs e) => BackNavigation.TryGoBack(this);
    bool IBackNavigation.TryGoBack() => BackNavigation.TryInvoke(BackRequested);

    private async void Remove_Click(object sender, RoutedEventArgs e)
    {
        var chunks = Map.GetSelection();
        if (chunks.Length == 0 || _applying) return;
        _applying = true;
        Map.IsHitTestVisible = DimensionBox.IsEnabled = false;
        RefreshSelection();
        try
        {
            var dimension = Dimension;
            string scope = string.Format(L("confirm"), chunks.Length, L(dimension.ToString().ToLowerInvariant()), chunks.Min(chunk => chunk.X),
                chunks.Min(chunk => chunk.Z), chunks.Max(chunk => chunk.X), chunks.Max(chunk => chunk.Z));
            if (!await LauncherDialogs.ConfirmAsync(L("removeTitle"), scope)) return;
            StopPreview();
            await _tileWork;
            if (await _remove(dimension, chunks) && IsLoaded) await ScanAsync(recenter: false);
        }
        finally
        {
            _applying = false;
            Map.IsHitTestVisible = DimensionBox.IsEnabled = true;
            RefreshSelection();
            QueuePreview();
        }
    }

    private void RefreshSelection()
    {
        SelectionText.Text = string.Format(L("selected"), Map.SelectedCount);
        RemoveButton.IsEnabled = ClearButton.IsEnabled = Map.SelectedCount > 0 && !_applying;
    }

    private void RefreshPointer()
    {
        string mode = L(Map.SelectsChunks ? "chunkMode" : Map.ShowsTerrain ? "regionMode" : "overviewMode");
        PointerText.Text = _pointer is { } point ? string.Format(L("pointer"), point.X, point.Z, mode) : mode;
    }

    private void ShowNotice(string? text)
    {
        MapNoticeText.Text = text ?? "";
        MapNotice.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool IsReadError(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException;
    private static string L(string key) => LocalizationManager.Get("chunks." + key);
}
