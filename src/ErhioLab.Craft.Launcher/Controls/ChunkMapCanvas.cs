using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using ErhioLab.Craft.Launcher.Core.Minecraft;

namespace ErhioLab.Craft.Launcher.Controls;

/// <summary>只绘制视野内的区域, 缩放不改变已经选中的区块.</summary>
public sealed class ChunkMapCanvas : FrameworkElement
{
    private const int TileSize = MinecraftChunkMapTile.Size;
    private const int CachedTiles = 48;
    private const double TerrainPreviewScale = 0.12;
    private const double ChunkDetailScale = 1.35;
    private readonly Dictionary<(int X, int Z), MinecraftChunkRegion> _regions = [];
    private readonly Dictionary<(int X, int Z), HashSet<MinecraftChunkPosition>> _selected = [];
    private readonly Dictionary<(int X, int Z), (BitmapSource Image, long Access)> _tiles = [];
    private long _access;
    private Point _center;
    private double _scale = 0.24;
    private Point _lastPointer;
    private Point? _hover;
    private (int X, int Z)? _pointerBlock;
    private MouseButton? _dragging;
    private bool _panning;
    private (int X, int Z)? _lastSelection;

    public ChunkMapCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        SizeChanged += (_, _) => NotifyViewport();
    }

    internal bool ShowsTerrain => _scale >= TerrainPreviewScale;
    internal bool SelectsChunks => _scale >= ChunkDetailScale;
    internal bool CanLoadTerrain => ShowsTerrain && !_panning;
    internal int SelectedCount { get; private set; }
    internal event Action? ViewportChanged;
    internal event Action? SelectionChanged;
    internal event Action<int, int>? PointerChanged;

    internal void SetRegions(IReadOnlyList<MinecraftChunkRegion> regions, bool recenter)
    {
        _regions.Clear();
        foreach (var region in regions)
            _regions.Add((region.X, region.Z), region);

        _tiles.Clear();
        ClearSelection();
        if (recenter)
        {
            var nearest = regions.MinBy(region => (long)region.X * region.X + (long)region.Z * region.Z);
            _center = nearest is null || (nearest.X == 0 && nearest.Z == 0)
                ? new Point(0, 0)
                : new Point((nearest.X + 0.5) * TileSize, (nearest.Z + 0.5) * TileSize);
            _scale = 0.24;
        }

        NotifyViewport();
    }

    internal void CenterAt(int x, int z)
    {
        _center = new Point(x, z);
        NotifyViewport();
    }

    internal MinecraftChunkPosition[] GetSelection() => _selected.Values.SelectMany(chunks => chunks).ToArray();

    internal void ClearSelection()
    {
        _selected.Clear();
        SelectedCount = 0;
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    internal void ResetTiles()
    {
        _tiles.Clear();
        NotifyViewport();
    }

    internal bool HasTile(int x, int z) => _tiles.ContainsKey((x, z));

    internal IEnumerable<MinecraftChunkRegion> UnrenderedVisibleRegions() => CanLoadTerrain
        ? VisibleRegions()
            .OrderBy(region => Math.Abs((region.X + 0.5) * TileSize - _center.X) + Math.Abs((region.Z + 0.5) * TileSize - _center.Y))
            .Take(CachedTiles)
            .Where(region => !HasTile(region.X, region.Z))
        : [];

    internal void SetTile(int x, int z, MinecraftChunkMapTile tile)
    {
        if (_tiles.Count >= CachedTiles && !_tiles.ContainsKey((x, z))) _tiles.Remove(_tiles.MinBy(entry => entry.Value.Access).Key);
        var image = BitmapSource.Create(TileSize, TileSize, 96, 96, PixelFormats.Bgra32, null, tile.Argb, TileSize * 4);
        image.Freeze();
        _tiles[(x, z)] = (image, ++_access);
        InvalidateVisual();
    }

    internal IEnumerable<MinecraftChunkRegion> VisibleRegions()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) yield break;
        var topLeft = ToWorld(new Point());
        var bottomRight = ToWorld(new Point(ActualWidth, ActualHeight));
        int left = GridIndex(topLeft.X, TileSize), right = GridIndex(bottomRight.X, TileSize);
        int top = GridIndex(topLeft.Y, TileSize), bottom = GridIndex(bottomRight.Y, TileSize);
        if ((right - (long)left + 1) * (bottom - (long)top + 1) > _regions.Count)
        {
            foreach (var region in _regions.Values)
                if (region.X >= left && region.X <= right && region.Z >= top && region.Z <= bottom)
                    yield return region;
            yield break;
        }

        for (int z = top; z <= bottom; z++)
        for (int x = left; x <= right; x++)
            if (_regions.TryGetValue((x, z), out var region))
                yield return region;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var surface = new Rect(RenderSize);
        drawingContext.DrawRectangle(Theme("InkRaisedBrush"), null, surface);
        var occupied = Theme("ControlSurfaceBrush");
        var line = new Pen(Theme("LineBrush"), 1);
        var accent = Theme("AccentBrush");
        var outline = new Pen(accent, 1);
        var selectedFill = new SolidColorBrush(accent.Color) { Opacity = 0.35 };
        var partialFill = new SolidColorBrush(accent.Color) { Opacity = 0.18 };
        bool showTerrain = ShowsTerrain;
        bool chunkDetail = SelectsChunks;

        foreach (var region in VisibleRegions())
        {
            var key = (region.X, region.Z);
            Rect bounds = ScreenCell(region.X, region.Z, TileSize);
            bool hasTerrain = false;
            if (showTerrain && _tiles.TryGetValue(key, out var tile))
            {
                hasTerrain = true;
                _tiles[key] = (tile.Image, ++_access);
                drawingContext.DrawImage(tile.Image, bounds);
            }

            if (chunkDetail)
            {
                _selected.TryGetValue(key, out var selectedChunks);
                foreach (var chunk in region.Chunks)
                {
                    Rect cell = ScreenCell(chunk.X, chunk.Z, 16);
                    if (!cell.IntersectsWith(surface)) continue;
                    bool selected = selectedChunks?.Contains(chunk) == true;
                    drawingContext.DrawRectangle(selected ? selectedFill : hasTerrain ? null : occupied, selected ? outline : line, cell);
                }
            }
            else
            {
                drawingContext.DrawRectangle(hasTerrain ? null : occupied, bounds.Width >= 4 ? line : null, bounds);
                if (_selected.TryGetValue(key, out var selected))
                    drawingContext.DrawRectangle(selected.Count == region.Chunks.Count ? selectedFill : partialFill, outline, bounds);
            }
        }

        if (_hover is { } pointer)
        {
            int size = SelectsChunks ? 16 : TileSize;
            var world = ToWorld(pointer);
            int x = GridIndex(world.X, size), z = GridIndex(world.Y, size);
            if (SelectsChunks ? IsGenerated(x, z) : _regions.ContainsKey((x, z)))
                drawingContext.DrawRectangle(null, outline, ScreenCell(x, z, size));
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var point = e.GetPosition(this);
        var before = ToWorld(point);
        _scale = Math.Clamp(_scale * Math.Pow(1.35, e.Delta / 120.0), 0.004, 6);
        var after = ToWorld(point);
        _center += before - after;
        ClampCenter();
        e.Handled = true;
        NotifyViewport();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        if (_dragging is not null || e.ChangedButton is not (MouseButton.Left or MouseButton.Right or MouseButton.Middle)) return;
        Focus();
        if (!CaptureMouse()) return;
        _dragging = e.ChangedButton;
        _panning = e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space));
        _lastPointer = e.GetPosition(this);
        _lastSelection = null;
        if (_panning)
        {
            Cursor = Cursors.ScrollAll;
            NotifyViewport();
        }
        else SelectAt(_lastPointer, e.ChangedButton == MouseButton.Left);

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Point point = e.GetPosition(this);
        int size = SelectsChunks ? 16 : TileSize;
        var previousCell = _hover is { } previous ? CellAt(previous, size) : ((int X, int Z)?)null;
        _hover = point;
        if (_dragging is { } button)
        {
            if (_panning)
            {
                _center -= (point - _lastPointer) / _scale;
                ClampCenter();
                // 拖动时复用已加载的地形, 松手后再请求新进入视野的区域.
                InvalidateVisual();
            }
            else SelectAt(point, button == MouseButton.Left);
        }

        _lastPointer = point;
        var block = CellAt(point, 1);
        if (_pointerBlock != block)
        {
            _pointerBlock = block;
            PointerChanged?.Invoke(block.X, block.Z);
        }

        if (previousCell != CellAt(point, size)) InvalidateVisual();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        if (_dragging != e.ChangedButton) return;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        bool wasPanning = _panning;
        _dragging = null;
        _panning = false;
        _lastSelection = null;
        Cursor = null;
        if (wasPanning) NotifyViewport();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _hover = null;
        InvalidateVisual();
    }

    private void SelectAt(Point pointer, bool select)
    {
        int size = SelectsChunks ? 16 : TileSize;
        var cell = CellAt(pointer, size);
        if (_lastSelection == cell) return;
        _lastSelection = cell;
        var key = SelectsChunks ? (cell.X >> 5, cell.Z >> 5) : cell;
        if (!_regions.TryGetValue(key, out var region)) return;
        _selected.TryGetValue(key, out var selection);
        if (!SelectsChunks)
        {
            SelectedCount -= selection?.Count ?? 0;
            if (select)
            {
                _selected[key] = new HashSet<MinecraftChunkPosition>(region.Chunks);
                SelectedCount += region.Chunks.Count;
            }
            else _selected.Remove(key);
        }
        else
        {
            var chunk = new MinecraftChunkPosition(cell.X, cell.Z);
            if (!region.Chunks.Contains(chunk)) return;
            if (select)
            {
                if (selection is null) _selected[key] = selection = [];
                if (!selection.Add(chunk)) return;
                SelectedCount++;
            }
            else
            {
                if (selection?.Remove(chunk) != true) return;
                SelectedCount--;
                if (selection.Count == 0) _selected.Remove(key);
            }
        }

        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    private Rect ScreenCell(int x, int z, int size) => new(
        (x * (double)size - _center.X) * _scale + ActualWidth / 2,
        (z * (double)size - _center.Y) * _scale + ActualHeight / 2, size * _scale, size * _scale);

    private Point ToWorld(Point point) => new(_center.X + (point.X - ActualWidth / 2) / _scale, _center.Y + (point.Y - ActualHeight / 2) / _scale);

    private (int X, int Z) CellAt(Point point, int size)
    {
        var world = ToWorld(point);
        return (GridIndex(world.X, size), GridIndex(world.Y, size));
    }

    private bool IsGenerated(int x, int z) => _regions.TryGetValue((x >> 5, z >> 5), out var region) && region.Chunks.Contains(new(x, z));
    private static int GridIndex(double value, int size) => (int)Math.Clamp(Math.Floor(value / size), int.MinValue + 1d, int.MaxValue - 1d);
    private void ClampCenter() => _center = new Point(Math.Clamp(_center.X, int.MinValue, int.MaxValue), Math.Clamp(_center.Y, int.MinValue, int.MaxValue));

    private void NotifyViewport()
    {
        InvalidateVisual();
        ViewportChanged?.Invoke();
    }

    private SolidColorBrush Theme(string key) => (SolidColorBrush)FindResource(key);
}
