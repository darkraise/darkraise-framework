using System.Buffers;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats.Wic;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Ingest;

/// <summary>
/// The engine's <see cref="IRasterSink"/>: it gathers rows into 256-row bands and writes each band
/// through <see cref="SurfaceIngest.WriteBands"/>, exactly the calls every decoder made before the
/// seam, so a decoded surface is byte-identical to what it was.
/// </summary>
internal sealed class TileRasterSink(TileStore store) : IRasterSink, IDisposable
{
    private const int BandRows = TileFormat.TileSize;

    private SurfaceWriter? _writer;
    private byte[]? _band;
    private TileFormat _format;
    private SizeI _size;
    private int _stride;
    private int _bandY;
    private int _bandFill;
    private int _nextRow;

    public void Begin(SizeI size, TileFormat format)
    {
        if (_writer is not null)
            throw new InvalidOperationException("Begin was already called on this sink.");
        if (format != TileFormat.Bgra8 && format != TileFormat.Bgra16)
            throw new ArgumentException(
                $"A decoder must write Bgra8 or Bgra16, not {format}.",
                nameof(format)
            );
        DocumentLimits.CheckDimensions(size.Width, size.Height);

        _size = size;
        _format = format;
        _stride = size.Width * format.BytesPerPixel;
        var surface = TileSurface.CreateUniform(size, format, 0ul, store);
        _writer = new SurfaceWriter(surface, store);
        _band = ArrayPool<byte>.Shared.Rent(_stride * BandRows);
    }

    public void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride)
    {
        if (_writer is null || _band is null)
            throw new InvalidOperationException("Begin has not been called on this sink.");
        if (y != _nextRow)
            throw new InvalidOperationException(
                $"Rows must arrive top-down: expected row {_nextRow}, got {y}."
            );
        if (rowCount < 0 || y + rowCount > _size.Height)
            throw new ArgumentOutOfRangeException(nameof(rowCount));
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, _stride);

        for (int row = 0; row < rowCount; row++)
        {
            pixels.Slice(row * stride, _stride).CopyTo(_band.AsSpan(_bandFill * _stride, _stride));
            _bandFill++;
            _nextRow++;
            if (_bandFill == BandRows)
                Flush();
        }
    }

    internal DecodedImage Complete(out TileDeltaSet delta)
    {
        if (_writer is null)
            throw new InvalidOperationException("Begin has not been called on this sink.");
        if (_nextRow != _size.Height)
            throw new InvalidOperationException(
                $"Only {_nextRow} of {_size.Height} rows were written."
            );
        Flush();
        return new DecodedImage(_writer.Complete(out delta), _format, ExifOrientation: 1);
    }

    private void Flush()
    {
        if (_bandFill == 0)
            return;
        SurfaceIngest.WriteBands(
            _writer!,
            _band.AsSpan(0, _bandFill * _stride),
            _bandY,
            _bandFill,
            _stride,
            _format
        );
        _bandY += _bandFill;
        _bandFill = 0;
    }

    // After Complete the writer's Dispose is a no-op; before it, it releases the unpublished tiles.
    public void Dispose()
    {
        _writer?.Dispose();
        if (_band is not null)
        {
            ArrayPool<byte>.Shared.Return(_band);
            _band = null;
        }
    }
}
