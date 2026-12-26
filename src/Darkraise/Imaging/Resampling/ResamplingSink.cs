using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Resampling;

/// <summary>
/// Resizes the rows of an image as they arrive and passes the resized rows on, so an image is never held whole. The
/// result has the source's pixel format, ICC profile and orientation, and equals what <see cref="Resampler.Resize"/>
/// gives for the same pixels.
/// </summary>
/// <remarks>
/// <para>
/// The source is the rows the sink is given, <see cref="ImageHeader.Extent"/> wide and high, and
/// <see cref="ResampleOptions.SourceRegion"/> is counted from their top left corner. The inner sink's header carries the
/// target size as both its size and its extent.
/// </para>
/// <para>
/// The sink holds the two axes' weight tables, one row of the source as floats and at most eight rows of the target
/// as floats, whatever the ratio; its memory grows with the widths and the heights, never with a pixel count. Every
/// buffer is rented when the image begins and returned after the image's last row, or by <see cref="Dispose"/>. A sink
/// resizes one image per <see cref="Begin"/> and may begin another.
/// </para>
/// </remarks>
public sealed class ResamplingSink : IPixelSink, IDisposable
{
    private enum Mode : byte
    {
        Idle,
        Copy,
        Nearest,
        Gather,
        Accumulate,
        Finished,
    }

    private readonly IPixelSink _inner;
    private readonly SizeI _size;
    private readonly ResampleOptions _options;
    private readonly CancellationToken _cancellationToken;

    private Mode _mode;
    private RectI _region;
    private int _extentHeight;
    private int _pixelBytes;
    private ResamplePixels _pixels;

    // The next source row expected, the next target row to pass on and, while the height is reduced, one past the
    // last target row that has begun to take source rows.
    private int _sourceRow;
    private int _targetRow;
    private int _opened;

    private ResampleWeights? _horizontal;
    private ResampleWeights? _vertical;
    private byte[]? _horizontalStorage;
    private byte[]? _verticalStorage;

    // One source row as floats; _keptRows target rows as floats and one more to work in; one target row as bytes.
    // Nearest keeps only the byte offset of each target column's source pixel, in _columns.
    private byte[]? _sourceValues;
    private byte[]? _rows;
    private byte[]? _output;
    private byte[]? _columns;
    private int _keptRows;
    private int _rowValues;

    /// <summary>Creates a sink that resizes each image it begins to <paramref name="size"/>.</summary>
    /// <param name="inner">Receives the resized rows.</param>
    /// <param name="size">The size to resize to, at least 1 by 1.</param>
    /// <param name="options">The filter, linear light and the source region; the defaults when null.</param>
    /// <param name="cancellationToken">Checked once per resized row and once per call of <see cref="WriteRows"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A side of <paramref name="size"/> is below 1, the filter is not a defined one, or
    /// <see cref="ResampleOptions.SourceRegion"/> is empty or starts before the origin.
    /// </exception>
    public ResamplingSink(
        IPixelSink inner,
        SizeI size,
        ResampleOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(inner);
        options ??= new ResampleOptions();
        Resampler.CheckArguments(size, options);
        _inner = inner;
        _size = size;
        _options = options;
        _cancellationToken = cancellationToken;
    }

    internal bool HoldsBuffers =>
        _horizontalStorage is not null
        || _verticalStorage is not null
        || _sourceValues is not null
        || _rows is not null
        || _output is not null
        || _columns is not null;

    /// <inheritdoc />
    /// <exception cref="CodecUnavailableException">
    /// The header's format is not one <see cref="Resampler.Supports"/> accepts, linear light was asked for a format that
    /// is neither gray nor RGB, or <see cref="ResampleOptions.SourceRegion"/> does not lie inside the header's extent.
    /// </exception>
    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        Release();
        _mode = Mode.Idle;

        PixelFormat format = header.Format;
        var source = new SizeI(header.Extent.Width, header.Extent.Height);
        if (Resampler.Refusal(format, source, _options) is { } refusal)
        {
            throw new CodecUnavailableException(refusal);
        }

