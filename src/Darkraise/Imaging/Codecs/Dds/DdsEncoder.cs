using System.Buffers.Binary;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Dds;

/// <summary>
/// Writes DDS textures: uncompressed RGBA8 and BGRA8 and block-compressed BC1, BC3, BC4, BC5 and BC7, linear or sRGB,
/// with generated or supplied mip levels, as a 2D texture, a texture array or a cube map. <see cref="DdsCodec"/>
/// encodes through the same code; this class is the direct way in, and takes pixels in any interleaved gray or RGB
/// format.
/// </summary>
public static class DdsEncoder
{
    /// <summary>Encodes one image as a 2D texture.</summary>
    /// <param name="image">The image, in any interleaved gray or RGB format; it is converted to 8-bit RGBA.</param>
    /// <param name="output">Receives the DDS file; nothing is written when the encode is refused or cancelled.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the encode.</param>
    /// <exception cref="ArgumentException">The options do not fit together, or the file would pass 2 GiB.</exception>
    /// <exception cref="NotSupportedException">The image's format is planar or otherwise unreadable.</exception>
    public static void Encode(
        PixelBuffer image,
        Stream output,
        DdsEncoderOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(image);
        Encode([image], output, options, cancellationToken);
    }

    /// <summary>
    /// Encodes several frames as one texture: the items of an array, the faces of a cube map or a supplied mip chain,
    /// as <see cref="DdsEncoderOptions.Layout"/> says.
    /// </summary>
    /// <param name="frames">The frames, each in any interleaved gray or RGB format.</param>
    /// <param name="output">Receives the DDS file; nothing is written when the encode is refused or cancelled.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <param name="cancellationToken">Cancels the encode.</param>
    /// <exception cref="ArgumentException">
    /// There is no frame, the frames' sizes do not fit the layout, the options do not fit together, a frame has more than
    /// 536 million pixels, or the file would pass 2 GiB.
    /// </exception>
    /// <exception cref="NotSupportedException">A frame's format is planar or otherwise unreadable.</exception>
    public static void Encode(
        IReadOnlyList<PixelBuffer> frames,
        Stream output,
        DdsEncoderOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(frames);
        ArgumentNullException.ThrowIfNull(output);
        var writer = new DdsWriter(options ?? new DdsEncoderOptions());
        foreach (PixelBuffer frame in frames)
            writer.Add(frame ?? throw new ArgumentException("A frame is null.", nameof(frames)), cancellationToken);
        writer.Finish(output, cancellationToken);
    }

    /// <summary>
    /// Encodes one image to the bytes of one surface, with no header and no mip levels: rows of 4x4 blocks for a block
    /// format, rows of pixels otherwise. This is what a GPU upload or another container takes.
    /// </summary>
    /// <param name="image">The image, in any interleaved gray or RGB format.</param>
    /// <param name="options">The format, quality and alpha handling, or null for the defaults; the rest is ignored.</param>
    /// <param name="cancellationToken">Cancels the encode.</param>
    /// <returns>The surface's bytes.</returns>
    /// <exception cref="ArgumentException">
    /// The surface would pass 2 GiB, or the image has more than 536 million pixels, whose 8-bit RGBA form would.
    /// </exception>
    /// <exception cref="NotSupportedException">The image's format is planar or otherwise unreadable.</exception>
    public static byte[] EncodeSurface(
        PixelBuffer image,
        DdsEncoderOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(image);
        options ??= new DdsEncoderOptions();
        DdsWriter.CheckOptions(options);
        DdsWriter.CheckFrame(image);
        DdsWriter.RgbaBytes(image.Width, image.Height);
        long size = DdsWriter.SurfaceBytes(options.Format, image.Width, image.Height);
        if (size > Array.MaxLength)
            throw new ArgumentException($"A {image.Width}x{image.Height} surface is too large to encode.", nameof(image));
        byte[] surface = new byte[size];
        DdsWriter.EncodeSurface(image, options, surface, cancellationToken);
        return surface;
    }
}

// Collects a DDS file frame by frame: each frame is encoded when it is added, so its buffer is free again afterwards,
// and the header is written once the last frame says what the texture is.
internal sealed class DdsWriter
{
    private const int ParallelBlocks = 256;

