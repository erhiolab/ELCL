using System.Buffers.Binary;
using System.Globalization;

namespace ErhioLab.Craft.Launcher.Core.Minecraft;

public enum MinecraftWorldDimension
{
    Overworld,
    Nether,
    End
}

public readonly record struct MinecraftChunkPosition(int X, int Z);

public sealed record MinecraftChunkRegion(int X, int Z, IReadOnlyList<MinecraftChunkPosition> Chunks);

public sealed record MinecraftChunkMapTile(int[] Argb, int UnreadableChunks)
{
    public const int Size = 512;
}

public sealed record MinecraftChunkRemoval(int RemovedChunks, MinecraftWorldBackup Backup);

public static partial class LocalMinecraftWorldManager
{
    private const int SectorSize = 4096;
    private const int RegionSlots = 1024;

    /// <summary>读取此前已经生成的区块位置, 不解压方块数据.</summary>
    public static Task<IReadOnlyList<MinecraftChunkRegion>> ScanChunksAsync(string savesDirectory, string worldDirectoryName,
        MinecraftWorldDimension dimension, CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<MinecraftChunkRegion>>(() =>
    {
        string root = DimensionPath(GetChunkWorld(savesDirectory, worldDirectoryName), dimension);
        List<MinecraftChunkRegion> regions = [];
        string terrain = ChunkDataPath(root, "region");
        if (!Directory.Exists(terrain)) return regions;

        foreach (string path in Directory.EnumerateFiles(terrain, "r.*.mca"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parts = Path.GetFileName(path).Split('.');
            if (parts.Length != 4 || !int.TryParse(parts[1], CultureInfo.InvariantCulture, out int x) ||
                !int.TryParse(parts[2], CultureInfo.InvariantCulture, out int z) || !ValidRegion(x, z) ||
                !string.Equals(Path.GetFileName(path), RegionFileName(x, z), StringComparison.Ordinal)) continue;
            using var file = OpenChunkRead(path);
            var header = ReadRegionHeader(file);
            List<MinecraftChunkPosition> chunks = [];
            for (int index = 0; index < RegionSlots; index++)
                if (RegionLocation(header, index) != 0)
                    chunks.Add(new(x * 32 + (index & 31), z * 32 + (index >> 5)));
            if (chunks.Count > 0) regions.Add(new(x, z, chunks.AsReadOnly()));
        }

        return regions;
    }, cancellationToken);

    /// <summary>读取一个区域的俯视图, 每个方块对应一个像素.</summary>
    public static Task<MinecraftChunkMapTile> RenderChunkRegionAsync(string savesDirectory, string worldDirectoryName,
        MinecraftWorldDimension dimension, int regionX, int regionZ, int? ceiling = null, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        if (!ValidRegion(regionX, regionZ)) throw new ArgumentOutOfRangeException(nameof(regionX));
        string directory = ChunkDataPath(DimensionPath(GetChunkWorld(savesDirectory, worldDirectoryName), dimension), "region");
        string path = Path.Combine(directory, RegionFileName(regionX, regionZ));
        int size = MinecraftChunkMapTile.Size;
        var pixels = new int[size * size];
        var heights = new int[pixels.Length];
        Array.Fill(heights, int.MinValue);
        if (!File.Exists(path)) return new MinecraftChunkMapTile(pixels, 0);
        using var file = OpenChunkRead(path);
        var header = ReadRegionHeader(file);
        int unreadable = 0;
        for (int index = 0; index < RegionSlots; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            uint location = RegionLocation(header, index);
            if (location == 0) continue;
            int x = index & 31, z = index >> 5;
            try
            {
                var nbt = ReadChunkPayload(file, location, ExternalChunkPath(directory, regionX, regionZ, index), cancellationToken);
                new MinecraftChunkSurface(nbt, cancellationToken).Paint(pixels, heights, x * 16, z * 16, ceiling);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                unreadable++;
                for (int row = z * 16; row < z * 16 + 16; row++)
                {
                    pixels.AsSpan(row * size + x * 16, 16).Fill(unchecked((int)0xff62465e));
                    heights.AsSpan(row * size + x * 16, 16).Fill(int.MinValue);
                }
            }
        }

        MinecraftChunkSurface.Shade(pixels, heights);
        return new MinecraftChunkMapTile(pixels, unreadable);
    }, cancellationToken);

    /// <summary>在完整备份成功后, 从一个维度移除所选区块及附属数据.</summary>
    public static Task<MinecraftChunkRemoval> RemoveChunksAsync(string savesDirectory, string backupsDirectory, string worldDirectoryName,
        MinecraftWorldDimension dimension, IReadOnlyCollection<MinecraftChunkPosition> chunks, CancellationToken cancellationToken = default)
    {
        var selection = chunks.Distinct().ToArray();
        if (selection.Length == 0) throw new ArgumentException("没有选择区块.", nameof(chunks));
        return Task.Run(async () =>
        {
            var (world, backups) = Resolve(savesDirectory, backupsDirectory, worldDirectoryName);
            if (!Directory.Exists(world) || !LooksLikeWorld(world)) throw new DirectoryNotFoundException("找不到对应的世界.");
            using var worldLock = CheckWorldStopped(world, reserve: true);
            string root = DimensionPath(world, dimension);
            string marker = WorkingPrefix + Guid.NewGuid().ToString("N");
            List<ChunkFileEdit> edits = [];
            List<ChunkFileEdit> applied = [];
            try
            {
                foreach (var group in selection.GroupBy(chunk => (X: chunk.X >> 5, Z: chunk.Z >> 5)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!ValidRegion(group.Key.X, group.Key.Z)) throw new InvalidDataException("区块坐标超出支持的范围.");
                    var indices = group.Select(chunk => (chunk.X & 31) + ((chunk.Z & 31) << 5)).ToHashSet();
                    foreach (string kind in new[] { "region", "entities", "poi" })
                    {
                        string path = Path.Combine(ChunkDataPath(root, kind), RegionFileName(group.Key.X, group.Key.Z));
                        StageRegion(path, group.Key.X, group.Key.Z, indices, kind == "region", edits, marker, cancellationToken);
                    }
                }

                var stagedFiles = edits.Select(edit => edit.Staged).OfType<string>().ToHashSet(
                    OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
                var backup = await BackupStoppedWorldAsync(world, backups, cancellationToken, stagedFiles).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                // 一旦开始替换, 完成本次操作或回滚, 避免取消把世界留在中间状态.
                foreach (var edit in edits)
                {
                    EnsureNoLinks(edit.Path);
                    EnsureNoLinks(edit.Original);
                    applied.Add(edit);
                    if (edit.Staged is { } replacement)
                    {
                        EnsureNoLinks(replacement);
                        File.Replace(replacement, edit.Path, edit.Original);
                    }
                    else File.Move(edit.Path, edit.Original);
                }

                foreach (var edit in applied) TryRemoveChunkStage(edit.Original);
                return new MinecraftChunkRemoval(selection.Length, backup);
            }
            catch (Exception error) when (applied.Count != 0)
            {
                List<Exception> failures = [error];
                for (int i = applied.Count - 1; i >= 0; i--)
                {
                    var edit = applied[i];
                    try
                    {
                        EnsureNoLinks(edit.Original);
                        EnsureNoLinks(edit.Path);
                        if (File.Exists(edit.Original)) File.Move(edit.Original, edit.Path, overwrite: true);
                        else if (!File.Exists(edit.Path)) throw new IOException("区块原文件和回滚副本均不存在.");
                    }
                    catch (Exception rollback) when (rollback is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        failures.Add(rollback);
                    }
                }

                if (failures.Count > 1) throw new AggregateException("区块操作未能完全回滚, 请从世界备份恢复.", failures);
                throw;
            }
            finally
            {
                foreach (var edit in edits)
                    if (edit.Staged is { } stage)
                        TryRemoveChunkStage(stage);
            }
        }, cancellationToken);
    }

    private static void StageRegion(string path, int x, int z, HashSet<int> indices, bool terrain,
        List<ChunkFileEdit> edits, string marker, CancellationToken token)
    {
        EnsureNoLinks(path);
        if (!File.Exists(path))
        {
            if (terrain) throw new IOException("选中的地形文件已变化, 请重新扫描世界.");
            return;
        }

        using var file = OpenChunkRead(path);
        var header = ReadRegionHeader(file);
        var selected = indices.Where(i => RegionLocation(header, i) != 0).ToHashSet();
        if (terrain && selected.Count != indices.Count) throw new IOException("选中的区块已变化, 请重新扫描世界.");
        if (selected.Count == 0) return;

        string directory = Path.GetDirectoryName(path)!;
        foreach (int index in selected)
        {
            token.ThrowIfCancellationRequested();
            uint location = RegionLocation(header, index);
            var (_, format) = ChunkRecord(file, location);
            if ((format & 127) is < 1 or > 4) throw new InvalidDataException("选中区块使用无法安全处理的压缩格式.");
            string external = ExternalChunkPath(directory, x, z, index);
            if (terrain)
                _ = new MinecraftChunkSurface(ReadChunkPayload(file, location, external, token), token);
            if ((format & 128) == 0) continue;
            EnsureNoLinks(external);
            if (!File.Exists(external)) throw new InvalidDataException("选中的区块缺少外部数据文件.");
            edits.Add(new(external, null, external + marker + ".old"));
        }

        if (Enumerable.Range(0, RegionSlots).All(i => selected.Contains(i) || RegionLocation(header, i) == 0))
        {
            edits.Add(new(path, null, path + marker + ".old"));
            return;
        }

        string staged = path + marker + ".part";
        edits.Add(new(path, staged, path + marker + ".old"));
        using var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Position = SectorSize * 2L;
        var buffer = new byte[SectorSize * 255];
        for (int index = 0; index < RegionSlots; index++)
        {
            token.ThrowIfCancellationRequested();
            uint location = RegionLocation(header, index);
            if (location == 0) continue;
            if (selected.Contains(index))
            {
                header.AsSpan(index * 4, 4).Clear();
                header.AsSpan(SectorSize + index * 4, 4).Clear();
                continue;
            }

            uint sector = checked((uint)(output.Position / SectorSize));
            if (sector > 0xffffff) throw new InvalidDataException("区域文件超过 Anvil 可索引的范围.");
            BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(index * 4, 4), (sector << 8) | (location & 255));
            int bytes = (int)(location & 255) * SectorSize;
            file.Position = (location >> 8) * (long)SectorSize;
            file.ReadExactly(buffer.AsSpan(0, bytes));
            output.Write(buffer.AsSpan(0, bytes));
        }

        output.Position = 0;
        output.Write(header);
        output.Flush(flushToDisk: true);
    }

    private static string GetChunkWorld(string savesDirectory, string worldDirectoryName)
    {
        string path = WorldPath(Full(savesDirectory), worldDirectoryName);
        EnsureNoLinks(path);
        if (!Directory.Exists(path) || !LooksLikeWorld(path)) throw new DirectoryNotFoundException("找不到对应的世界.");
        return path;
    }

    private static string DimensionPath(string world, MinecraftWorldDimension dimension)
    {
        var (name, legacyPath) = dimension switch
        {
            MinecraftWorldDimension.Overworld => ("overworld", world),
            MinecraftWorldDimension.Nether => ("the_nether", Path.Combine(world, "DIM-1")),
            MinecraftWorldDimension.End => ("the_end", Path.Combine(world, "DIM1")),
            _ => throw new ArgumentOutOfRangeException(nameof(dimension))
        };

        string dimensions = Path.Combine(world, "dimensions", "minecraft");
        string modernPath = Path.Combine(dimensions, name);
        EnsureNoLinks(modernPath);
        // 已采用新布局的世界不能从旧目录补数据, 否则可能编辑升级前残留的区块.
        return Directory.Exists(Path.Combine(dimensions, "overworld")) ||
               Directory.Exists(Path.Combine(dimensions, "the_nether")) ||
               Directory.Exists(Path.Combine(dimensions, "the_end"))
            ? modernPath
            : legacyPath;
    }

    private static string ChunkDataPath(string root, string kind)
    {
        string path = Path.Combine(root, kind);
        EnsureNoLinks(path);
        return path;
    }

    private static FileStream OpenChunkRead(string path)
    {
        EnsureNoLinks(path);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    private static string RegionFileName(int x, int z) => FormattableString.Invariant($"r.{x}.{z}.mca");

    private static string ExternalChunkPath(string directory, int x, int z, int index) =>
        Path.Combine(directory, FormattableString.Invariant($"c.{x * 32 + (index & 31)}.{z * 32 + (index >> 5)}.mcc"));

    private static bool ValidRegion(int x, int z) => Math.Abs((long)x) <= 4_194_303 && Math.Abs((long)z) <= 4_194_303;

    private static uint RegionLocation(byte[] header, int index) => BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(index * 4, 4));

    private static byte[] ReadRegionHeader(FileStream file)
    {
        var header = new byte[SectorSize * 2];
        file.ReadExactly(header);
        List<(uint Start, uint End)> used = [];
        for (int index = 0; index < RegionSlots; index++)
        {
            uint value = RegionLocation(header, index);
            if (value == 0) continue;
            uint start = value >> 8, count = value & 255;
            if (start < 2 || count == 0 || (start + count) * (long)SectorSize > file.Length)
                throw new InvalidDataException("区域文件的区块索引超出文件范围.");
            used.Add((start, start + count));
        }

        used.Sort((left, right) => left.Start.CompareTo(right.Start));
        for (int i = 1; i < used.Count; i++)
            if (used[i].Start < used[i - 1].End)
                throw new InvalidDataException("区域文件的区块索引互相重叠.");
        return header;
    }

    private static (int Length, int Format) ChunkRecord(FileStream file, uint location)
    {
        Span<byte> prefix = stackalloc byte[5];
        file.Position = (location >> 8) * (long)SectorSize;
        file.ReadExactly(prefix);
        int length = BinaryPrimitives.ReadInt32BigEndian(prefix);
        if (length < 1 || length > (location & 255) * SectorSize - 4 || ((prefix[4] & 128) != 0 && length != 1))
            throw new InvalidDataException("区块的压缩长度无效.");
        return (length - 1, prefix[4]);
    }

    private static void TryRemoveChunkStage(string path)
    {
        try
        {
            EnsureNoLinks(path);
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            /* 清理失败不影响已提交的数据或世界备份. */
        }
    }

    private sealed record ChunkFileEdit(string Path, string? Staged, string Original);
}