        RectI region = _options.SourceRegion ?? new RectI(0, 0, source.Width, source.Height);
        _region = region;
        _extentHeight = source.Height;
        _pixelBytes = format.BytesPerPixel(0);
        _pixels = new ResamplePixels(format, _options.LinearLight);
        _sourceRow = 0;
        _targetRow = 0;
        _opened = 0;

        Mode mode =
            region.Width == _size.Width && region.Height == _size.Height ? Mode.Copy
            : _options.Filter == ResampleFilter.Nearest ? Mode.Nearest
            : _size.Height < region.Height ? Mode.Accumulate
            : Mode.Gather;
        try
        {
            if (mode == Mode.Nearest)
            {
                RentNearest();
            }
            else if (mode != Mode.Copy)
            {
                RentFilter(mode);
            }

            _inner.Begin(header with { Size = _size, Extent = new RectI(0, 0, _size.Width, _size.Height) });
        }
        catch
        {
            Release();
            throw;
        }

        _mode = mode;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException"><see cref="Begin"/> has not been called.</exception>
    /// <exception cref="ArgumentException">The rows do not follow the rows already received.</exception>
    /// <exception cref="OperationCanceledException">The sink's token was cancelled.</exception>
    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        if (_mode == Mode.Idle)
        {
            throw new InvalidOperationException("WriteRows was called before Begin.");
        }

        ArgumentOutOfRangeException.ThrowIfNotEqual(plane, 0);
        ArgumentOutOfRangeException.ThrowIfNegative(rowCount);
        if (y != _sourceRow)
        {
            throw new ArgumentException($"Row {y} does not follow the {_sourceRow} rows already received.", nameof(y));
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(rowCount, _extentHeight - y);
        _cancellationToken.ThrowIfCancellationRequested();
        _sourceRow = y + rowCount;

        int bottom = _region.Y + _region.Height;
        int first = Math.Max(y, _region.Y);
        int end = Math.Min(y + rowCount, bottom);
        if (first >= end || _mode == Mode.Finished)
        {
            return;
        }

        ReadOnlySpan<byte> band = rows[(((first - y) * stride) + (_region.X * _pixelBytes))..];
        int rowBytes = _region.Width * _pixelBytes;
        if (_mode == Mode.Copy)
        {
            _inner.WriteRows(0, first - _region.Y, end - first, band, stride);
        }
        else
        {
            for (int row = first; row < end; row++)
            {
                ReadOnlySpan<byte> pixels = band.Slice((row - first) * stride, rowBytes);
                switch (_mode)
                {
                    case Mode.Nearest:
                        WriteNearest(pixels, row - _region.Y);
                        break;
                    case Mode.Gather:
                        WriteGathered(pixels, row - _region.Y);
                        break;
                    default:
                        WriteAccumulated(pixels, row - _region.Y);
                        break;
                }
            }
        }

        if (end == bottom)
        {
            Release();
            _mode = Mode.Finished;
        }
    }

    /// <summary>Returns the buffers of an image that did not reach its last row.</summary>
    public void Dispose()
    {
        Release();
        _mode = Mode.Idle;
    }

    // The bytes one image costs this sink: each buffer Begin rents, at its pooled length, and the sink's own objects.
    // The vertical weights are built here once, as Begin builds them, because the rows kept depend on their spans.
    // limit: a bound whose weight tables alone pass it is returned as long.MaxValue before the vertical table is rented
    // and built, so a caller holding a budget refuses a huge target without paying for its table.
    internal static long MemoryBound(
        SizeI source,
        SizeI target,
        PixelFormat format,
        ResampleOptions options,
        long limit = long.MaxValue
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        RectI region = options.SourceRegion ?? new RectI(0, 0, source.Width, source.Height);
        int pixelBytes = format.BytesPerPixel(0);
        int channels = format.ChannelCount;
        if (region.Width == target.Width && region.Height == target.Height)
        {
            return ObjectBytes;
        }

        if (options.Filter == ResampleFilter.Nearest)
        {
            return ObjectBytes
                + RentedLength.Of((long)target.Width * sizeof(int))
                + RentedLength.Of((long)target.Width * pixelBytes);
        }

        ResampleFilter filter = options.Filter;
        long tables =
            ResampleWeights.StorageBytes(filter, region.Height, target.Height)
            + ResampleWeights.StorageBytes(filter, region.Width, target.Width);
        if (tables > limit || tables > int.MaxValue)
        {
            return long.MaxValue;
        }

        int verticalLength = ResampleWeights.StorageLength(filter, region.Height, target.Height);
        byte[] storage = CodecBuffers.Rent(verticalLength);
        int keptRows;
        try
        {
            ResampleWeights vertical = ResampleWeights.Build(filter, 0, region.Height, target.Height, storage);
            keptRows = target.Height < region.Height ? MostOpenRows(vertical) : WidestRow(vertical);
        }
        finally
        {
            CodecBuffers.Return(storage);
        }

        long rowValues = (long)target.Width * channels;
        return ObjectBytes
            + RentedLength.Of(ResampleWeights.StorageLength(filter, region.Width, target.Width))
            + RentedLength.Of(verticalLength)
            + RentedLength.Of((long)region.Width * channels * sizeof(float))
            + RentedLength.Of((keptRows + 1) * rowValues * sizeof(float))
            + RentedLength.Of((long)target.Width * pixelBytes);
    }