    private readonly DdsEncoderOptions _options;
    private readonly DdsEncoderOptions _levelOptions;
    private readonly bool _multiplies;
    private readonly List<byte[]> _chunks = [];
    private int _width;
    private int _height;
    private int _lastWidth;
    private int _lastHeight;
    private int _frames;
    private int _mips = 1;
    private long _bytes;

    // Premultiplied frames hold colour that is multiplied by alpha already, whatever their pixel format says.
    public DdsWriter(DdsEncoderOptions options, bool premultipliedFrames = false)
    {
        ArgumentNullException.ThrowIfNull(options);
        CheckOptions(options);
        _options = options;
        // The colour is multiplied once, before the levels are filtered, so that a level is the average of the level
        // above as it is stored.
        bool isPremultiplied = options.Alpha == DdsAlphaHandling.Premultiplied;
        _multiplies = isPremultiplied && !premultipliedFrames;
        _levelOptions = isPremultiplied ? options with { Alpha = DdsAlphaHandling.Straight } : options;
    }

    public static void CheckOptions(DdsEncoderOptions options)
    {
        if (!Enum.IsDefined(options.Format))
            throw new ArgumentException($"The DDS format {options.Format} is not known.", nameof(options));
        if (!Enum.IsDefined(options.Mipmaps) || !Enum.IsDefined(options.Quality) || !Enum.IsDefined(options.Alpha))
            throw new ArgumentException("A DDS encoder option holds an unknown value.", nameof(options));
        if (!Enum.IsDefined(options.Layout))
            throw new ArgumentException($"The DDS frame layout {options.Layout} is not known.", nameof(options));
        if (options.MipCount < 1)
            throw new ArgumentException("The DDS mip count is at least 1.", nameof(options));
        if (options.LegacyHeader && options.Format == DdsTextureFormat.Bc7)
            throw new ArgumentException("BC7 needs the DX10 header; a legacy header cannot name it.", nameof(options));
    }

    public static void CheckFrame(PixelBuffer frame)
    {
        if (!PixelConverter.CanConvert(frame.Format, PixelFormat.Rgba8))
            throw new NotSupportedException($"The DDS encoder reads interleaved gray, RGB and CMYK formats, not {frame.Format}.");
    }

    // The size of an image as the 8-bit RGBA every format is encoded from.
    public static int RgbaBytes(int width, int height)
    {
        long bytes = (long)width * height * 4;
        return bytes <= Array.MaxLength
            ? (int)bytes
            : throw new ArgumentException(
                $"A {width}x{height} image is too large to encode: it has more than {Array.MaxLength / 4} pixels."
            );
    }

    public static bool IsBlockFormat(DdsTextureFormat format) => format is not (DdsTextureFormat.Rgba8 or DdsTextureFormat.Bgra8);

    private static int BlockBytes(DdsTextureFormat format) => format is DdsTextureFormat.Bc1 or DdsTextureFormat.Bc4 ? 8 : 16;

    public static long SurfaceBytes(DdsTextureFormat format, int width, int height) =>
        IsBlockFormat(format) ? (long)((width + 3) / 4) * ((height + 3) / 4) * BlockBytes(format) : (long)width * height * 4;

