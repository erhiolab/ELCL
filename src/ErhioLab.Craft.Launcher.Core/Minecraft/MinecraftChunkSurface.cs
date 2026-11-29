using System.Buffers.Binary;
using System.Numerics;

namespace ErhioLab.Craft.Launcher.Core.Minecraft;

internal sealed class MinecraftChunkSurface : MinecraftNbtReader
{
    private readonly List<Section> _sections = [];
    private bool _knownLayout;

    internal MinecraftChunkSurface(byte[] bytes, CancellationToken token) : base(bytes, token)
    {
        if (Byte() != 10) throw new InvalidDataException("区块没有 NBT 根复合标签.");
        SkipString();
        ReadRoot(0);
        if (!_knownLayout) throw new InvalidDataException("无法识别区块的方块存储结构.");
        if (Offset != Bytes.Length) throw new InvalidDataException("区块 NBT 数据有多余内容.");
        _sections.Sort((a, b) => b.Y.CompareTo(a.Y));
    }

    private void ReadRoot(int depth)
    {
        int tag;
        while ((tag = Byte()) != 0)
        {
            Token.ThrowIfCancellationRequested();
            string name = ReadString();
            if (tag == 10 && name == "Level" && depth == 0)
            {
                _knownLayout = true;
                ReadRoot(1);
            }
            else if (tag == 9 && name is "Sections" or "sections")
            {
                _knownLayout = true;
                int item = Byte(), count = Int();
                if (count < 0 || count > 512 || (item != 10 && (count != 0 || item != 0)))
                    throw new InvalidDataException("区块切片列表无效.");
                for (int i = 0; i < count; i++) ReadSection();
            }
            else Skip(tag, 2);
        }
    }

    private void ReadSection()
    {
        int? y = null;
        byte[]? blocks = null, add = null;
        int[]? palette = null;
        ulong[]? states = null;
        int tag;
        while ((tag = Byte()) != 0)
        {
            Token.ThrowIfCancellationRequested();
            string name = ReadString();
            switch (name, tag)
            {
                case ("Y", 1): y = unchecked((sbyte)Byte()); break;
                case ("Y", 3): y = Int(); break;
                case ("Blocks", 7): blocks = ReadArray(4096); break;
                case ("Add", 7): add = ReadArray(2048); break;
                case ("Palette", 9): palette = ReadPalette(); break;
                case ("BlockStates", 12): states = ReadStates(); break;
                case ("block_states", 10):
                    while ((tag = Byte()) != 0)
                    {
                        Token.ThrowIfCancellationRequested();
                        switch (ReadString(), tag)
                        {
                            case ("palette", 9): palette = ReadPalette(allowCompact: true); break;
                            case ("data", 12): states = ReadStates(); break;
                            default: Skip(tag, 5); break;
                        }
                    }

                    break;
                default: Skip(tag, 4); break;
            }
        }

        if (blocks is null && palette is null && states is null) return;
        if (y is not (>= -2048 and <= 2048)) throw new InvalidDataException("区块切片高度无效.");
        if (blocks is not null) _sections.Add(new(y.Value, blocks, add, null, null));
        else if (palette is { Length: > 0 }) _sections.Add(new(y.Value, null, null, palette, states));
        else throw new InvalidDataException("区块切片缺少方块调色板.");
    }

    private byte[] ReadArray(int expected) => Int() == expected
        ? Take(expected).ToArray()
        : throw new InvalidDataException("旧版方块数组长度无效.");

    private ulong[] ReadStates()
    {
        int count = Int();
        if (count is < 0 or > 1024) throw new InvalidDataException("方块索引数组长度无效.");
        var bytes = Take(count * 8);
        var values = new ulong[count];
        for (int i = 0; i < count; i++) values[i] = BinaryPrimitives.ReadUInt64BigEndian(bytes[(i * 8)..]);
        return values;
    }

    private int[] ReadPalette(bool allowCompact = false)
    {
        int tag = Byte(), count = Int();
        if ((tag != 10 && !(allowCompact && tag == 8)) || count is < 1 or > 4096)
            throw new InvalidDataException("方块调色板无效.");
        var palette = new int[count];
        for (int i = 0; i < count; i++)
        {
            Token.ThrowIfCancellationRequested();
            if (tag == 8)
            {
                palette[i] = Color(ReadString());
                continue;
            }

            string? name = null;
            int child;
            while ((child = Byte()) != 0)
            {
                string key = ReadString();
                // 新版调色板可混合带属性的方块和字符串, 后者在混合列表内用空键包裹.
                if (child == 8 && (key == "Name" || (allowCompact && key is "id" or ""))) name = ReadString();
                else Skip(child, 6);
            }

            palette[i] = Color(name ?? throw new InvalidDataException("调色板条目没有方块名称."));
        }

        return palette;
    }

    internal void Paint(int[] pixels, int[] heights, int originX, int originZ, int? ceiling)
    {
        int size = MinecraftChunkMapTile.Size;
        int remaining = 256;
        foreach (var section in _sections)
        {
            Token.ThrowIfCancellationRequested();
            int bottom = section.Y * 16;
            long top = Math.Min(15L, (long)(ceiling ?? int.MaxValue) - bottom);
            if (top < 0 || section.IsAir) continue;
            for (int z = 0; z < 16; z++)
            for (int x = 0; x < 16; x++)
            {
                int output = (originZ + z) * size + originX + x;
                if (heights[output] != int.MinValue) continue;
                for (int y = (int)top; y >= 0; y--)
                {
                    int color = section.BlockColor(y * 256 + z * 16 + x);
                    if (color == 0) continue;
                    pixels[output] = color;
                    heights[output] = bottom + y;
                    if (--remaining == 0) return;
                    break;
                }
            }
        }
    }