    // The sink, its weight tables' headers and the pixel model: a few hundred bytes, rounded up generously.
    private const long ObjectBytes = 16 * 1024;

    // The pixel a target index takes without a filter: the one under its centre.
    internal static int NearestIndex(int index, int sourceLength, int targetLength) =>
        (int)Math.Min(sourceLength - 1, (long)Math.Floor((index + 0.5) * ((double)sourceLength / targetLength)));

    private void RentNearest()
    {
        _columns = CodecBuffers.Rent(checked(_size.Width * sizeof(int)));
        _output = CodecBuffers.Rent(checked(_size.Width * _pixelBytes));
        Span<int> offsets = MemoryMarshal.Cast<byte, int>(_columns.AsSpan(0, _size.Width * sizeof(int)));
        for (int x = 0; x < offsets.Length; x++)
        {
            offsets[x] = NearestIndex(x, _region.Width, _size.Width) * _pixelBytes;
        }
    }

    private void RentFilter(Mode mode)
    {
        ResampleFilter filter = _options.Filter;
        _horizontalStorage = CodecBuffers.Rent(ResampleWeights.StorageLength(filter, _region.Width, _size.Width));
        _horizontal = ResampleWeights.Build(filter, 0, _region.Width, _size.Width, _horizontalStorage);
        _verticalStorage = CodecBuffers.Rent(ResampleWeights.StorageLength(filter, _region.Height, _size.Height));
        _vertical = ResampleWeights.Build(filter, 0, _region.Height, _size.Height, _verticalStorage);

        _keptRows = mode == Mode.Gather ? WidestRow(_vertical) : MostOpenRows(_vertical);
        _rowValues = checked(_size.Width * _pixels.Channels);
        _sourceValues = CodecBuffers.Rent(checked(_region.Width * _pixels.Channels * sizeof(float)));
        _rows = CodecBuffers.Rent(checked((int)((long)(_keptRows + 1) * _rowValues * sizeof(float))));
        _output = CodecBuffers.Rent(checked(_size.Width * _pixelBytes));
    }

    // The source rows a target row is gathered from are the last ones received, so this many are kept.
    private static int WidestRow(ResampleWeights vertical)
    {
        int widest = 1;
        foreach (int count in vertical.Counts)
        {
            widest = Math.Max(widest, count);
        }

        return widest;
    }

    // The most target rows that take from one source row: each has a row of sums while it is open.
    private static int MostOpenRows(ResampleWeights vertical)
    {
        ReadOnlySpan<int> firsts = vertical.Firsts;
        ReadOnlySpan<int> counts = vertical.Counts;
        int most = 1;
        int opened = 0;
        for (int row = 0; row < firsts.Length; row++)
        {
            int last = firsts[row] + counts[row] - 1;
            while (opened < firsts.Length && firsts[opened] <= last)
            {
                opened++;
            }

            most = Math.Max(most, opened - row);
        }

        return most;
    }