    public void Add(PixelBuffer frame, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(frame);
        cancellationToken.ThrowIfCancellationRequested();
        CheckFrame(frame);
        int width = frame.Width;
        int height = frame.Height;
        DdsFrameLayout layout = _options.Layout;
        if (_frames == 0)
        {
            if (layout == DdsFrameLayout.CubeFaces && width != height)
                throw new ArgumentException($"A cube face is square; the first frame is {width}x{height}.", nameof(frame));
            _width = width;
            _height = height;
            _mips =
                layout == DdsFrameLayout.MipLevels
                    ? 1
                    : _options.Mipmaps switch
                    {
                        DdsMipmaps.None => 1,
                        DdsMipmaps.Full => LevelCount(width, height),
                        _ => Math.Min(_options.MipCount, LevelCount(width, height)),
                    };
        }
        else if (layout == DdsFrameLayout.MipLevels)
        {
            int wantWidth = Math.Max(1, _lastWidth / 2);
            int wantHeight = Math.Max(1, _lastHeight / 2);
            if (_lastWidth == 1 && _lastHeight == 1)
                throw new ArgumentException("The mip chain goes on past its 1x1 level.", nameof(frame));
            if (width != wantWidth || height != wantHeight)
                throw new ArgumentException(
                    $"Mip level {_frames} is {width}x{height}; half of the level before is {wantWidth}x{wantHeight}.",
                    nameof(frame)
                );
        }
        else
        {
            if (_options.LegacyHeader && layout == DdsFrameLayout.ArrayItems)
                throw new ArgumentException("A texture array needs the DX10 header.", nameof(frame));
            if (width != _width || height != _height)
                throw new ArgumentException(
                    $"Frame {_frames} is {width}x{height}; the first frame is {_width}x{_height}.",
                    nameof(frame)
                );
        }
        int rgbaBytes = RgbaBytes(width, height);
        _lastWidth = width;
        _lastHeight = height;

        // The level in hand as 8-bit RGBA: each further level is filtered from it. Only the multiplication by alpha is
        // done here; the other alpha handling changes what is stored of a level, not what the next one is made from.
        byte[] level = CodecBuffers.Rent(rgbaBytes);
        try
        {
            ReadRgba(frame, level, cancellationToken);
            if (_multiplies)
                ApplyAlpha(level.AsSpan(0, rgbaBytes), DdsAlphaHandling.Premultiplied, 0);
            bool linear = _options.Srgb && _options.Format is not (DdsTextureFormat.Bc4 or DdsTextureFormat.Bc5);
            for (int mip = 0; ; mip++)
            {
                AddSurface(level, width, height, cancellationToken);
                if (mip + 1 == _mips)
                    break;
                int nextWidth = Math.Max(1, width / 2);
                int nextHeight = Math.Max(1, height / 2);
                byte[] next = CodecBuffers.Rent(nextWidth * nextHeight * 4);
                DdsMips.Halve(level, width, height, next, nextWidth, nextHeight, linear);
                CodecBuffers.Return(level);
                level = next;
                width = nextWidth;
                height = nextHeight;
            }
        }
        finally
        {
            CodecBuffers.Return(level);
        }
        _frames++;
    }

    public static int LevelCount(int width, int height) =>
        1 + (31 - System.Numerics.BitOperations.LeadingZeroCount((uint)Math.Max(width, height)));

    private void AddSurface(byte[] rgba, int width, int height, CancellationToken cancellationToken)
    {
        long size = SurfaceBytes(_options.Format, width, height);
        _bytes += size;
        if (_bytes + DdsLayout.Dx10HeaderBytes > int.MaxValue)
            throw new ArgumentException("The DDS file would pass 2 GiB.", nameof(rgba));
        byte[] chunk = new byte[size];
        EncodePixels(rgba, width, height, _levelOptions, chunk, cancellationToken);
        _chunks.Add(chunk);
    }

    public void Finish(Stream output, CancellationToken cancellationToken)
    {
        if (_frames == 0)
            throw new ArgumentException("There is no frame to encode.");
        bool cube = _options.Layout == DdsFrameLayout.CubeFaces;
        int items = 1;
        int mips = _mips;
        switch (_options.Layout)
        {
            case DdsFrameLayout.MipLevels:
                mips = _frames;
                break;
            case DdsFrameLayout.CubeFaces:
                if (_frames % 6 != 0)
                    throw new ArgumentException($"A cube map has six faces; {_frames} frames were given.");
                items = _frames / 6;
                if (items > 1 && _options.LegacyHeader)
                    throw new ArgumentException("A cube map array needs the DX10 header.");
                break;
            default:
                items = _frames;
                break;
        }

        byte[] header = new byte[_options.LegacyHeader ? DdsLayout.HeaderBytes : DdsLayout.Dx10HeaderBytes];
        WriteHeader(header, mips, items, cube);
        cancellationToken.ThrowIfCancellationRequested();
        output.Write(header, 0, header.Length);
        foreach (byte[] chunk in _chunks)
            output.Write(chunk, 0, chunk.Length);
    }

