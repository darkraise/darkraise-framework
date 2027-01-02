// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_dib.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Pdf.Color;

namespace Darkraise.Pdf.Rendering;

internal enum PdfPixelKind
{
    /// <summary>How much of a pixel is painted.</summary>
    Coverage,
    Gray,
    Rgb,

    /// <summary>Red, green, blue and how opaque they are.</summary>
    Rgba,
}

/// <summary>What the numbers of one component of an image stand for.</summary>
/// <param name="Low">What 0 stands for.</param>
/// <param name="Step">What each number adds.</param>
/// <param name="FirstHidden">The least number that hides the pixel when those of all its components do.</param>
/// <param name="LastHidden">The highest such number.</param>
internal readonly record struct ImageComponent(float Low, float Step, int FirstHidden, int LastHidden);

/// <summary>An image, which keeps its samples as they are and makes pixels of them a row at a time.</summary>
internal sealed class PdfImage
{
    /// <summary>The most pixels a side may have.</summary>
    internal const int MaxSide = 0x1FFFF;

    private readonly ImageSamples _samples;
    private readonly PdfColorSpace? _space;
    private readonly ImageComponent[] _components;
    private readonly bool _isDefault;
    private readonly bool _isInkMask;
    private readonly byte[]? _palette;

    /// <summary>A mask, whose pixels are painted or not.</summary>
    internal PdfImage(ImageSamples samples, bool paintsZeros)
    {
        _samples = samples;
        _components = [];
        _isDefault = paintsZeros;
        Kind = PdfPixelKind.Coverage;
    }

    /// <summary>A picture.</summary>
    /// <param name="samples">Its numbers.</param>
    /// <param name="space">What they mean; null when they are gray, or red, green and blue, of 8 bits.</param>
    /// <param name="components">What the numbers of each component stand for.</param>
    /// <param name="isDefault">Whether that is what they stand for in this space unless a file says otherwise.</param>
    /// <param name="hidesColors">Whether the pixels of some colours are not shown.</param>
    /// <param name="isInkMask">Whether inks are made light in the simplest way, as in a mask.</param>
    internal PdfImage(
        ImageSamples samples,
        PdfColorSpace? space,
        ImageComponent[] components,
        bool isDefault,
        bool hidesColors,
        bool isInkMask
    )
    {
        _samples = samples;
        _space = space;
        _components = components;
        _isDefault = isDefault;
        _isInkMask = isInkMask && space?.Family == PdfColorFamily.DeviceCmyk;
        bool isGray = samples.Components == 1 && space is null;
        if (space is not null && samples.Bits * samples.Components <= 8)
        {
            isGray = space == DeviceColorSpace.Gray && isDefault && samples.Bits is 8;
            if (!isGray)
            {
                _palette = CreatePalette(space);
                isGray = IsGray(_palette);
            }
        }

        Kind =
            hidesColors ? PdfPixelKind.Rgba
            : isGray ? PdfPixelKind.Gray
            : PdfPixelKind.Rgb;
    }

    private PdfImage(PdfImage other)
    {
        (_samples, _space, _components, _palette) = (other._samples, other._space, other._components, other._palette);
        (_isDefault, _isInkMask) = (other._isDefault, other._isInkMask);
        (Kind, Interpolates) = (other.Kind, other.Interpolates);
    }

    internal int Width => _samples.Width;

    internal int Height => _samples.Height;

    /// <summary>How many bytes its samples of a row have.</summary>
    internal int Stride => _samples.Stride;

    internal PdfPixelKind Kind { get; }

    /// <summary>How many bytes a pixel has.</summary>
    internal int Channels =>
        Kind switch
        {
            PdfPixelKind.Rgb => 3,
            PdfPixelKind.Rgba => 4,
            _ => 1,
        };

    /// <summary>What says how opaque the picture is, or null.</summary>
    internal PdfImage? Mask { get; private init; }

    /// <summary>The colour the pixels were mixed with where the mask is not opaque, each part from 0 to 255; null for none.</summary>
    internal Vector3? Matte { get; private init; }

    /// <summary>Whether its pixels are to run into each other when it is made larger.</summary>
    internal bool Interpolates { get; init; }

    /// <summary>Whether its colours are amounts of ink.</summary>
    internal bool HasInks => _space?.Family is PdfColorFamily.DeviceCmyk or PdfColorFamily.Separation or PdfColorFamily.DeviceN;

    /// <summary>How many bytes it keeps.</summary>
    internal long Bytes => _samples.Bytes.Length + (Mask?.Bytes ?? 0);

