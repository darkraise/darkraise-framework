using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace Darkraise.Games.SpaceRanger.Res.Compression;

/// <summary>
/// Decodes single-stream "ZL01" compressed payloads used by GAI per-frame compression
/// and some standalone files. Layout: 4 bytes magic "ZL01", 4 bytes uncompressed size,
/// then a standard RFC 1950 zlib stream.
/// </summary>
public static class Zl01Stream
{
    internal const uint Magic = 0x31304C5Au; // "ZL01"
    internal const int HeaderSize = 8;

    public static byte[] Decompress(ReadOnlySpan<byte> input)
    {
        if (input.Length < HeaderSize)
        {
            throw new InvalidDataException("ZL01 stream shorter than 8-byte header.");
        }
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(input[..4]);
        if (magic != Magic)
        {
            throw new InvalidDataException($"ZL01 magic mismatch: got {magic:X8}.");
        }

        uint expectedSize = BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(4, 4));
        byte[] output = new byte[expectedSize];

        if (expectedSize == 0)
        {
            return output;
        }

        byte[] compressed = input[HeaderSize..].ToArray();
        using var ms = new MemoryStream(compressed, writable: false);
        using var zl = new ZLibStream(ms, CompressionMode.Decompress);

        int total = 0;
        while (total < output.Length)
        {
            int n = zl.Read(output, total, output.Length - total);
            if (n == 0)
            {
                break;
            }
            total += n;
        }

        return output;
    }

    public static byte[] Compress(ReadOnlySpan<byte> input)
    {
        byte[] payload;
        using (var ms = new MemoryStream())
        {
            using (var zl = new ZLibStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                zl.Write(input);
            }
            payload = ms.ToArray();
        }

        byte[] result = new byte[HeaderSize + payload.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(0, 4), Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4, 4), (uint)input.Length);
        payload.CopyTo(result, HeaderSize);
        return result;
    }
}
