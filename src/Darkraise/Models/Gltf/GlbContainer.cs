using System.Buffers.Binary;
using Darkraise.IO;
using static Darkraise.Models.Gltf.GltfJson;

namespace Darkraise.Models.Gltf;

/// <summary>Where a GLB chunk's data lies in the file.</summary>
internal readonly record struct GlbChunk(long Offset, long Length);

/// <summary>The GLB container: a 12-byte header, a JSON chunk, then an optional binary chunk.</summary>
internal static class GlbContainer
{
    public const uint Magic = 0x46546C67;
    private const uint JsonChunk = 0x4E4F534A;
    private const uint BinaryChunk = 0x004E4942;

    public static bool IsGlb(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(header) == Magic;

    /// <summary>Reads the header and the chunk table: the JSON chunk's location and the binary chunk's, if any.</summary>
    public static (GlbChunk Json, GlbChunk? Binary) Read(IByteSource source, CancellationToken cancellationToken)
    {
        Span<byte> header = stackalloc byte[12];
        if (source.ReadAt(0, header) < 12)
            throw Malformed("the GLB header is cut short.");
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
        if (version != 2)
            throw Malformed($"the GLB container version is {version}, not 2.");
        long length = BinaryPrimitives.ReadUInt32LittleEndian(header[8..]);
        if (length < 12 || length > source.Length)
            throw Malformed($"the GLB declares {length} bytes; the file has {source.Length}.");

        GlbChunk? json = null;
        GlbChunk? binary = null;
        Span<byte> chunkHeader = stackalloc byte[8];
        for (long at = 12; at < length; )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (length - at < 8 || source.ReadAt(at, chunkHeader) < 8)
                throw Malformed($"a GLB chunk header at {at} is cut short.");
            long chunkLength = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader);
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..]);
            long data = at + 8;
            if (chunkLength > length - data)
                throw Malformed($"the GLB chunk at {at} declares {chunkLength} bytes, past the end of the file.");
            if (json is null)
            {
                if (type != JsonChunk)
                    throw Malformed("the first GLB chunk is not JSON.");
                json = new GlbChunk(data, chunkLength);
            }
            else if (type == BinaryChunk && binary is null)
            {
                binary = new GlbChunk(data, chunkLength);
            }

            at = data + chunkLength;
        }

        return (json ?? throw Malformed("the GLB has no JSON chunk."), binary);
    }
}
