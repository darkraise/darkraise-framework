using System.Buffers;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.Imaging.Formats.Ingest;

/// <summary>
/// The engine's <see cref="IRasterSink"/>: it gathers rows into 256-row bands and writes each band
/// through <see cref="SurfaceIngest.WriteBands"/>, exactly the calls every decoder made before the
/// seam, so a decoded surface is byte-identical to what it was; a whole aligned band, or the image's last
/// partial band, skips the band buffer.
/// </summary>
internal sealed class TileRasterSink(TileStore store) : IRasterSink, IPixelSink, IDisposable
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
    private int _orientation = 1;
    private bool _transpose;
    private bool _flipX;
    private bool _flipY;
    private SizeI _destSize;

    internal bool HoldsBandBufferForTest => _band is not null;

    public void Begin(SizeI size, TileFormat format, int exifOrientation = 1)
    {
        if (_writer is not null)
            throw new InvalidOperationException("Begin was already called on this sink.");
        if (format != TileFormat.Bgra8 && format != TileFormat.Bgra16)
            throw new ArgumentException($"A decoder must write Bgra8 or Bgra16, not {format}.", nameof(format));
        DocumentLimits.CheckDimensions(size.Width, size.Height);

        _size = size;
        _format = format;
        _stride = size.Width * format.BytesPerPixel;
        _orientation = exifOrientation;
        (_transpose, _flipX, _flipY) = SurfaceIngest.OrientationTransform(exifOrientation);
        _destSize = _transpose ? new SizeI(size.Height, size.Width) : size;
        var surface = TileSurface.CreateUniform(_destSize, format, 0ul, store);
        _writer = new SurfaceWriter(surface, store);
    }

    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        TileFormat format =
            header.Format == PixelFormat.Bgra8 ? TileFormat.Bgra8
            : header.Format == PixelFormat.Bgra16 ? TileFormat.Bgra16
            : throw new ArgumentException($"A codec must deliver Bgra8 or Bgra16 here, not {header.Format}.", nameof(header));
        Begin(header.Size, format, header.Orientation);
    }

    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(plane, 0);
        WriteRows(y, rowCount, rows, stride);
    }

    // 16-bit sources keep their depth, as the engine's own decoders always have.
    internal IPixelSink AsCodecSink() =>
        new ConvertingSink(this, source => source.SampleType == SampleType.UInt16 ? PixelFormat.Bgra16 : PixelFormat.Bgra8);

    public void WriteRows(int y, int rowCount, ReadOnlySpan<byte> pixels, int stride)
    {
        if (_writer is null)
            throw new InvalidOperationException("Begin has not been called on this sink.");
        if (y != _nextRow)
            throw new InvalidOperationException($"Rows must arrive top-down: expected row {_nextRow}, got {y}.");
        if (rowCount < 0 || y + rowCount > _size.Height)
            throw new ArgumentOutOfRangeException(nameof(rowCount));
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, _stride);

        int row = 0;
        while (row < rowCount)
        {
            // A whole tile-aligned band, or the image's last partial band, from a decoder that already holds
            // the rows contiguously at the image's own stride goes straight to the tiles: the copy into _band
            // would only be read back. A padded stride keeps the copy, because WriteBands derives the width
            // from the stride.
            int take = Math.Min(BandRows, rowCount - row);
            if (_bandFill == 0 && stride == _stride && (take == BandRows || _nextRow + take == _size.Height))
            {
                WriteBand(pixels.Slice(row * stride, take * stride), _bandY, take);
                _bandY += take;
                _nextRow += take;
                row += take;
                continue;
            }

            // Rented on the first row that needs the copy: a decoder whose rows all take the path above never needs it.
            _band ??= ArrayPool<byte>.Shared.Rent(_stride * BandRows);
            pixels.Slice(row * stride, _stride).CopyTo(_band.AsSpan(_bandFill * _stride, _stride));
            _bandFill++;
            _nextRow++;
            row++;
            if (_bandFill == BandRows)
                Flush();
        }
    }

    internal DecodedImage Complete(out TileDeltaSet delta)
    {
        if (_writer is null)
            throw new InvalidOperationException("Begin has not been called on this sink.");
        if (_nextRow != _size.Height)
            throw new InvalidOperationException($"Only {_nextRow} of {_size.Height} rows were written.");
        Flush();
        return new DecodedImage(_writer.Complete(out delta), _format, ExifOrientation: _orientation);
    }

    private void Flush()
    {
        if (_bandFill == 0)
            return;
        WriteBand(_band.AsSpan(0, _bandFill * _stride), _bandY, _bandFill);
        _bandY += _bandFill;
        _bandFill = 0;
    }

    private void WriteBand(ReadOnlySpan<byte> band, int bandY, int rows)
    {
        if (_transpose || _flipX || _flipY)
            SurfaceIngest.WriteBandOriented(_writer!, band, bandY, rows, _stride, _format, _destSize, _transpose, _flipX, _flipY);
        else
            SurfaceIngest.WriteBands(_writer!, band, bandY, rows, _stride, _format);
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
