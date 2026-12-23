using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// Cuts a picture's rows to the crop and hands them to the sink as <see cref="PixelFormat.Bgra16"/>, opaque, a band at a
/// time. A single channel stands for all three. Rows come in order, one call at a time, from any thread.
/// </summary>
internal sealed class RawRows : IDisposable
{
    private const int BandRows = 64;
    private const int BytesPerPixel = 4 * sizeof(ushort);

    private readonly IPixelSink _sink;
    private readonly RectI _crop;
    private readonly int _channels;
    private readonly byte[] _band;
    private readonly int _bandRows;
    private int _held;
    private int _delivered;

    /// <summary>Rents a band and starts the sink's image.</summary>
    /// <param name="sink">Gets the rows.</param>
    /// <param name="crop">The part of the picture to give, inside it and not empty.</param>
    /// <param name="channels">The samples of a pixel: 1 or 3.</param>
    /// <param name="orientation">The EXIF orientation the header states.</param>
    public RawRows(IPixelSink sink, RectI crop, int channels, int orientation)
    {
        _sink = sink;
        _crop = crop;
        _channels = channels;
        _bandRows = Math.Min(BandRows, crop.Height);
        long bytes = HeldBytes(crop);
        _band =
            bytes <= Array.MaxLength
                ? CodecBuffers.Rent((int)bytes)
                : throw new ImageLimitExceededException(
                    $"The rows of a raw picture {crop.Width} pixels wide take {bytes} bytes."
                );
        try
        {
            var size = new SizeI(crop.Width, crop.Height);
            sink.Begin(new ImageHeader(size, PixelFormat.Bgra16, orientation, null, new RectI(0, 0, crop.Width, crop.Height)));
        }
        catch
        {
            CodecBuffers.Return(_band);
            throw;
        }
    }

    /// <summary>What a writer rents.</summary>
    public static long HeldBytes(RectI crop) => (long)Math.Min(BandRows, crop.Height) * crop.Width * BytesPerPixel;

    /// <summary>One row of the whole picture; those outside the crop are dropped.</summary>
    public void Write(int y, ReadOnlySpan<ushort> row)
    {
        if (y < _crop.Y || y >= _crop.Bottom)
            return;

        int stride = _crop.Width * BytesPerPixel;
        Span<ushort> pixels = MemoryMarshal.Cast<byte, ushort>(_band.AsSpan(_held * stride, stride));
        row = row.Slice(_crop.X * _channels, _crop.Width * _channels);
        if (_channels == 1)
            Repeat(row, pixels);
        else
            Reorder(row, pixels);

        _held++;
        if (_held < _bandRows && _delivered + _held < _crop.Height)
            return;

        _sink.WriteRows(0, _delivered, _held, _band.AsSpan(0, _held * stride), stride);
        _delivered += _held;
        _held = 0;
    }

    public void Dispose() => CodecBuffers.Return(_band);

    private static void Repeat(ReadOnlySpan<ushort> gray, Span<ushort> pixels)
    {
        for (int i = 0; i < gray.Length; i++)
        {
            Span<ushort> pixel = pixels.Slice(i * 4, 4);
            pixel[..3].Fill(gray[i]);
            pixel[3] = ushort.MaxValue;
        }
    }

    private static void Reorder(ReadOnlySpan<ushort> rgb, Span<ushort> pixels)
    {
        for (int from = 0, to = 0; to < pixels.Length; from += 3, to += 4)
        {
            ReadOnlySpan<ushort> source = rgb.Slice(from, 3);
            Span<ushort> pixel = pixels.Slice(to, 4);
            pixel[0] = source[2];
            pixel[1] = source[1];
            pixel[2] = source[0];
            pixel[3] = ushort.MaxValue;
        }
    }
}