    private void WriteHeader(Span<byte> header, int mips, int items, bool cube)
    {
        DdsTextureFormat format = _options.Format;
        bool block = IsBlockFormat(format);
        "DDS "u8.CopyTo(header);
        U32(header, 4, 124);
        // CAPS | HEIGHT | WIDTH | PIXELFORMAT, then MIPMAPCOUNT, then LINEARSIZE for blocks or PITCH for pixels.
        U32(header, 8, 0x1007u | (mips > 1 ? 0x20000u : 0) | (block ? 0x80000u : 0x8u));
        U32(header, 12, (uint)_height);
        U32(header, 16, (uint)_width);
        U32(header, 20, block ? (uint)SurfaceBytes(format, _width, _height) : (uint)_width * 4);
        U32(header, 28, (uint)mips);
        U32(header, 76, 32);
        // TEXTURE, then COMPLEX and MIPMAP for a chain, COMPLEX for a cube.
        U32(header, 108, 0x1000u | (mips > 1 ? 0x400008u : 0) | (cube ? 0x8u : 0));
        if (cube)
            U32(header, 112, 0xFE00);

        if (_options.LegacyHeader)
        {
            if (block)
            {
                U32(header, 80, 0x4);
                (
                    format switch
                    {
                        DdsTextureFormat.Bc1 => "DXT1"u8,
                        DdsTextureFormat.Bc3 => "DXT5"u8,
                        DdsTextureFormat.Bc4 => "ATI1"u8,
                        _ => "ATI2"u8,
                    }
                ).CopyTo(header[84..]);
            }
            else
            {
                bool bgra = format == DdsTextureFormat.Bgra8;
                // RGB | ALPHAPIXELS, 32 bits, and the four channel masks.
                U32(header, 80, 0x41);
                U32(header, 88, 32);
                U32(header, 92, bgra ? 0x00FF0000u : 0x000000FFu);
                U32(header, 96, 0x0000FF00);
                U32(header, 100, bgra ? 0x000000FFu : 0x00FF0000u);
                U32(header, 104, 0xFF000000);
            }
            return;
        }

        U32(header, 80, 0x4);
        "DX10"u8.CopyTo(header[84..]);
        bool srgb = _options.Srgb;
        uint dxgi = format switch
        {
            DdsTextureFormat.Rgba8 => srgb ? 29u : 28u,
            DdsTextureFormat.Bgra8 => srgb ? 91u : 87u,
            DdsTextureFormat.Bc1 => srgb ? 72u : 71u,
            DdsTextureFormat.Bc3 => srgb ? 78u : 77u,
            DdsTextureFormat.Bc4 => 80u,
            DdsTextureFormat.Bc5 => 83u,
            _ => srgb ? 99u : 98u,
        };
        U32(header, 128, dxgi);
        U32(header, 132, 3);
        U32(header, 136, cube ? 0x4u : 0);
        U32(header, 140, (uint)items);
        // DDS_ALPHA_MODE: straight 1, premultiplied 2, opaque 3.
        U32(
            header,
            144,
            _options.Alpha switch
            {
                DdsAlphaHandling.Premultiplied => 2u,
                DdsAlphaHandling.Opaque => 3u,
                _ => format == DdsTextureFormat.Bc1 && _options.Alpha == DdsAlphaHandling.Straight ? 3u : 1u,
            }
        );
    }