    /// <summary>About how many steps making one pixel takes.</summary>
    internal long Cost => _palette is null && _space is not null ? _space.Cost : 1;

    /// <summary>The same picture seen through a mask.</summary>
    internal PdfImage WithMask(PdfImage mask, Vector3? matte) => new(this) { Mask = mask, Matte = matte };

    /// <summary>Makes the pixels of a row. Rows that are missing are black, and nothing of a mask.</summary>
    internal void ReadRow(int y, Span<byte> pixels)
    {
        int stride = Stride;
        long start = (long)y * stride;
        if (start >= _samples.Bytes.Length)
        {
            MakePixels(default, pixels);
            return;
        }

        ReadOnlySpan<byte> row = _samples.Bytes.Span[(int)start..];
        if (row.Length >= stride)
        {
            MakePixels(row[..stride], pixels);
            return;
        }

        // The image does not keep the whole row, which may be far longer than all that the file has of it.
        byte[] padded = ArrayPool<byte>.Shared.Rent(stride);
        row.CopyTo(padded);
        padded.AsSpan(row.Length, stride - row.Length).Clear();
        MakePixels(padded.AsSpan(0, stride), pixels);
        ArrayPool<byte>.Shared.Return(padded);
    }

    private void MakePixels(ReadOnlySpan<byte> row, Span<byte> pixels)
    {
        if (Kind == PdfPixelKind.Coverage)
        {
            if (row.IsEmpty)
                pixels[..Width].Clear();
            else
                Spread(row, _isDefault ? (byte)0xFF : (byte)0, _isDefault ? (byte)0 : (byte)0xFF, pixels[..Width]);
            return;
        }

        if (_palette is not null)
            ReadIndexed(row, pixels);
        else if (row.IsEmpty)
            pixels[..(Width * Channels)].Clear();
        else if (Kind == PdfPixelKind.Gray)
            row[..Width].CopyTo(pixels);
        else if (Kind == PdfPixelKind.Rgb)
            ReadColors(row, pixels[..(Width * 3)]);
        else
            ReadShown(row, pixels);
    }

    // Makes a byte of each bit, the highest of a byte first.
    private static void Spread(ReadOnlySpan<byte> bits, byte clear, byte set, Span<byte> pixels)
    {
        const ulong Each = 0x0101010101010101,
            Bits = 0x0102040810204080;
        ulong all = clear * Each,
            change = (ulong)(byte)(clear ^ set);
        int x = 0;
        for (; x + 8 <= pixels.Length; x += 8)
        {
            // No sum leaves its byte, whose highest bit then says whether the pixel's bit is set.
            ulong isSet = ((((bits[x >> 3] * Each) & Bits) + 0x7F7F7F7F7F7F7F7F) >> 7) & Each;
            BinaryPrimitives.WriteUInt64LittleEndian(pixels[x..], all ^ (isSet * change));
        }

        for (; x < pixels.Length; x++)
            pixels[x] = (bits[x >> 3] & (0x80 >> (x & 7))) != 0 ? set : clear;
    }

    private void ReadIndexed(ReadOnlySpan<byte> row, Span<byte> pixels)
    {
        int bits = _samples.Bits,
            channels = Channels;
        if (channels == 1 && !row.IsEmpty && _samples.Components == 1 && bits is (1 or 8))
        {
            ReadOnlySpan<byte> palette = _palette;
            pixels = pixels[..Width];
            if (bits == 1)
            {
                Spread(row, palette[0], palette[3], pixels);
                return;
            }

            row = row[..pixels.Length];
            for (int x = 0; x < row.Length; x++)
                pixels[x] = palette[row[x] * 3];
            return;
        }

        for (int x = 0, to = 0; x < Width; x++, to += channels)
        {
            int index = 0;
            if (bits == 8 && !row.IsEmpty)
            {
                index = row[x];
            }
            else if (!row.IsEmpty)
            {
                for (int i = 0; i < _samples.Components; i++)
                    index |= GetSample(row, ((long)x * _samples.Components) + i, bits) << (i * bits);
            }

            ReadOnlySpan<byte> color = _palette.AsSpan(index * 3, 3);
            if (channels == 1)
            {
                pixels[to] = color[0];
                continue;
            }

            color.CopyTo(pixels[to..]);
            if (channels == 4)
                pixels[to + 3] = !row.IsEmpty && IsShown(row, x) ? (byte)0xFF : (byte)0;
        }
    }

