using System.Runtime.InteropServices;
using Darkraise.Documents.Djvu.Mask;
using Darkraise.Documents.Djvu.Wavelets;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;

namespace Darkraise.Documents.Djvu.Rendering;

/// <summary>Draws a page: its ground, and over it the ink where the mask has it.</summary>
internal static class PagePainter
{
    // The gamma of the screens that pictures are made for now.
    private const double ScreenGamma = 2.2;

    internal static PixelBuffer Paint(
        DjvuPage page,
        DjvuDocument document,
        DjvuRenderOptions options,
        CancellationToken cancellationToken
    )
    {
        PageInfo info = page.Info;
        SizeI size = new(Scale(info.Width), Scale(info.Height));
        long pixels = Math.Max((long)size.Width * size.Height, (long)info.Width * info.Height);
        if (pixels > page.Options.MaxPixels)
        {
            throw new ImageLimitExceededException($"A page would have {pixels} pixels; the limit is {page.Options.MaxPixels}.");
        }

        var layers = PageLayers.Read(page, document, cancellationToken);
        using var picture = new BufferSink();
        var full = new SizeI(info.Width, info.Height);
        if (size == full)
        {
            Write(layers, info, picture, cancellationToken);
        }
        else
        {
            using var scaled = new ResamplingSink(picture, size, new ResampleOptions(), cancellationToken);
            Write(layers, info, scaled, cancellationToken);
        }

        PixelBuffer drawn = picture.TakeBuffer();
        if (info.Rotation == 0)
            return drawn;
        using (drawn)
            return Turn(drawn, info.Rotation, cancellationToken);

        int Scale(int length) => (int)Math.Clamp(Math.Round(length * options.Scale), 1, int.MaxValue);
    }

    private static void Write(PageLayers layers, PageInfo info, IPixelSink sink, CancellationToken cancellationToken)
    {
        (int width, int height) = (info.Width, info.Height);
        sink.Begin(new ImageHeader(new SizeI(width, height), PixelFormat.Rgba8, 1, null, new RectI(0, 0, width, height)));
        GroundScaler? ground = layers.Ground is { } plane ? new GroundScaler(plane, width, height) : null;
        byte[]? tones = CreateTones(info.Gamma);
        var ink = new InkColours(layers, width, height);
        byte[] row = new byte[width * 4];
        for (int y = 0; y < height; y++)
        {
            if (y % 16 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (ground is null)
                row.AsSpan().Fill(255);
            else
                ground.Write(y, row);
            ink.Write(y, MemoryMarshal.Cast<byte, uint>(row.AsSpan()));
            if (tones is not null)
            {
                for (int i = 0; i < row.Length; i++)
                    row[i] = tones[row[i]];
            }

            sink.WriteRows(0, y, 1, row, row.Length);
        }
    }

    private static byte[]? CreateTones(double gamma)
    {
        if (Math.Abs(gamma - ScreenGamma) < 0.01)
            return null;
        byte[] tones = new byte[256];
        for (int i = 0; i < tones.Length; i++)
            tones[i] = (byte)((Math.Pow(i / 255.0, gamma / ScreenGamma) * 255) + 0.5);
        return tones;
    }

    private static PixelBuffer Turn(PixelBuffer picture, int degrees, CancellationToken cancellationToken)
    {
        (int width, int height) = (picture.Width, picture.Height);
        PixelBuffer turned =
            degrees == 180
                ? PixelBuffer.Allocate(width, height, PixelFormat.Rgba8)
                : PixelBuffer.Allocate(height, width, PixelFormat.Rgba8);
        try
        {
            for (int y = 0; y < turned.Height; y++)
            {
                if (y % 64 == 0)
                    cancellationToken.ThrowIfCancellationRequested();
                Span<uint> to = MemoryMarshal.Cast<byte, uint>(turned.GetRow(0, y));
                if (degrees == 180)
                {
                    MemoryMarshal.Cast<byte, uint>(picture.GetRow(0, height - 1 - y))[..width].CopyTo(to);
                    to[..width].Reverse();
                    continue;
                }

                for (int x = 0; x < turned.Width; x++)
                {
                    to[x] =
                        degrees == 90
                            ? MemoryMarshal.Cast<byte, uint>(picture.GetRow(0, height - 1 - x))[y]
                            : MemoryMarshal.Cast<byte, uint>(picture.GetRow(0, x))[width - 1 - y];
                }
            }

            return turned;
        }
        catch
        {
            turned.Dispose();
            throw;
        }
    }

    /// <summary>The colours of what stands on the ground.</summary>
    private sealed class InkColours
    {
        private readonly PageMask? _mask;
        private readonly ColourPlane? _ink;
        private readonly uint[]? _palette;
        private readonly int _offset;
        private readonly int _width;
        private readonly int _height;
        private readonly int _reduction;

        internal InkColours(PageLayers layers, int width, int height)
        {
            (_mask, _ink, _width, _height) = (layers.Mask, layers.Ink, width, height);
            // Places are counted from the bottom of the page.
            _offset = (_mask?.Height ?? 0) - height;
            _reduction = _ink is { } ink ? GroundScaler.FindReduction(ink, width, height) : 0;
            if (layers.Palette is { Colours.Length: > 0 } palette)
            {
                _palette = new uint[palette.Colours.Length / 3];
                for (int i = 0; i < _palette.Length; i++)
                    _palette[i] = Pack(palette.Colours.AsSpan(i * 3, 3));
            }
        }

        internal void Write(int y, Span<uint> row)
        {
            int at = y + _offset;
            if (_mask is null || at < 0 || at >= _mask.Height)
                return;
            int start = at * _mask.Width,
                count = Math.Min(_mask.Width, row.Length);
            ReadOnlySpan<byte> mask = _mask.Pixels.AsSpan(start, count);
            ReadOnlySpan<ushort> places = _palette is not null && _mask.Colours is { } all ? all.AsSpan(start, count) : [];
            ReadOnlySpan<byte> ink = _palette is null && _ink is not null ? _ink.Row(RowOfInk(y)) : [];
            uint black = Pack([0, 0, 0]);
            for (int x = 0; x < mask.Length; x++)
            {
                if (mask[x] == 0)
                    continue;
                if (!ink.IsEmpty)
                    row[x] = Pack(ink.Slice(ColumnOfInk(x) * 3, 3));
                else if (_palette is not null)
                    row[x] = _palette[x < places.Length && places[x] < _palette.Length ? places[x] : 0];
                else
                    row[x] = black;
            }
        }

        private int RowOfInk(int y)
        {
            int below = _height - 1 - y;
            below = _reduction > 0 ? below / _reduction : (int)((long)below * _ink!.Height / _height);
            return Math.Max(_ink!.Height - 1 - below, 0);
        }

        private int ColumnOfInk(int x) => _reduction > 0 ? x / _reduction : (int)((long)x * _ink!.Width / _width);

        private static uint Pack(ReadOnlySpan<byte> colour) => MemoryMarshal.Read<uint>([colour[0], colour[1], colour[2], 255]);
    }
}
