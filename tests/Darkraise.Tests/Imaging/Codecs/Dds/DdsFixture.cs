using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Dds;
using Darkraise.IO;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.Dds;

// Builds DDS files byte by byte: the 128-byte header, the DX10 header when a DXGI format is given, then the payload.
internal static class DdsFixture
{
    public const uint Luminance = 0x20000;
    public const uint AlphaPixels = 0x1;
    public const uint AlphaOnly = 0x2;
    public const uint Rgb = 0x40;
    public const uint FourCcFlag = 0x4;
    public const uint CubeAllFaces = 0x200 | 0xFC00;
    public const uint Volume = 0x200000;

    public static uint FourCc(string text) => BinaryPrimitives.ReadUInt32LittleEndian(System.Text.Encoding.ASCII.GetBytes(text));

    public static byte[] Legacy(
        int width,
        int height,
        uint pixelFlags,
        byte[] payload,
        uint fourCc = 0,
        int bitCount = 0,
        uint red = 0,
        uint green = 0,
        uint blue = 0,
        uint alpha = 0,
        int mips = 0,
        int depth = 0,
        uint caps2 = 0
    )
    {
        byte[] file = new byte[DdsLayout.HeaderBytes + payload.Length];
        WriteHeader(file, width, height, depth, mips, caps2);
        Span<byte> pf = file.AsSpan(76);
        BinaryPrimitives.WriteUInt32LittleEndian(pf, 32);
        BinaryPrimitives.WriteUInt32LittleEndian(pf[4..], pixelFlags);
        BinaryPrimitives.WriteUInt32LittleEndian(pf[8..], fourCc);
        BinaryPrimitives.WriteUInt32LittleEndian(pf[12..], (uint)bitCount);
        BinaryPrimitives.WriteUInt32LittleEndian(pf[16..], red);
        BinaryPrimitives.WriteUInt32LittleEndian(pf[20..], green);
        BinaryPrimitives.WriteUInt32LittleEndian(pf[24..], blue);
        BinaryPrimitives.WriteUInt32LittleEndian(pf[28..], alpha);
        payload.CopyTo(file, DdsLayout.HeaderBytes);
        return file;
    }

    public static byte[] FourCcFile(string fourCc, int width, int height, byte[] payload, int mips = 0) =>
        Legacy(width, height, FourCcFlag, payload, fourCc: FourCc(fourCc), mips: mips);

    public static byte[] FourCcFile(uint fourCc, int width, int height, byte[] payload) =>
        Legacy(width, height, FourCcFlag, payload, fourCc: fourCc);

    // A DX10 file; resource 2 is 1D, 3 is 2D (a cube with misc 4), 4 is 3D.
    public static byte[] Dx10(
        uint dxgi,
        int width,
        int height,
        byte[] payload,
        uint resource = 3,
        uint misc = 0,
        uint arraySize = 1,
        int mips = 0,
        int depth = 0
    )
    {
        byte[] file = new byte[DdsLayout.Dx10HeaderBytes + payload.Length];
        WriteHeader(file, width, height, depth, mips, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(76), 32);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(80), FourCcFlag);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(84), FourCc("DX10"));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(128), dxgi);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(132), resource);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(136), misc);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(140), arraySize);
        payload.CopyTo(file, DdsLayout.Dx10HeaderBytes);
        return file;
    }

    // One byte per pixel for every sub-image of `sizes`, each filled with its frame index.
    public static byte[] FramesFilled(IEnumerable<(int Width, int Height)> sizes) =>
        [.. sizes.SelectMany((size, frame) => Enumerable.Repeat((byte)frame, size.Width * size.Height))];

    public static PixelBuffer Decode(byte[] file, DecodeRequest? request = null)
    {
        using var source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        new DdsCodec().Decode(source, request ?? new DecodeRequest(), sink, CancellationToken.None);
        return sink.TakeBuffer();
    }

    public static byte[] Bytes(PixelBuffer buffer)
    {
        int rowBytes = buffer.Format.MinStride(0, buffer.Width);
        byte[] bytes = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(bytes.AsSpan(y * rowBytes));
        return bytes;
    }

    public static DdsTextureInfo Describe(byte[] file, DecodeLimits? limits = null)
    {
        using var source = ByteSource.FromMemory(file);
        return DdsCodec.Describe(source, limits ?? DecodeLimits.Default, CancellationToken.None);
    }

    private static void WriteHeader(byte[] file, int width, int height, int depth, int mips, uint caps2)
    {
        "DDS "u8.CopyTo(file);
        uint flags = 0x1007 | (depth > 0 ? 0x800000u : 0) | (mips > 0 ? 0x20000u : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 124);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), flags);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(12), (uint)height);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), (uint)width);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(24), (uint)depth);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(28), (uint)mips);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(108), 0x1000);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(112), caps2);
    }
}
