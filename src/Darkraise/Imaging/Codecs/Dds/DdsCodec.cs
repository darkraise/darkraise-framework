using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Dds;

/// <summary>
/// The DDS codec: identifies, decodes and encodes DirectDraw Surface textures. Every sub-image (each mip level, cube
/// face, array item and volume slice) is a frame, in the file's order, decoded at its own size; <see cref="Describe"/> says which
/// frame is which. Block formats BC1 to BC7 and the common uncompressed DXGI and legacy formats are read; anything else
/// fails with <see cref="UnsupportedFormatException"/>. It encodes uncompressed RGBA8 and BGRA8 and block-compressed BC1,
/// BC3, BC4, BC5 and BC7 with <see cref="DdsEncoderOptions"/>; <see cref="DdsEncoder"/> is the same encoder without a
/// registry.
/// </summary>
/// <remarks>
/// Output formats: BC1, BC2, BC3, BC7 and 8-bit colour as <see cref="PixelFormat.Rgba8"/> (B8G8R8A8 as
/// <see cref="PixelFormat.Bgra8"/>), one-channel formats and BC4 as grey, two-channel formats and BC5 as RGB with blue 0,
/// 16-bit formats as 16-bit, and half, float and BC6H formats as <see cref="PixelFormat.RgbaHalf"/> or
/// <see cref="PixelFormat.RgbaFloat"/>. Signed BC4 and BC5 values are shifted by 128 into 0-255. A
/// <see cref="DecodeRequest.TargetSize"/> picks the smallest mip level of the requested sub-image's chain that still
/// covers it, except in a volume.
/// </remarks>
public sealed class DdsCodec : IImageCodec
{
    /// <summary>Creates the codec; it holds no state.</summary>
    public DdsCodec() { }

    private const int BandBytes = 4 << 20;

    private static readonly ImageFormatInfo Info = new("dds", "DDS", ["image/vnd-ms.dds"], [".dds"]);

    private static readonly PixelFormat[] Encoded = [PixelFormat.Rgba8, PixelFormat.Bgra8, PixelFormat.Rgb8, PixelFormat.Gray8];

    /// <inheritdoc />
    public ImageFormatInfo Format => Info;

    /// <inheritdoc />
    public CodecCapabilities Capabilities =>
        CodecCapabilities.Decode
        | CodecCapabilities.Encode
        | CodecCapabilities.MultiFrameDecode
        | CodecCapabilities.MultiFrameEncode;

    /// <inheritdoc />
    public IReadOnlyList<PixelFormat> EncodeFormats => Encoded;

    /// <inheritdoc />
    public MetadataSupport MetadataSupport => MetadataSupport.None;

    /// <inheritdoc />
    public int SniffLength => 8;

    /// <inheritdoc />
    public bool Sniff(ReadOnlySpan<byte> header) => DdsLayout.HasSignature(header);

    /// <summary>Reads what a DDS file holds, its format and every sub-image, without decoding pixels.</summary>
    /// <param name="source">The DDS file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The texture's description.</returns>
    /// <exception cref="FileFormatException">The file is not a readable DDS file, or passes a limit.</exception>
    public static DdsTextureInfo Describe(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        return DdsLayout.Read(source, limits, cancellationToken).Texture;
    }

    /// <inheritdoc />
    public ImageInfo Identify(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(limits);
        cancellationToken.ThrowIfCancellationRequested();
        return InfoOf(DdsLayout.Read(source, limits, cancellationToken));
    }

    /// <inheritdoc />
    public ImageInfo Decode(IByteSource source, DecodeRequest request, IPixelSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        cancellationToken.ThrowIfCancellationRequested();
        DdsLayout layout = DdsLayout.Read(source, request.Limits, cancellationToken);
        IReadOnlyList<DdsSubImage> subImages = layout.Texture.SubImages;
        ArgumentOutOfRangeException.ThrowIfNegative(request.Frame);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(request.Frame, subImages.Count);

        DdsSubImage sub = subImages[PickFrame(layout.Texture, request.Frame, request.TargetSize)];
        DecodeSubImage(source, layout, sub, request.Limits, sink, cancellationToken);
        return InfoOf(layout);
    }