    internal static void Shade(int[] pixels, int[] heights)
    {
        int size = MinecraftChunkMapTile.Size;
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            int index = z * size + x, height = heights[index];
            if (height == int.MinValue) continue;
            int north = z > 0 ? heights[index - size] : int.MinValue;
            int west = x > 0 ? heights[index - 1] : int.MinValue;
            int light = 100 + (north == int.MinValue ? 0 : 7 * Math.Clamp(height - north, -3, 3))
                            + (west == int.MinValue ? 0 : 4 * Math.Clamp(height - west, -2, 2));
            int color = pixels[index];
            pixels[index] = Opaque(Math.Min(255, (color >> 16 & 255) * light / 100) << 16
                                   | Math.Min(255, (color >> 8 & 255) * light / 100) << 8
                                   | Math.Min(255, (color & 255) * light / 100));
        }
    }

    private static int Opaque(int rgb) => unchecked((int)0xff000000) | rgb;

    private static int Color(string id)
    {
        if (!id.StartsWith("minecraft:", StringComparison.Ordinal)) return Opaque(0x9a8d91);
        string name = id[10..];
        if (name is "air" or "cave_air" or "void_air") return 0;
        return Opaque(name switch
        {
            "water" or "bubble_column" or "seagrass" or "tall_seagrass" or "kelp" or "kelp_plant" => 0x3d69ad,
            "lava" or "magma_block" => 0xe36a25,
            "grass_block" or "short_grass" or "tall_grass" or "fern" or "large_fern" or "moss_block" or "moss_carpet" => 0x75a052,
            "dirt" or "coarse_dirt" or "rooted_dirt" or "farmland" or "dirt_path" or "podzol" => 0x946b4f,
            "sand" or "sandstone" => 0xdccd91,
            "red_sand" or "red_sandstone" or "terracotta" => 0xb7714d,
            "bedrock" => 0x494951,
            "snow" or "snow_block" or "powder_snow" => 0xe9f6fb,
            "ice" or "packed_ice" or "blue_ice" or "frosted_ice" => 0x93bdec,
            "netherrack" or "nether_wart_block" or "crimson_nylium" => 0x803836,
            "warped_nylium" or "warped_wart_block" => 0x286e6c,
            "soul_sand" or "soul_soil" => 0x635148,
            "basalt" or "smooth_basalt" or "blackstone" or "obsidian" => 0x42404b,
            "end_stone" or "end_stone_bricks" => 0xd9db9a,
            "deepslate" or "cobbled_deepslate" or "tuff" => 0x626166,
            "bricks" or "brick_slab" or "brick_stairs" => 0x985d4d,
            "glass" or "glass_pane" => 0xb3cbd1,
            _ when name.EndsWith("_leaves", StringComparison.Ordinal) => name == "cherry_leaves" ? 0xd89bb0 : 0x48773e,
            _ when name.EndsWith("_log", StringComparison.Ordinal) || name.EndsWith("_wood", StringComparison.Ordinal) => 0x73583d,
            _ when name.EndsWith("_planks", StringComparison.Ordinal) => 0xba9462,
            _ => 0x8b8987
        });
    }

    private static int LegacyColor(int id) => id == 0
        ? 0
        : Opaque(id switch
        {
            2 or 31 or 32 or 59 => 0x75a052,
            3 or 60 => 0x946b4f,
            5 => 0xba9462,
            7 => 0x494951,
            8 or 9 => 0x3d69ad,
            10 or 11 => 0xe36a25,
            12 or 24 => 0xdccd91,
            17 or 162 => 0x73583d,
            18 or 161 => 0x48773e,
            20 or 102 => 0xb3cbd1,
            45 => 0x985d4d,
            78 or 80 => 0xe9f6fb,
            79 or 174 => 0x93bdec,
            87 or 214 => 0x803836,
            88 => 0x635148,
            121 or 206 => 0xd9db9a,
            _ => 0x8b8987
        });

    private sealed class Section
    {
        private readonly byte[]? _blocks;
        private readonly byte[]? _add;
        private readonly int[]? _palette;
        private readonly ulong[]? _states;
        private readonly int _bits;
        private readonly int _perWord;
        private readonly bool _padded;

        internal int Y { get; }
        internal bool IsAir => _palette is [0];

        internal Section(int y, byte[]? blocks, byte[]? add, int[]? palette, ulong[]? states)
        {
            (Y, _blocks, _add, _palette, _states) = (y, blocks, add, palette, states);
            if (palette is not { Length: > 1 }) return;
            _bits = Math.Max(4, BitOperations.Log2((uint)(palette.Length - 1)) + 1);
            _perWord = 64 / _bits;
            _padded = states?.Length == (4096 + _perWord - 1) / _perWord;
            if (!_padded && states?.Length != (4096 * _bits + 63) / 64)
                throw new InvalidDataException("方块调色板索引数组长度不符.");
        }

        internal int BlockColor(int index)
        {
            if (_blocks is { } blocks)
            {
                int high = _add is { } add ? (add[index >> 1] >> ((index & 1) * 4)) & 15 : 0;
                return LegacyColor(blocks[index] | (high << 8));
            }

            var palette = _palette!;
            if (palette.Length == 1) return palette[0];
            var states = _states!;
            int bit = index * _bits;
            ulong value;
            if (_padded) value = states[index / _perWord] >> (index % _perWord * _bits);
            else
            {
                int shift = bit & 63, word = bit >> 6;
                value = states[word] >> shift;
                if (shift + _bits > 64) value |= states[word + 1] << (64 - shift);
            }

            int entry = (int)(value & ((1u << _bits) - 1));
            if (entry >= palette.Length) throw new InvalidDataException("方块调色板索引越界.");
            return palette[entry];
        }
    }
}