    private static void U32(Span<byte> header, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(header[offset..], value);

    // One surface of a buffer into `target`.
    public static void EncodeSurface(
        PixelBuffer surface,
        DdsEncoderOptions options,
        byte[] target,
        CancellationToken cancellationToken
    )
    {
        byte[] rgba = CodecBuffers.Rent(RgbaBytes(surface.Width, surface.Height));
        try
        {
            ReadRgba(surface, rgba, cancellationToken);
            EncodePixels(rgba, surface.Width, surface.Height, options, target, cancellationToken);
        }
        finally
        {
            CodecBuffers.Return(rgba);
        }
    }

    // One surface into `target`: 8-bit RGBA pixels, the alpha handling applied on the way, stored in the format.
    private static void EncodePixels(
        byte[] rgba,
        int width,
        int height,
        DdsEncoderOptions options,
        byte[] target,
        CancellationToken cancellationToken
    )
    {
        DdsTextureFormat format = options.Format;
        DdsAlphaHandling alpha = options.Alpha;
        int alphaCutoff = options.AlphaCutoff;
        if (!IsBlockFormat(format))
        {
            Span<byte> pixels = target.AsSpan(0, width * height * 4);
            rgba.AsSpan(0, pixels.Length).CopyTo(pixels);
            ApplyAlpha(pixels, alpha, alphaCutoff);
            if (format == DdsTextureFormat.Bgra8)
            {
                for (int i = 0; i < pixels.Length; i += 4)
                    (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            }
            return;
        }

        int blocksWide = (width + 3) / 4;
        int blockRows = (height + 3) / 4;
        int blockBytes = BlockBytes(format);
        DdsQuality quality = options.Quality;
        int refinements = quality switch
        {
            DdsQuality.Fast => 1,
            DdsQuality.Normal => 2,
            _ => 4,
        };
        bool thorough = quality == DdsQuality.Slow;
        int cutoff = alpha == DdsAlphaHandling.Cutout ? 1 : -1;

        void Row(int blockRow)
        {
            Span<byte> block = stackalloc byte[64];
            Span<byte> output = target.AsSpan(blockRow * blocksWide * blockBytes, blocksWide * blockBytes);
            for (int bx = 0; bx < blocksWide; bx++)
            {
                // A block past the right or bottom edge repeats the edge pixels, which costs it no precision.
                for (int py = 0; py < 4; py++)
                {
                    int y = Math.Min((blockRow * 4) + py, height - 1);
                    for (int px = 0; px < 4; px++)
                    {
                        int x = Math.Min((bx * 4) + px, width - 1);
                        rgba.AsSpan(((y * width) + x) * 4, 4).CopyTo(block[(((py * 4) + px) * 4)..]);
                    }
                }
                ApplyAlpha(block, alpha, alphaCutoff);
                Span<byte> encoded = output.Slice(bx * blockBytes, blockBytes);
                switch (format)
                {
                    case DdsTextureFormat.Bc1:
                        // After the cutout alpha is 0 or 255, so any cutoff above 0 tells them apart.
                        BcEncoder.EncodeBc1(block, encoded, refinements, cutoff);
                        break;
                    case DdsTextureFormat.Bc3:
                        BcEncoder.EncodeBc3(block, encoded, refinements, thorough);
                        break;
                    case DdsTextureFormat.Bc4:
                        BcEncoder.EncodeBc4(block, encoded, thorough);
                        break;
                    case DdsTextureFormat.Bc5:
                        BcEncoder.EncodeBc5(block, encoded, thorough);
                        break;
                    default:
                        Bc7Encoder.Encode(block, encoded, quality);
                        break;
                }
            }
        }

        if ((long)blocksWide * blockRows < ParallelBlocks || blockRows < 2)
        {
            for (int row = 0; row < blockRows; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Row(row);
            }
        }
        else
        {
            // Each block row reads the shared pixels and writes only its own blocks, so rows encode in parallel to
            // the bytes a serial encode gives.
            Parallel.For(0, blockRows, new ParallelOptions { CancellationToken = cancellationToken }, Row);
        }
    }

    // The buffer as straight Rgba8 with its colour multiplied by alpha, as a premultiplied texture stores it.
    public static PixelBuffer Premultiply(PixelBuffer surface, CancellationToken cancellationToken)
    {
        CheckFrame(surface);
        byte[] rgba = CodecBuffers.Rent(RgbaBytes(surface.Width, surface.Height));
        try
        {
            ReadRgba(surface, rgba, cancellationToken);
            PixelBuffer result = PixelBuffer.Allocate(surface.Width, surface.Height, PixelFormat.Rgba8);
            int rowBytes = surface.Width * 4;
            for (int y = 0; y < surface.Height; y++)
            {
                Span<byte> row = result.GetRow(0, y)[..rowBytes];
                rgba.AsSpan(y * rowBytes, rowBytes).CopyTo(row);
                ApplyAlpha(row, DdsAlphaHandling.Premultiplied, 0);
            }
            return result;
        }
        finally
        {
            CodecBuffers.Return(rgba);
        }
    }

    private static void ReadRgba(PixelBuffer surface, byte[] rgba, CancellationToken cancellationToken)
    {
        int width = surface.Width;
        int height = surface.Height;
        PixelFormat format = surface.Format;
        for (int y = 0; y < height; y++)
        {
            if ((y & 255) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> source = surface.GetRow(0, y);
            Span<byte> row = rgba.AsSpan(y * width * 4, width * 4);
            if (format == PixelFormat.Rgba8)
                source[..row.Length].CopyTo(row);
            else
                PixelConverter.ConvertRows(format, source, source.Length, PixelFormat.Rgba8, row, row.Length, width, 1);
        }
    }

    private static void ApplyAlpha(Span<byte> rgba, DdsAlphaHandling alpha, int cutoff)
    {
        switch (alpha)
        {
            case DdsAlphaHandling.Opaque:
                for (int i = 3; i < rgba.Length; i += 4)
                    rgba[i] = 255;
                break;
            case DdsAlphaHandling.Cutout:
                for (int i = 3; i < rgba.Length; i += 4)
                    rgba[i] = rgba[i] >= cutoff && rgba[i] > 0 ? (byte)255 : (byte)0;
                break;
            case DdsAlphaHandling.Premultiplied:
                for (int i = 0; i < rgba.Length; i += 4)
                {
                    int a = rgba[i + 3];
                    rgba[i] = (byte)(((rgba[i] * a) + 127) / 255);
                    rgba[i + 1] = (byte)(((rgba[i + 1] * a) + 127) / 255);
                    rgba[i + 2] = (byte)(((rgba[i + 2] * a) + 127) / 255);
                }
                break;
        }
    }
}

// The encoder's own mip filter: a box, each pixel the average of the pixels of the level above that it covers, with
// colour averaged in linear light when asked. The codec module stands alone, so the richer filters of
// Darkraise.Imaging.Textures.MipChain reach a DDS file as supplied levels.
internal static class DdsMips
{
    private static readonly float[] ToLinear = BuildToLinear();

    private static float[] BuildToLinear()
    {
        float[] table = new float[256];
        for (int i = 0; i < 256; i++)
        {
            float e = i / 255f;
            table[i] = e <= 0.04045f ? e / 12.92f : MathF.Pow((e + 0.055f) / 1.055f, 2.4f);
        }
        return table;
    }

    private static byte FromLinear(float l)
    {
        float e = l <= 0.0031308f ? l * 12.92f : (1.055f * MathF.Pow(l, 1f / 2.4f)) - 0.055f;
        return (byte)((Math.Clamp(e, 0f, 1f) * 255f) + 0.5f);
    }

    public static void Halve(byte[] source, int width, int height, byte[] target, int nextWidth, int nextHeight, bool linear)
    {
        float scaleX = width / (float)nextWidth;
        float scaleY = height / (float)nextHeight;
        void Row(int y)
        {
            float top = y * scaleY;
            float bottom = (y + 1) * scaleY;
            int firstY = (int)top;
            int lastY = Math.Min(height - 1, (int)MathF.Ceiling(bottom) - 1);
            for (int x = 0; x < nextWidth; x++)
            {
                float left = x * scaleX;
                float right = (x + 1) * scaleX;
                int firstX = (int)left;
                int lastX = Math.Min(width - 1, (int)MathF.Ceiling(right) - 1);
                float r = 0f,
                    g = 0f,
                    b = 0f,
                    a = 0f,
                    total = 0f;
                for (int sy = firstY; sy <= lastY; sy++)
                {
                    // The share of the source row and column that the output pixel covers.
                    float weightY = MathF.Min(sy + 1, bottom) - MathF.Max(sy, top);
                    for (int sx = firstX; sx <= lastX; sx++)
                    {
                        float weight = weightY * (MathF.Min(sx + 1, right) - MathF.Max(sx, left));
                        int p = ((sy * width) + sx) * 4;
                        if (linear)
                        {
                            r += ToLinear[source[p]] * weight;
                            g += ToLinear[source[p + 1]] * weight;
                            b += ToLinear[source[p + 2]] * weight;
                        }
                        else
                        {
                            r += source[p] * weight;
                            g += source[p + 1] * weight;
                            b += source[p + 2] * weight;
                        }
                        a += source[p + 3] * weight;
                        total += weight;
                    }
                }
                int q = ((y * nextWidth) + x) * 4;
                float inverse = 1f / total;
                if (linear)
                {
                    target[q] = FromLinear(r * inverse);
                    target[q + 1] = FromLinear(g * inverse);
                    target[q + 2] = FromLinear(b * inverse);
                }
                else
                {
                    target[q] = (byte)((r * inverse) + 0.5f);
                    target[q + 1] = (byte)((g * inverse) + 0.5f);
                    target[q + 2] = (byte)((b * inverse) + 0.5f);
                }
                target[q + 3] = (byte)((a * inverse) + 0.5f);
            }
        }

        if ((long)nextWidth * nextHeight < 1 << 14)
        {
            for (int y = 0; y < nextHeight; y++)
                Row(y);
        }
        else
        {
            Parallel.For(0, nextHeight, Row);
        }
    }
}
