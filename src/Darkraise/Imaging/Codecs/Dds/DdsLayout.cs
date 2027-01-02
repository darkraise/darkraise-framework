using System.Buffers.Binary;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Dds;

// A DDS file's header read and checked: its format, its sub-images in file order and where each one's data starts.
internal sealed class DdsLayout
{
    public const int HeaderBytes = 128;
    public const int Dx10HeaderBytes = 148;

    private const uint DepthFlag = 0x800000;
    private const uint Caps2Cube = 0x200;
    private const uint Caps2Volume = 0x200000;
    private const uint FourCcDx10 = 0x30315844;
    private const uint Dx10MiscCube = 0x4;

    private DdsLayout(DdsFormat format, DdsTextureInfo texture, long[] offsets, int dataOffset)
    {
        Format = format;
        Texture = texture;
        Offsets = offsets;
        DataOffset = dataOffset;
    }

    public DdsFormat Format { get; }

    public DdsTextureInfo Texture { get; }

    // Offsets[i] is where sub-image i starts, from the start of the file.
    public long[] Offsets { get; }

    public int DataOffset { get; }

    public static bool HasSignature(ReadOnlySpan<byte> header) =>
        header.Length >= 8 && header.StartsWith("DDS "u8) && BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) == 124;

    public static DdsLayout Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        Span<byte> header = stackalloc byte[Dx10HeaderBytes];
        int read = source.ReadAt(0, header);
        if (read < HeaderBytes || !HasSignature(header))
            throw new MalformedFileException("Not a DDS file: the signature or header size is wrong.");
        if (source.Length > limits.MaxInputBytes)
            throw new ImageLimitExceededException($"The DDS file is {source.Length} bytes; the limit is {limits.MaxInputBytes}.");

        uint flags = U32(header, 8);
        int height = Dimension(U32(header, 12), "height");
        int width = Dimension(U32(header, 16), "width");
        uint depthField = U32(header, 24);
        uint mipField = U32(header, 28);
        uint pfFlags = U32(header, 80);
        uint fourCc = U32(header, 84);
        int bitCount = (int)Math.Min(U32(header, 88), 1024);
        var masks = new DdsMasks(U32(header, 92), U32(header, 96), U32(header, 100), U32(header, 104));
        uint caps2 = U32(header, 112);

        DdsFormat format;
        DdsDimension dimension;
        int depth = 1;
        int arraySize = 1;
        int[] faces = [0];
        bool dx10 = (pfFlags & 0x4) != 0 && fourCc == FourCcDx10;
        if (dx10)
        {
            if (read < Dx10HeaderBytes)
                throw new MalformedFileException("The DDS DX10 header is truncated.");
            uint dxgi = U32(header, 128);
            uint resource = U32(header, 132);
            uint misc = U32(header, 136);
            uint items = U32(header, 140);
            format =
                DdsFormat.FromDxgi(dxgi) ?? throw new UnsupportedFormatException($"The DDS DXGI format {dxgi} is not supported.");
            if (items == 0)
                throw new MalformedFileException("The DDS DX10 header declares an array of 0 items.");
            if (items > limits.MaxFrames)
                throw new ImageLimitExceededException(
                    $"The DDS file holds {items} array items; the limit is {limits.MaxFrames} frames."
                );
            arraySize = (int)items;
            switch (resource)
            {
                case 2:
                    if (height != 1)
                        throw new MalformedFileException($"A DDS 1D texture is {height} pixels high.");
                    dimension = DdsDimension.Texture1D;
                    break;
                case 3:
                    if ((misc & Dx10MiscCube) != 0)
                    {
                        dimension = DdsDimension.Cube;
                        faces = [0, 1, 2, 3, 4, 5];
                    }
                    else
                    {
                        dimension = DdsDimension.Texture2D;
                    }
                    break;
                case 4:
                    if (arraySize != 1)
                        throw new MalformedFileException("A DDS volume texture cannot be an array.");
                    dimension = DdsDimension.Texture3D;
                    depth = Dimension(depthField, "depth");
                    break;
                default:
                    throw new MalformedFileException($"The DDS resource dimension {resource} is not valid.");
            }
        }
        else
        {
            format =
                DdsFormat.FromLegacy(pfFlags, fourCc, bitCount, masks, out string? reason)
                ?? throw new UnsupportedFormatException(reason!);
            if ((caps2 & Caps2Cube) != 0)
            {
                dimension = DdsDimension.Cube;
                faces = [.. Enumerable.Range(0, 6).Where(face => (caps2 & (0x400u << face)) != 0)];
                if (faces.Length == 0)
                    throw new MalformedFileException("The DDS cube map lists no faces.");
            }
            else if ((caps2 & Caps2Volume) != 0 && (flags & DepthFlag) != 0)
            {
                dimension = DdsDimension.Texture3D;
                depth = Dimension(depthField, "depth");
            }
            else
            {
                dimension = DdsDimension.Texture2D;
            }
        }

        limits.CheckImage(width, height);
        if (depth > limits.MaxFrames)
            throw new ImageLimitExceededException($"The DDS volume has {depth} slices; the limit is {limits.MaxFrames} frames.");

        // Some writers leave the mip count set without DDSD_MIPMAPCOUNT, so the count alone decides; 0 means one level.
        int maxMips = 1 + (31 - System.Numerics.BitOperations.LeadingZeroCount((uint)Math.Max(width, Math.Max(height, depth))));
        if (mipField > maxMips)
            throw new MalformedFileException(
                $"The DDS file declares {mipField} mip levels; a {width}x{height}x{depth} texture has at most {maxMips}."
            );
        int mips = (int)Math.Max(1, mipField);

        long perFace = 0;
        for (int mip = 0; mip < mips; mip++)
            perFace += Math.Max(1, depth >> mip);
        long count = perFace * faces.Length * arraySize;
        if (count > limits.MaxFrames)
            throw new ImageLimitExceededException(
                $"The DDS file holds {count} sub-images; the limit is {limits.MaxFrames} frames."
            );

        int dataOffset = dx10 ? Dx10HeaderBytes : HeaderBytes;
        var subImages = new DdsSubImage[count];
        long[] offsets = new long[count];
        long position = dataOffset;
        int frame = 0;
        for (int item = 0; item < arraySize; item++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (int face in faces)
            {
                for (int mip = 0; mip < mips; mip++)
                {
                    int w = Math.Max(1, width >> mip);
                    int h = Math.Max(1, height >> mip);
                    long rowBytes = format.RowBytes(w);
                    int rows = format.StoredRows(h);
                    for (int slice = 0; slice < Math.Max(1, depth >> mip); slice++)
                    {
                        subImages[frame] = new DdsSubImage(frame, item, face, mip, slice, w, h);
                        offsets[frame] = position;
                        if (rowBytes > (source.Length - position) / rows)
                            throw new MalformedFileException(
                                $"The DDS pixel data is truncated: the file is {source.Length} bytes and sub-image {frame} needs {rows} rows of {rowBytes} bytes at {position}."
                            );
                        position += rowBytes * rows;
                        frame++;
                    }
                }
            }
        }
        var texture = new DdsTextureInfo
        {
            FormatName = format.Name,
            IsBlockCompressed = format.IsBlockCompressed,
            IsSrgb = format.IsSrgb,
            HasDx10Header = dx10,
            Dimension = dimension,
            Width = width,
            Height = height,
            Depth = depth,
            MipCount = mips,
            FaceCount = faces.Length,
            ArraySize = arraySize,
            SubImages = subImages,
        };
        return new DdsLayout(format, texture, offsets, dataOffset);
    }

    public long SizeOf(int frame)
    {
        DdsSubImage sub = Texture.SubImages[frame];
        return Format.RowBytes(sub.Width) * Format.StoredRows(sub.Height);
    }

    private static uint U32(ReadOnlySpan<byte> header, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(header[offset..]);

    private static int Dimension(uint value, string name)
    {
        if (value is 0 or > int.MaxValue)
            throw new MalformedFileException($"The DDS {name} {value} is not valid.");
        return (int)value;
    }
}