    private void ReadShown(ReadOnlySpan<byte> row, Span<byte> pixels)
    {
        // The colours fill the end of the row until they get their place.
        Span<byte> colors = pixels.Slice(Width, Width * 3);
        ReadColors(row, colors);
        for (int x = 0; x < Width; x++)
        {
            (byte red, byte green, byte blue) = (colors[x * 3], colors[(x * 3) + 1], colors[(x * 3) + 2]);
            (pixels[x * 4], pixels[(x * 4) + 1], pixels[(x * 4) + 2]) = (red, green, blue);
            pixels[(x * 4) + 3] = IsShown(row, x) ? (byte)0xFF : (byte)0;
        }
    }

    private bool IsShown(ReadOnlySpan<byte> row, int x)
    {
        for (int i = 0; i < _components.Length; i++)
        {
            int sample = GetSample(row, ((long)x * _samples.Components) + i, _samples.Bits);
            if (sample < _components[i].FirstHidden || sample > _components[i].LastHidden)
                return true;
        }

        return false;
    }

    private void ReadColors(ReadOnlySpan<byte> row, Span<byte> rgb)
    {
        int count = _samples.Components,
            bits = _samples.Bits;
        if (_space is null)
        {
            if (count == 3)
            {
                row[..rgb.Length].CopyTo(rgb);
                return;
            }

            for (int at = 0, to = 0; to < rgb.Length; at += count, to += 3)
                row.Slice(at, 3).CopyTo(rgb[to..]);
            return;
        }

        if (_isDefault && _space.Family is PdfColorFamily.DeviceRgb or PdfColorFamily.CalRgb)
        {
            int highest = (1 << bits) - 1;
            if (bits == 8)
                row[..rgb.Length].CopyTo(rgb);
            else
                for (int i = 0; i < rgb.Length; i++)
                    rgb[i] = bits == 16 ? row[2 * i] : (byte)(GetSample(row, i, bits) * 255 / highest);
            return;
        }

        if (_isDefault && bits == 8 && !_isInkMask)
        {
            _space.Convert(row, rgb);
            return;
        }

        Span<float> color = stackalloc float[count];
        ReadOnlySpan<byte> before = default;
        int bytes = count * bits / 8;
        for (int x = 0, to = 0; to < rgb.Length; x++, to += 3)
        {
            if (bits >= 8)
            {
                ReadOnlySpan<byte> pixel = row.Slice(x * bytes, bytes);
                if (pixel.SequenceEqual(before))
                {
                    rgb.Slice(to - 3, 3).CopyTo(rgb[to..]);
                    continue;
                }

                before = pixel;
            }

            for (int i = 0; i < count; i++)
                color[i] = _components[i].Low + (_components[i].Step * GetSample(row, ((long)x * count) + i, bits));
            Vector3 found = _isInkMask
                ? (Vector3.One - new Vector3(color[0], color[1], color[2])) * (1 - color[3])
                : _space.GetRgb(color);
            found = Vector3.Clamp(found, Vector3.Zero, Vector3.One) * 255;
            (rgb[to], rgb[to + 1], rgb[to + 2]) = ((byte)found.X, (byte)found.Y, (byte)found.Z);
        }
    }

    private static int GetSample(ReadOnlySpan<byte> row, long index, int bits)
    {
        long at = index * bits;
        int first = row[(int)(at >> 3)];
        return bits switch
        {
            8 => first,
            16 => (first << 8) | row[(int)(at >> 3) + 1],
            _ => (first >> (8 - bits - (int)(at & 7))) & ((1 << bits) - 1),
        };
    }

    private byte[] CreatePalette(PdfColorSpace space)
    {
        int count = _samples.Components,
            bits = _samples.Bits;
        byte[] palette = new byte[3 << (count * bits)];
        Span<float> color = stackalloc float[count];
        for (int i = 0; i < palette.Length / 3; i++)
        {
            for (int j = 0; j < count; j++)
                color[j] = _components[j].Low + (_components[j].Step * ((i >> (j * bits)) & ((1 << bits) - 1)));
            Vector3 rgb = Round(space.GetRgb(color));
            palette[i * 3] = (byte)rgb.X;
            palette[(i * 3) + 1] = (byte)rgb.Y;
            palette[(i * 3) + 2] = (byte)rgb.Z;
        }

        return palette;
    }

    /// <summary>A colour with parts from 0 to 255.</summary>
    internal static Vector3 Round(Vector3 rgb) =>
        Vector3.Round(Vector3.Clamp(rgb, Vector3.Zero, Vector3.One) * 255, MidpointRounding.AwayFromZero);

    private static bool IsGray(byte[] palette)
    {
        for (int i = 0; i < palette.Length; i += 3)
        {
            if (palette[i] != palette[i + 1] || palette[i] != palette[i + 2])
                return false;
        }

        return true;
    }
}
