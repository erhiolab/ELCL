using System.Buffers.Binary;
using System.IO.Compression;

namespace ErhioLab.Craft.Launcher.Core.Minecraft;

public static partial class LocalMinecraftWorldManager
{
    private const int ChunkDataLimit = 16 * 1024 * 1024;

    private static byte[] ReadChunkPayload(FileStream region, uint location, string externalPath, CancellationToken token)
    {
        var (length, format) = ChunkRecord(region, location);
        if ((format & 128) != 0)
        {
            using var external = OpenChunkRead(externalPath);
            if (external.Length > ChunkDataLimit) throw new InvalidDataException("外部区块数据超过读取限制.");
            return InflateChunk(external, format & 127, token);
        }

        var compressed = new byte[length];
        region.ReadExactly(compressed);
        using var source = new MemoryStream(compressed, writable: false);
        return InflateChunk(source, format, token);
    }

    private static byte[] InflateChunk(Stream source, int format, CancellationToken token)
    {
        if (format == 4) return ReadLz4Chunk(source, token);
        using Stream input = format switch
        {
            1 => new GZipStream(source, CompressionMode.Decompress, leaveOpen: true),
            2 => new ZLibStream(source, CompressionMode.Decompress, leaveOpen: true),
            3 => source,
            _ => throw new InvalidDataException("不支持的区块压缩格式.")
        };
        using var result = new MemoryStream();
        Span<byte> buffer = stackalloc byte[8192];
        while (input.Read(buffer) is > 0 and var count)
        {
            token.ThrowIfCancellationRequested();
            if (result.Length + count > ChunkDataLimit) throw new InvalidDataException("解压后的区块超过读取限制.");
            result.Write(buffer[..count]);
        }

        return result.ToArray();
    }

    // Minecraft 使用 Java LZ4Block 流, 不是标准 LZ4 Frame 容器.
    private static byte[] ReadLz4Chunk(Stream source, CancellationToken token)
    {
        using var result = new MemoryStream();
        Span<byte> header = stackalloc byte[21];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            source.ReadExactly(header);
            if (!header[..8].SequenceEqual("LZ4Block"u8)) throw new InvalidDataException("LZ4 区块头无效.");
            int method = header[8] & 0xf0;
            int length = BinaryPrimitives.ReadInt32LittleEndian(header[9..]);
            int size = BinaryPrimitives.ReadInt32LittleEndian(header[13..]);
            if (length == 0 && size == 0) return result.ToArray();
            if (length <= 0 || size <= 0 || length > size || size > 1 << (10 + (header[8] & 15)) || result.Length + size > ChunkDataLimit)
                throw new InvalidDataException("LZ4 区块长度无效.");

            var block = new byte[length];
            source.ReadExactly(block);
            if (method == 0x10 && length == size) result.Write(block);
            else if (method == 0x20)
            {
                var expanded = new byte[size];
                DecodeLz4Block(block, expanded);
                result.Write(expanded);
            }
            else throw new InvalidDataException("LZ4 区块类型无效.");
        }
    }

    private static void DecodeLz4Block(ReadOnlySpan<byte> input, Span<byte> output)
    {
        int read = 0, written = 0;
        while (read < input.Length)
        {
            int token = input[read++];
            int literal = Lz4Length(input, ref read, token >> 4);
            if (literal > input.Length - read || literal > output.Length - written) throw new InvalidDataException("LZ4 字面值越界.");
            input.Slice(read, literal).CopyTo(output[written..]);
            read += literal;
            written += literal;
            if (read == input.Length) break;
            if (input.Length - read < 2) throw new InvalidDataException("LZ4 引用不完整.");
            int offset = BinaryPrimitives.ReadUInt16LittleEndian(input[read..]);
            read += 2;
            int match = Lz4Length(input, ref read, token & 15) + 4;
            if (offset == 0 || offset > written || match > output.Length - written) throw new InvalidDataException("LZ4 引用越界.");
            int end = written + match;
            for (; written < end; written++) output[written] = output[written - offset];
        }

        if (written != output.Length) throw new InvalidDataException("LZ4 区块解压长度不符.");
    }

    private static int Lz4Length(ReadOnlySpan<byte> input, ref int offset, int length)
    {
        if (length != 15) return length;
        int next;
        do
        {
            if (offset >= input.Length || length > ChunkDataLimit) throw new InvalidDataException("LZ4 长度无效.");
            next = input[offset++];
            length += next;
        } while (next == 255);

        return length;
    }
}