    private void WriteNearest(ReadOnlySpan<byte> pixels, int row)
    {
        if (_targetRow >= _size.Height || NearestIndex(_targetRow, _region.Height, _size.Height) != row)
        {
            return;
        }

        int pixelBytes = _pixelBytes;
        Span<byte> output = _output.AsSpan(0, _size.Width * pixelBytes);
        ReadOnlySpan<int> offsets = MemoryMarshal.Cast<byte, int>(_columns.AsSpan(0, _size.Width * sizeof(int)));
        for (int x = 0; x < offsets.Length; x++)
        {
            pixels.Slice(offsets[x], pixelBytes).CopyTo(output[(x * pixelBytes)..]);
        }

        do
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _inner.WriteRows(0, _targetRow, 1, output, output.Length);
            _targetRow++;
        } while (_targetRow < _size.Height && NearestIndex(_targetRow, _region.Height, _size.Height) == row);
    }

    // The height is kept or enlarged: the filtered row joins the last few, and every target row whose last tap it is
    // is summed from them.
    private void WriteGathered(ReadOnlySpan<byte> pixels, int row)
    {
        ResampleWeights vertical = _vertical!;
        FilterAcross(pixels, Row(row % _keptRows));
        while (_targetRow < _size.Height && vertical.First(_targetRow) + vertical.Count(_targetRow) - 1 <= row)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            Span<float> sums = Row(_keptRows);
            sums.Clear();
            int first = vertical.First(_targetRow);
            ReadOnlySpan<float> taps = vertical.Row(_targetRow);
            int k = 0;
            for (; k + 4 <= taps.Length; k += 4)
            {
                ResamplePasses.VerticalFour(
                    Row((first + k) % _keptRows),
                    Row((first + k + 1) % _keptRows),
                    Row((first + k + 2) % _keptRows),
                    Row((first + k + 3) % _keptRows),
                    sums,
                    taps.Slice(k, 4)
                );
            }

            for (; k < taps.Length; k++)
            {
                ResamplePasses.Vertical(Row((first + k) % _keptRows), sums, taps[k]);
            }

            PassOn(sums);
        }
    }

    // The height is reduced: the filtered row is added, with its weight, into the sums of every target row it is a
    // tap of, and a target row is passed on once its last tap has been added.
    private void WriteAccumulated(ReadOnlySpan<byte> pixels, int row)
    {
        ResampleWeights vertical = _vertical!;
        Span<float> filtered = Row(_keptRows);
        FilterAcross(pixels, filtered);
        while (_opened < _size.Height && vertical.First(_opened) <= row)
        {
            Row(_opened % _keptRows).Clear();
            _opened++;
        }

        for (int target = _targetRow; target < _opened; target++)
        {
            ResamplePasses.Vertical(filtered, Row(target % _keptRows), vertical.Row(target)[row - vertical.First(target)]);
        }

        while (_targetRow < _opened && vertical.First(_targetRow) + vertical.Count(_targetRow) - 1 <= row)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            PassOn(Row(_targetRow % _keptRows));
        }
    }

    private void FilterAcross(ReadOnlySpan<byte> pixels, Span<float> filtered)
    {
        Span<float> values = MemoryMarshal.Cast<byte, float>(
            _sourceValues.AsSpan(0, _region.Width * _pixels.Channels * sizeof(float))
        );
        _pixels.Decode(pixels, values, _region.Width);
        ResamplePasses.Horizontal(values, filtered, _pixels.Channels, _horizontal!);
    }

    private void PassOn(Span<float> values)
    {
        Span<byte> output = _output.AsSpan(0, _size.Width * _pixelBytes);
        _pixels.Encode(values, output, _size.Width);
        _inner.WriteRows(0, _targetRow, 1, output, output.Length);
        _targetRow++;
    }

    private Span<float> Row(int index) =>
        MemoryMarshal.Cast<byte, float>(_rows.AsSpan(index * _rowValues * sizeof(float), _rowValues * sizeof(float)));

    private void Release()
    {
        Return(ref _horizontalStorage);
        Return(ref _verticalStorage);
        Return(ref _sourceValues);
        Return(ref _rows);
        Return(ref _output);
        Return(ref _columns);
        _horizontal = null;
        _vertical = null;
    }

    private static void Return(ref byte[]? buffer)
    {
        if (buffer is not null)
        {
            CodecBuffers.Return(buffer);
            buffer = null;
        }
    }
}
