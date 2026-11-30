using System.Buffers.Binary;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.WebP;

public sealed record WebPContainerInfo(SizeI Canvas, bool Animated, int LoopCount, IReadOnlyList<WebPFrame> Frames);

/// <summary>
/// One frame of a WebP file. <see cref="X"/> and <see cref="Y"/> place it on the canvas; <see cref="StillFile"/> is
/// the frame re-wrapped as a standalone still <c>.webp</c> that a still decoder can read.
/// </summary>
public sealed record WebPFrame(int X, int Y, SizeI Size, int DurationMs, byte[] StillFile);

/// <summary>
/// Reads the RIFF structure of a WebP file: canvas, animation, loop count and frames. It never decodes a
/// bitstream; it reads only the size fields of the VP8L and VP8 headers.
/// </summary>
public static class WebPContainer
{
    internal const byte AnimationFlag = 0x02;
    internal const byte AlphaFlag = 0x10;

    private static readonly uint WebPForm = FourCc("WEBP"u8);

    internal static readonly uint Vp8xId = FourCc("VP8X"u8);
    internal static readonly uint AnimId = FourCc("ANIM"u8);
    internal static readonly uint AnmfId = FourCc("ANMF"u8);
    internal static readonly uint AlphId = FourCc("ALPH"u8);
    internal static readonly uint Vp8Id = FourCc("VP8 "u8);
    internal static readonly uint Vp8lId = FourCc("VP8L"u8);

    private const int AnmfHeaderBytes = 16;

    // Two levels hold the top-level chunks and ANMF's sub-chunks, the only nesting WebP has. The byte caps refuse
    // nothing: the file is already in memory and chunk data is sliced from it, never read through ReadData. The
    // chunk count is not capped either, as a long animation has more chunks than the default allows.
    private static readonly ContainerLimits Limits = new(
        MaxNestingDepth: 2,
        MaxChainLength: 1,
        MaxValueBytes: long.MaxValue,
        MaxTotalBytes: long.MaxValue,
        MaxEntries: int.MaxValue
    );

    public static WebPContainerInfo Read(ReadOnlySpan<byte> file) => Read(new ReadOnlyMemory<byte>(file.ToArray()));

    internal static WebPContainerInfo Read(ReadOnlyMemory<byte> memory)
    {
        using IByteSource source = ByteSource.FromMemory(memory);
        RiffReader reader = Open(source);
        List<RiffChunk> chunks = [.. reader.Chunks()];
        ReadOnlySpan<byte> file = memory.Span;
        byte flags = 0;
        SizeI? declaredCanvas = null;
        if (First(chunks, Vp8xId) is { } vp8x)
        {
            if (vp8x.Size < 10)
                throw new MalformedFileException("The WebP VP8X chunk is too short.");
            ReadOnlySpan<byte> p = Data(file, vp8x);
            flags = p[0];
            declaredCanvas = new SizeI(ReadU24(p[4..]) + 1, ReadU24(p[7..]) + 1);
        }

        if ((flags & AnimationFlag) != 0)
            return ReadAnimated(file, reader, chunks, declaredCanvas!.Value);

        RiffChunk image = First(chunks, Vp8lId, Vp8Id) ?? throw new MalformedFileException("The WebP file has no image chunk.");
        SizeI canvas = declaredCanvas ?? BitstreamSize(Data(file, image), image.Id);
        return new WebPContainerInfo(canvas, false, 0, [new WebPFrame(0, 0, canvas, 0, file.ToArray())]);
    }

    /// <summary>Checks the RIFF/WEBP header and lists the chunks inside the declared RIFF size.</summary>
    internal static List<RiffChunk> TopLevelChunks(ReadOnlySpan<byte> file) =>
        TopLevelChunks(new ReadOnlyMemory<byte>(file.ToArray()));

    internal static List<RiffChunk> TopLevelChunks(ReadOnlyMemory<byte> memory)
    {
        using IByteSource source = ByteSource.FromMemory(memory);
        return [.. Open(source).Chunks()];
    }

    internal static int PaddedSize(RiffChunk chunk) => 8 + checked((int)chunk.Size) + (int)(chunk.Size & 1);

    internal static ReadOnlySpan<byte> Data(ReadOnlySpan<byte> file, RiffChunk chunk) =>
        file.Slice(checked((int)chunk.DataOffset), checked((int)chunk.Size));

    private static RiffReader Open(IByteSource source)
    {
        RiffReader reader;
        try
        {
            reader = RiffReader.Open(source, Limits);
        }
        catch (UnsupportedFormatException)
        {
            throw NotWebP();
        }
        catch (MalformedFileException)
        {
            throw NotWebP();
        }

        if (reader.FormType != WebPForm)
            throw NotWebP();
        if (reader.IsTruncated)
            throw new MalformedFileException("The WebP RIFF size runs past the end of the file.");
        return reader;
    }

    private static MalformedFileException NotWebP() => new("The file is not a RIFF/WEBP file.");