    private static void DecodeSubImage(
        IByteSource source,
        DdsLayout layout,
        DdsSubImage sub,
        DecodeLimits limits,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        DdsFormat format = layout.Format;
        int outPixelBytes = format.Output.BytesPerPixel(0);
        long outBytes = (long)sub.Width * sub.Height * outPixelBytes;
        if (outBytes > limits.MaxDecompressedBytes)
            throw new ImageLimitExceededException(
                $"The DDS sub-image decodes to {outBytes} bytes; the limit is {limits.MaxDecompressedBytes}."
            );

        sink.Begin(
            new ImageHeader(new SizeI(sub.Width, sub.Height), format.Output, 1, null, new RectI(0, 0, sub.Width, sub.Height))
        );
        long offset = layout.Offsets[sub.Frame];
        if (format.IsBlockCompressed)
            DecodeBlocks(source, offset, format, sub, sink, cancellationToken);
        else
            DecodePixels(source, offset, format, sub, sink, cancellationToken);
    }

    /// <summary>
    /// Decodes the sub-images from <see cref="DecodeRequest.Frame"/> onwards, in file order, each at its own size and with
    /// a zero delay: they are a texture's levels, faces and slices, not an animation. A region is in each sub-image's own
    /// coordinates, and the target size is not used. A sink that declines a frame ends the decode there.
    /// </summary>
    /// <inheritdoc />
    /// <exception cref="ArgumentOutOfRangeException">
    /// The first frame does not exist, or the region misses a sub-image, as it may miss a small mip level; the ones before
    /// it were delivered.
    /// </exception>
    public ImageInfo DecodeFrames(IByteSource source, DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        request.RefuseRegionWithTargetSize();
        cancellationToken.ThrowIfCancellationRequested();
        DdsLayout layout = DdsLayout.Read(source, request.Limits, cancellationToken);
        IReadOnlyList<DdsSubImage> subImages = layout.Texture.SubImages;
        int count = subImages.Count;
        ArgumentOutOfRangeException.ThrowIfNegative(request.Frame);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(request.Frame, count);
        for (int frame = request.Frame; frame < count; frame++)
        {
            DdsSubImage sub = subImages[frame];
            var whole = new RectI(0, 0, sub.Width, sub.Height);
            RectI extent = request.Region is { } region ? RectI.Intersect(region, whole) : whole;
            if (extent.IsEmpty)
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    $"The region {request.Region} misses DDS sub-image {frame}, which is {sub.Width}x{sub.Height}."
                );
            if (sink.BeginFrame(frame, TimeSpan.Zero) is not { } pixels)
                break;
            DecodeSubImage(
                source,
                layout,
                sub,
                request.Limits,
                extent == whole ? pixels : new CroppingSink(pixels, extent),
                cancellationToken
            );
        }
        return InfoOf(layout);
    }

    /// <summary>
    /// Encodes <paramref name="frames"/> as one DDS texture. <paramref name="options"/> is a
    /// <see cref="DdsEncoderOptions"/>; any other options encode with its defaults (BC7, linear, no mip levels). One
    /// frame is a 2D texture; several are the items of a texture array, the faces of a cube map or a supplied mip
    /// chain, as <see cref="DdsEncoderOptions.Layout"/> says. Each frame is encoded before the next one is asked for,
    /// and nothing is written when the encode is refused or cancelled. DDS has no place for
    /// <see cref="PixelBuffer.Orientation"/>: the pixels are stored as they are held.
    /// </summary>
    /// <inheritdoc />
    /// <exception cref="ArgumentException">
    /// There is no frame, a frame is outside <see cref="EncodeFormats"/>, the frames' sizes do not fit the layout, the
    /// options do not fit together, or the file would pass 2 GiB.
    /// </exception>
    public void Encode(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        EncoderOptions options,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(options);
        var writer = new DdsWriter(options as DdsEncoderOptions ?? new DdsEncoderOptions());
        foreach (EncodeFrame frame in frames)
        {
            PixelFormat input = frame.Buffer.Format;
            if (Array.IndexOf(Encoded, input) < 0)
                throw new ArgumentException($"DDS encodes {string.Join(", ", Encoded)}, not {input}.", nameof(frames));
            writer.Add(frame.Buffer, cancellationToken);
        }
        writer.Finish(output, cancellationToken);
    }

    private static ImageInfo InfoOf(DdsLayout layout) =>
        new()
        {
            FormatId = Info.Id,
            Width = layout.Texture.Width,
            Height = layout.Texture.Height,
            PixelFormat = layout.Format.Output,
            BitsPerSample = layout.Format.BitsPerSample,
            FrameCount = layout.Texture.SubImages.Count,
        };

    // The smallest mip level, at the same item, face and slice, that still covers the target size.
    private static int PickFrame(DdsTextureInfo texture, int frame, SizeI? target)
    {
        if (target is not { } size || texture.Dimension == DdsDimension.Texture3D)
            return frame;
        DdsSubImage sub = texture.SubImages[frame];
        while (
            texture.Find(sub.Item, sub.Face, sub.Mip + 1, 0) is { } next && next.Width >= size.Width && next.Height >= size.Height
        )
            sub = next;
        return sub.Frame;
    }

    private static void Read(IByteSource source, long offset, Span<byte> buffer)
    {
        if (source.ReadAt(offset, buffer) != buffer.Length)
            throw new MalformedFileException("The DDS pixel data is truncated.");
    }

    // The least that one band holds: a stored row and the output rows it decodes to.
    private static void CheckBand(DdsSubImage sub, long storedBytes, long outputBytes)
    {
        if (Math.Max(storedBytes, outputBytes) > Array.MaxLength)
            throw new ImageLimitExceededException(
                $"A row of DDS sub-image {sub.Frame}, {sub.Width} pixels wide, needs {Math.Max(storedBytes, outputBytes)} bytes; the limit is {Array.MaxLength}."
            );
    }

    private static void DecodeBlocks(
        IByteSource source,
        long offset,
        DdsFormat format,
        DdsSubImage sub,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        int blocksWide = (int)((sub.Width + 3L) / 4);
        int blockRows = format.StoredRows(sub.Height);
        int pixelBytes = format.Output.BytesPerPixel(0);
        CheckBand(sub, format.RowBytes(sub.Width), blocksWide * 16L * pixelBytes);
        int blockRowBytes = (int)format.RowBytes(sub.Width);
        int pitch = blocksWide * 4 * pixelBytes;
        int rowsPerBand = Math.Clamp(BandBytes / Math.Max(blockRowBytes, pitch * 4), 1, blockRows);

        byte[] input = CodecBuffers.Rent(rowsPerBand * blockRowBytes);
        byte[] band = CodecBuffers.Rent(rowsPerBand * 4 * pitch);
        try
        {
            // BC5 writes red and green only: blue stays 0, or 128 (the shifted zero) for signed blocks, as Pillow does.
            band.AsSpan(0, rowsPerBand * 4 * pitch)
                .Fill(format.Encoding == DdsEncoding.Bc5 && format.Signed ? (byte)128 : (byte)0);
            for (int first = 0; first < blockRows; first += rowsPerBand)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(rowsPerBand, blockRows - first);
                Span<byte> blocks = input.AsSpan(0, count * blockRowBytes);
                Read(source, offset + ((long)first * blockRowBytes), blocks);
                for (int row = 0; row < count; row++)
                {
                    for (int bx = 0; bx < blocksWide; bx++)
                    {
                        ReadOnlySpan<byte> block = blocks.Slice(
                            (row * blockRowBytes) + (bx * format.BlockBytes),
                            format.BlockBytes
                        );
                        Span<byte> target = band.AsSpan((row * 4 * pitch) + (bx * 4 * pixelBytes));
                        DecodeBlock(format, block, target, pitch);
                    }
                }
                int y = first * 4;
                int rows = Math.Min(count * 4, sub.Height - y);
                sink.WriteRows(0, y, rows, band.AsSpan(0, rows * pitch), pitch);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
            CodecBuffers.Return(input);
        }
    }

    private static void DecodeBlock(DdsFormat format, ReadOnlySpan<byte> block, Span<byte> target, int pitch)
    {
        switch (format.Encoding)
        {
            case DdsEncoding.Bc1:
                BcBlocks.DecodeColour(block, target, pitch, alwaysFourColours: false);
                break;
            case DdsEncoding.Bc2:
                BcBlocks.DecodeColour(block[8..], target, pitch, alwaysFourColours: true);
                BcBlocks.DecodeExplicitAlpha(block, target, pitch);
                break;
            case DdsEncoding.Bc3:
                BcBlocks.DecodeColour(block[8..], target, pitch, alwaysFourColours: true);
                BcBlocks.DecodeInterpolated(block, target, pitch, 4, 3, signed: false);
                break;
            case DdsEncoding.Bc4:
                BcBlocks.DecodeInterpolated(block, target, pitch, 1, 0, format.Signed);
                break;
            case DdsEncoding.Bc5:
                BcBlocks.DecodeInterpolated(block, target, pitch, 3, 0, format.Signed);
                BcBlocks.DecodeInterpolated(block[8..], target, pitch, 3, 1, format.Signed);
                break;
            case DdsEncoding.Bc6h:
                Bptc.DecodeBc6h(block, target, pitch, format.Signed);
                break;
            default:
                Bptc.DecodeBc7(block, target, pitch);
                break;
        }
    }

    private static void DecodePixels(
        IByteSource source,
        long offset,
        DdsFormat format,
        DdsSubImage sub,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        CheckBand(sub, format.RowBytes(sub.Width), (long)sub.Width * format.Output.BytesPerPixel(0));
        int rowBytes = (int)format.RowBytes(sub.Width);
        int outStride = sub.Width * format.Output.BytesPerPixel(0);
        int rowsPerBand = Math.Clamp(BandBytes / Math.Max(rowBytes, outStride), 1, sub.Height);
        bool copy = format.Kind == DdsPixelKind.Copy;
        byte[] input = CodecBuffers.Rent(rowsPerBand * rowBytes);
        byte[]? output = copy ? null : CodecBuffers.Rent(rowsPerBand * outStride);
        try
        {
            for (int y = 0; y < sub.Height; y += rowsPerBand)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int rows = Math.Min(rowsPerBand, sub.Height - y);
                Span<byte> stored = input.AsSpan(0, rows * rowBytes);
                Read(source, offset + ((long)y * rowBytes), stored);
                if (copy)
                {
                    sink.WriteRows(0, y, rows, stored, rowBytes);
                    continue;
                }
                for (int row = 0; row < rows; row++)
                    ConvertRow(
                        format,
                        stored.Slice(row * rowBytes, rowBytes),
                        output.AsSpan(row * outStride, outStride),
                        sub.Width
                    );
                sink.WriteRows(0, y, rows, output.AsSpan(0, rows * outStride), outStride);
            }
        }
        finally
        {
            if (output is not null)
                CodecBuffers.Return(output);
            CodecBuffers.Return(input);
        }
    }

    private const ushort HalfOne = 0x3C00;

    private static void ConvertRow(DdsFormat format, ReadOnlySpan<byte> source, Span<byte> target, int width)
    {
        switch (format.Kind)
        {
            case DdsPixelKind.OpaqueBgrx8:
                source[..(width * 4)].CopyTo(target);
                for (int x = 0; x < width; x++)
                    target[(x * 4) + 3] = 255;
                break;
            case DdsPixelKind.B5G6R5:
                for (int x = 0; x < width; x++)
                {
                    int v = BinaryPrimitives.ReadUInt16LittleEndian(source[(x * 2)..]);
                    WriteRgba(target, x, Widen(v >> 11, 5), Widen((v >> 5) & 0x3F, 6), Widen(v & 0x1F, 5), 255);
                }
                break;
            case DdsPixelKind.B5G5R5A1:
                for (int x = 0; x < width; x++)
                {
                    int v = BinaryPrimitives.ReadUInt16LittleEndian(source[(x * 2)..]);
                    WriteRgba(
                        target,
                        x,
                        Widen((v >> 10) & 0x1F, 5),
                        Widen((v >> 5) & 0x1F, 5),
                        Widen(v & 0x1F, 5),
                        (v >> 15) * 255
                    );
                }
                break;
            case DdsPixelKind.B4G4R4A4:
                for (int x = 0; x < width; x++)
                {
                    int v = BinaryPrimitives.ReadUInt16LittleEndian(source[(x * 2)..]);
                    WriteRgba(target, x, ((v >> 8) & 0xF) * 17, ((v >> 4) & 0xF) * 17, (v & 0xF) * 17, (v >> 12) * 17);
                }
                break;
            case DdsPixelKind.R10G10B10A2:
            {
                Span<ushort> output = MemoryMarshal.Cast<byte, ushort>(target);
                for (int x = 0; x < width; x++)
                {
                    uint v = BinaryPrimitives.ReadUInt32LittleEndian(source[(x * 4)..]);
                    output[x * 4] = Widen16((int)(v & 0x3FF));
                    output[(x * 4) + 1] = Widen16((int)((v >> 10) & 0x3FF));
                    output[(x * 4) + 2] = Widen16((int)((v >> 20) & 0x3FF));
                    output[(x * 4) + 3] = (ushort)((v >> 30) * 0x5555);
                }
                break;
            }
            case DdsPixelKind.Alpha8:
                for (int x = 0; x < width; x++)
                    WriteRgba(target, x, 0, 0, 0, source[x]);
                break;
            case DdsPixelKind.Two8:
                for (int x = 0; x < width; x++)
                {
                    target[x * 3] = source[x * 2];
                    target[(x * 3) + 1] = source[(x * 2) + 1];
                    target[(x * 3) + 2] = 0;
                }
                break;
            case DdsPixelKind.Two16:
                for (int x = 0; x < width; x++)
                {
                    source.Slice(x * 4, 4).CopyTo(target[(x * 6)..]);
                    target[(x * 6) + 4] = 0;
                    target[(x * 6) + 5] = 0;
                }
                break;
            case DdsPixelKind.HalfGrey:
            case DdsPixelKind.HalfTwo:
            {
                ReadOnlySpan<ushort> input = MemoryMarshal.Cast<byte, ushort>(source);
                Span<ushort> output = MemoryMarshal.Cast<byte, ushort>(target);
                bool grey = format.Kind == DdsPixelKind.HalfGrey;
                for (int x = 0; x < width; x++)
                {
                    ushort r = input[grey ? x : x * 2];
                    output[x * 4] = r;
                    output[(x * 4) + 1] = grey ? r : input[(x * 2) + 1];
                    output[(x * 4) + 2] = grey ? r : (ushort)0;
                    output[(x * 4) + 3] = HalfOne;
                }
                break;
            }
            case DdsPixelKind.FloatGrey:
            case DdsPixelKind.FloatTwo:
            case DdsPixelKind.FloatThree:
            {
                ReadOnlySpan<float> input = MemoryMarshal.Cast<byte, float>(source);
                Span<float> output = MemoryMarshal.Cast<byte, float>(target);
                int channels = format.Kind switch
                {
                    DdsPixelKind.FloatGrey => 1,
                    DdsPixelKind.FloatTwo => 2,
                    _ => 3,
                };
                for (int x = 0; x < width; x++)
                {
                    float r = input[x * channels];
                    output[x * 4] = r;
                    output[(x * 4) + 1] = channels == 1 ? r : input[(x * channels) + 1];
                    output[(x * 4) + 2] = channels switch
                    {
                        1 => r,
                        2 => 0f,
                        _ => input[(x * channels) + 2],
                    };
                    output[(x * 4) + 3] = 1f;
                }
                break;
            }
            default:
                ConvertMasked(format, source, target, width);
                break;
        }
    }

    private static void ConvertMasked(DdsFormat format, ReadOnlySpan<byte> source, Span<byte> target, int width)
    {
        int pixelBytes = format.BitsPerPixel / 8;
        DdsMasks masks = format.Masks;
        var red = new MaskChannel(masks.Red);
        var green = new MaskChannel(masks.Green);
        var blue = new MaskChannel(masks.Blue);
        var alpha = new MaskChannel(masks.Alpha);
        int outBytes = format.Output.BytesPerPixel(0);
        for (int x = 0; x < width; x++)
        {
            uint v = 0;
            for (int i = 0; i < pixelBytes; i++)
                v |= (uint)source[(x * pixelBytes) + i] << (8 * i);
            Span<byte> pixel = target.Slice(x * outBytes, outBytes);
            switch (outBytes)
            {
                case 1:
                    pixel[0] = red.Read(v, 0);
                    break;
                case 2:
                    pixel[0] = red.Read(v, 0);
                    pixel[1] = alpha.Read(v, 255);
                    break;
                default:
                    pixel[0] = red.Read(v, 0);
                    pixel[1] = green.Read(v, 0);
                    pixel[2] = blue.Read(v, 0);
                    pixel[3] = alpha.Read(v, 255);
                    break;
            }
        }
    }

    // One channel of a legacy bit-mask format, scaled to 8 bits with rounding.
    private readonly struct MaskChannel
    {
        private readonly uint _mask;
        private readonly int _shift;
        private readonly uint _max;

        public MaskChannel(uint mask)
        {
            _mask = mask;
            _shift = mask == 0 ? 0 : System.Numerics.BitOperations.TrailingZeroCount(mask);
            _max = mask >> _shift;
        }

        public byte Read(uint pixel, byte absent)
        {
            if (_mask == 0)
                return absent;
            ulong value = (pixel & _mask) >> _shift;
            return (byte)(((value * 255) + (_max / 2)) / _max);
        }
    }

    private static int Widen(int value, int bits) => (value << (8 - bits)) | (value >> ((2 * bits) - 8));

    private static ushort Widen16(int value10) => (ushort)((value10 << 6) | (value10 >> 4));

    private static void WriteRgba(Span<byte> target, int x, int r, int g, int b, int a)
    {
        target[x * 4] = (byte)r;
        target[(x * 4) + 1] = (byte)g;
        target[(x * 4) + 2] = (byte)b;
        target[(x * 4) + 3] = (byte)a;
    }
}
