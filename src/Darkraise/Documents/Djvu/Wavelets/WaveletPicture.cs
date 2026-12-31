// Ported from djvu-rs 0.43.0 (crate djvu-iw44), MIT License, Copyright (c) 2026 Lev Matyushkin.

using System.Buffers.Binary;
using Darkraise.Documents.Djvu.Coding;
using Darkraise.Imaging;

namespace Darkraise.Documents.Djvu.Wavelets;

/// <summary>
/// A picture in wavelets (IW44): the ground of a page, or the colours of its foreground. It comes in several parts, each of
/// which makes it better.
/// </summary>
/// <param name="maxPixels">The most pixels it may have.</param>
internal sealed class WaveletPicture(long maxPixels)
{
    private WaveletPlane? _light;
    private WaveletPlane? _blue;
    private WaveletPlane? _red;
    private bool _isHalf;
    private int _delay;
    private int _slices;
    private int _parts;

    internal bool IsEmpty => _light is null;

    internal int Width => _light?.Width ?? 0;

    internal int Height => _light?.Height ?? 0;

    /// <summary>Reads the next part.</summary>
    internal void Add(ReadOnlySpan<byte> part, CancellationToken cancellationToken)
    {
        if (part.Length < 2 || part[0] != (byte)_parts)
            throw DjvuFile.Damaged("a picture has a part that does not follow the one before");
        int slices = part[1];
        if (_light is null)
        {
            if (part.Length < 9)
                throw DjvuFile.Damaged("a picture has no size");
            (int width, int height) = (
                BinaryPrimitives.ReadUInt16BigEndian(part[4..]),
                BinaryPrimitives.ReadUInt16BigEndian(part[6..])
            );
            if (width == 0 || height == 0)
                throw DjvuFile.Damaged("a picture has no size");
            if ((long)width * height > maxPixels)
                throw new ImageLimitExceededException($"A picture has {width}x{height} pixels; the limit is {maxPixels}.");
            _light = new WaveletPlane(width, height);
            if ((part[2] & 0x80) == 0)
                (_blue, _red) = (new WaveletPlane(width, height), new WaveletPlane(width, height));
            if (part[3] >= 2)
                (_delay, _isHalf) = (part[8] & 0x7F, (part[8] & 0x80) == 0);
            part = part[7..];
        }

        _parts++;
        part = part[2..];
        if (part.Length < 2)
            return;
        var decoder = new ZpDecoder(part);
        for (int i = 0; i < slices && !decoder.IsPastEnd; i++)
        {
            _light.ReadSlice(ref decoder, cancellationToken);
            // The colours start later than the brightness.
            if (++_slices <= _delay)
                continue;
            _blue?.ReadSlice(ref decoder, cancellationToken);
            _red?.ReadSlice(ref decoder, cancellationToken);
        }
    }

    /// <summary>Gives the picture as it is by now: red, green and blue for each pixel, from the top.</summary>
    internal ColourPlane Restore(CancellationToken cancellationToken)
    {
        if (_light is null)
            throw DjvuFile.Damaged("a picture is not there");
        var colours = new ColourPlane(_light.Width, _light.Height);
        WaveletSamples light = _light.Restore(0, cancellationToken);
        int shift = _isHalf ? 1 : 0;
        WaveletSamples? blue = _blue?.Restore(shift, cancellationToken),
            red = _red?.Restore(shift, cancellationToken);
        for (int y = 0; y < light.Height; y++)
        {
            Span<byte> row = colours.Row(light.Height - 1 - y);
            ReadOnlySpan<short> lights = light.Values.AsSpan(y * light.Stride, light.Width);
            if (blue is not { } blues || red is not { } reds)
            {
                for (int x = 0; x < lights.Length; x++)
                    row.Slice(x * 3, 3).Fill((byte)(127 - WaveletSamples.Round(lights[x])));
                continue;
            }

            ReadOnlySpan<short> blueRow = blues.Values.AsSpan((y >> shift) * blues.Stride, blues.Width),
                redRow = reds.Values.AsSpan((y >> shift) * reds.Stride, reds.Width);
            for (int x = 0; x < lights.Length; x++)
            {
                int l = WaveletSamples.Round(lights[x]) + 128,
                    b = WaveletSamples.Round(blueRow[x >> shift]),
                    r = WaveletSamples.Round(redRow[x >> shift]);
                r += r >> 1;
                int g = l - (b >> 2);
                row[x * 3] = (byte)Math.Clamp(l + r, 0, 255);
                row[(x * 3) + 1] = (byte)Math.Clamp(g - (r >> 1), 0, 255);
                row[(x * 3) + 2] = (byte)Math.Clamp(g + (b << 1), 0, 255);
            }
        }

        return colours;
    }
}

/// <summary>A picture in colour: red, green and blue for each pixel, from the top.</summary>
internal sealed class ColourPlane(int width, int height)
{
    internal int Width => width;

    internal int Height => height;

    internal byte[] Pixels { get; } = new byte[(long)width * height * 3];

    internal Span<byte> Row(int y) => Pixels.AsSpan(y * width * 3, width * 3);
}