    private static WebPContainerInfo ReadAnimated(
        ReadOnlySpan<byte> file,
        RiffReader reader,
        List<RiffChunk> chunks,
        SizeI canvas
    )
    {
        int loopCount = 0;
        if (First(chunks, AnimId) is { } anim)
        {
            if (anim.Size < 6)
                throw new MalformedFileException("The WebP ANIM chunk is too short.");
            loopCount = BinaryPrimitives.ReadUInt16LittleEndian(Data(file, anim)[4..]);
        }

        var frames = new List<WebPFrame>();
        foreach (RiffChunk chunk in chunks)
        {
            if (chunk.Id == AnmfId)
                frames.Add(ReadFrame(file, reader, chunk));
        }
        if (frames.Count == 0)
            throw new MalformedFileException("The animated WebP file has no frames.");
        return new WebPContainerInfo(canvas, true, loopCount, frames);
    }

    private static WebPFrame ReadFrame(ReadOnlySpan<byte> file, RiffReader reader, RiffChunk frame)
    {
        ReadOnlySpan<byte> anmf = Data(file, frame);
        if (anmf.Length < AnmfHeaderBytes)
            throw new MalformedFileException("A WebP ANMF chunk is too short.");
        int x = ReadU24(anmf) * 2;
        int y = ReadU24(anmf[3..]) * 2;
        var size = new SizeI(ReadU24(anmf[6..]) + 1, ReadU24(anmf[9..]) + 1);
        int duration = ReadU24(anmf[12..]);

        RiffChunk? alph = null;
        List<RiffChunk> inner = [.. reader.ChunksIn(frame.DataOffset + AnmfHeaderBytes, frame.Size - AnmfHeaderBytes)];
        foreach (RiffChunk chunk in inner)
        {
            if (chunk.Id == AlphId)
                alph ??= chunk;
            else if (chunk.Id == Vp8lId)
                return new WebPFrame(x, y, size, duration, StillFile(file, null, chunk, size));
            else if (chunk.Id == Vp8Id)
                return new WebPFrame(x, y, size, duration, StillFile(file, alph, chunk, size));
        }
        throw new MalformedFileException("A WebP ANMF chunk holds no image data.");
    }

    private static byte[] StillFile(ReadOnlySpan<byte> source, RiffChunk? alph, RiffChunk image, SizeI size)
    {
        const int Vp8xChunkBytes = 18;
        int length = 12 + PaddedSize(image) + (alph is { } a ? Vp8xChunkBytes + PaddedSize(a) : 0);
        var still = new byte[length];
        "RIFF"u8.CopyTo(still);
        BinaryPrimitives.WriteUInt32LittleEndian(still.AsSpan(4), (uint)(length - 8));
        "WEBP"u8.CopyTo(still.AsSpan(8));
        int pos = 12;
        if (alph is { } alpha)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(still.AsSpan(pos), Vp8xId);
            BinaryPrimitives.WriteUInt32LittleEndian(still.AsSpan(pos + 4), 10);
            still[pos + 8] = AlphaFlag;
            WriteU24(still.AsSpan(pos + 12), size.Width - 1);
            WriteU24(still.AsSpan(pos + 15), size.Height - 1);
            pos += Vp8xChunkBytes;
            pos = CopyChunk(source, alpha, still, pos);
        }
        CopyChunk(source, image, still, pos);
        return still;
    }

    // The pad byte of an odd-sized chunk stays zero in the freshly allocated destination.
    private static int CopyChunk(ReadOnlySpan<byte> source, RiffChunk chunk, byte[] destination, int pos)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(destination.AsSpan(pos), chunk.Id);
        BinaryPrimitives.WriteUInt32LittleEndian(destination.AsSpan(pos + 4), (uint)chunk.Size);
        Data(source, chunk).CopyTo(destination.AsSpan(pos + 8));
        return pos + PaddedSize(chunk);
    }

    private static SizeI BitstreamSize(ReadOnlySpan<byte> payload, uint id)
    {
        if (id == Vp8lId)
        {
            if (payload.Length < 5 || payload[0] != 0x2F)
                throw new MalformedFileException("The WebP VP8L header is not readable.");
            uint bits = BinaryPrimitives.ReadUInt32LittleEndian(payload[1..]);
            return new SizeI((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1);
        }

        if (payload.Length < 10 || (payload[0] & 1) != 0 || !payload[3..6].SequenceEqual((ReadOnlySpan<byte>)[0x9D, 0x01, 0x2A]))
            throw new MalformedFileException("The WebP VP8 key frame header is not readable.");
        int width = BinaryPrimitives.ReadUInt16LittleEndian(payload[6..]) & 0x3FFF;
        int height = BinaryPrimitives.ReadUInt16LittleEndian(payload[8..]) & 0x3FFF;
        if (width == 0 || height == 0)
            throw new MalformedFileException("The WebP VP8 key frame header has a zero size.");
        return new SizeI(width, height);
    }

    private static RiffChunk? First(List<RiffChunk> chunks, uint id, uint orId = 0)
    {
        foreach (RiffChunk chunk in chunks)
        {
            if (chunk.Id == id || (orId != 0 && chunk.Id == orId))
                return chunk;
        }
        return null;
    }

    private static uint FourCc(ReadOnlySpan<byte> id) => BinaryPrimitives.ReadUInt32LittleEndian(id);

    private static int ReadU24(ReadOnlySpan<byte> p) => p[0] | (p[1] << 8) | (p[2] << 16);

    internal static void WriteU24(Span<byte> p, int value)
    {
        p[0] = (byte)value;
        p[1] = (byte)(value >> 8);
        p[2] = (byte)(value >> 16);
    }
}
