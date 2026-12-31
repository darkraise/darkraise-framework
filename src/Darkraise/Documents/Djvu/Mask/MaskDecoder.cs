// Ported from djvu-rs 0.43.0 (crate djvu-jb2), MIT License, Copyright (c) 2026 Lev Matyushkin.

using Darkraise.Documents.Djvu.Coding;
using Darkraise.Imaging;

namespace Darkraise.Documents.Djvu.Mask;

/// <summary>
/// Reads the masks of pages and their dictionaries (JB2; DjVu 3 specification, appendix 2): a list of shapes, each told
/// pixel by pixel, as a change of an earlier one or as a copy of it, and where each stands.
/// </summary>
internal ref struct MaskDecoder
{
    private const int MaxRecords = 1 << 21;
    private const int MaxShapePixels = 1 << 26;

    private const int MaxCommentLetters = 1 << 20;

    // How many pixels the shapes of a part may have together.
    private const long MaxPixels = 1L << 27;

    // What a shape takes beside its pixels: very many tiny ones are large together too.
    private const int PixelsOfAShape = 128;

    private readonly byte[] _direct = new byte[1 << 10];
    private readonly byte[] _refined = new byte[1 << 11];
    private readonly CancellationToken _cancellationToken;
    private readonly List<Shape> _shapes = [];
    private readonly long _maxPixels;
    private MaskNumbers _numbers = new();
    private ZpDecoder _decoder;
    private long _pixels;
    private int _imageWidth;
    private int _imageHeight;
    private int _records;
    private int _letters;

    private MaskDecoder(
        ReadOnlySpan<byte> data,
        IReadOnlyList<Shape>? inherited,
        long maxPixels,
        CancellationToken cancellationToken
    )
    {
        // The shapes of a dictionary are those of several pages.
        _maxPixels = Math.Min(maxPixels, MaxPixels / 4) * 4;
        _decoder = new ZpDecoder(data);
        _cancellationToken = cancellationToken;
        int count = 0;
        if (_numbers.Record.Read(ref _decoder, 0, 11) == 9)
        {
            count = _numbers.Inherited.Read(ref _decoder, 0, ZpNumber.Most);
            _numbers.Record.Read(ref _decoder, 0, 11);
        }

        _imageWidth = _numbers.Size.Read(ref _decoder, 0, ZpNumber.Most);
        _imageHeight = _numbers.Size.Read(ref _decoder, 0, ZpNumber.Most);
        byte flag = 0;
        if (_decoder.Read(ref flag) || count > (inherited?.Count ?? 0))
            throw DjvuFile.Damaged("a mask does not fit its dictionary");
        for (int i = 0; i < count; i++)
            _shapes.Add(inherited![i]);
    }

    /// <summary>Reads a dictionary.</summary>
    /// <param name="data">The bytes of its part (Djbz).</param>
    /// <param name="inherited">The dictionary it goes on from.</param>
    /// <param name="maxPixels">The most pixels a page may have.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal static List<Shape> ReadDictionary(
        ReadOnlySpan<byte> data,
        IReadOnlyList<Shape>? inherited,
        long maxPixels,
        CancellationToken cancellationToken
    )
    {
        var decoder = new MaskDecoder(data, inherited, maxPixels, cancellationToken);
        while (decoder.ReadRecord() is var record && record != 11)
        {
            if (record is 2 or 5)
                decoder._shapes.Add(decoder.ReadShape(isNew: record == 2).Crop());
            else if (record is not (9 or 10))
                throw DjvuFile.Damaged("a dictionary of shapes has what only a page may have");
        }

        return decoder._shapes;
    }

    /// <summary>Reads the mask of a page.</summary>
    /// <param name="data">The bytes of its part (Sjbz).</param>
    /// <param name="inherited">The dictionary of the page.</param>
    /// <param name="maxPixels">The most pixels a page may have.</param>
    /// <param name="findColour">Gives the place in the palette for the shape of a number; null without a palette.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal static PageMask ReadPage(
        ReadOnlySpan<byte> data,
        IReadOnlyList<Shape>? inherited,
        long maxPixels,
        Func<int, ushort>? findColour,
        CancellationToken cancellationToken
    )
    {
        var decoder = new MaskDecoder(data, inherited, maxPixels, cancellationToken);
        return decoder.ReadPage(maxPixels, findColour);
    }

    private PageMask ReadPage(long maxPixels, Func<int, ushort>? findColour)
    {
        // Without a size it is that of the first encoders.
        (_imageWidth, _imageHeight) = (_imageWidth == 0 ? 200 : _imageWidth, _imageHeight == 0 ? 200 : _imageHeight);
        if ((long)_imageWidth * _imageHeight > maxPixels)
            throw new ImageLimitExceededException($"A page has {_imageWidth}x{_imageHeight} pixels; the limit is {maxPixels}.");
        var page = new PageMask(_imageWidth, _imageHeight, findColour is not null);
        var places = new PlaceReader(_imageHeight);
        int placed = 0;
        while (ReadRecord() is var record && record != 11)
        {
            if (record is 9 or 10)
                continue;
            if (record is 0)
                throw DjvuFile.Damaged("a mask has an unknown part");
            Shape shape = record == 7 ? _shapes[ReadIndex()] : ReadShape(isNew: record is 1 or 2 or 3 or 8);
            if (record is not (2 or 5))
            {
                (long x, long y) =
                    record == 8
                        ? (
                            _numbers.Left.Read(ref _decoder, 1, _imageWidth) - 1L,
                            (long)_numbers.Top.Read(ref _decoder, 1, _imageHeight) - shape.Height
                        )
                        : places.Read(ref _decoder, _numbers, shape);
                page.Add(shape, x, _imageHeight - y - shape.Height, findColour?.Invoke(placed) ?? 0);
                placed++;
            }

            if (record is 1 or 2 or 4 or 5)
                _shapes.Add(shape.Crop());
        }

        return page;
    }

    // Gives the kind of the next record; the letters of a comment are read already.
    private int ReadRecord()
    {
        if (_decoder.IsPastEnd)
            throw DjvuFile.Damaged("a mask ends too early");
        if (++_records > MaxRecords)
            throw new ImageLimitExceededException("A mask has too many shapes.");
        if (_records % 64 == 0)
            _cancellationToken.ThrowIfCancellationRequested();
        int record = _numbers.Record.Read(ref _decoder, 0, 11);
        // Encoders do this now and then, so that what the decoders learned does not take too much memory.
        if (record == 9)
            _numbers = new MaskNumbers();
        if (record == 10)
        {
            int length = _numbers.CommentLength.Read(ref _decoder, 0, ZpNumber.Most);
            _letters += length;
            if (_letters > MaxCommentLetters)
                throw new ImageLimitExceededException("The comments of a mask are too long.");
            for (; length > 0 && !_decoder.IsPastEnd; length--)
                _numbers.CommentLetter.Read(ref _decoder, 0, 255);
        }

        return record;
    }

    private int ReadIndex() =>
        _shapes.Count == 0
            ? throw DjvuFile.Damaged("a mask names a shape that is not there")
            : _numbers.Index.Read(ref _decoder, 0, _shapes.Count - 1);

    private Shape ReadShape(bool isNew)
    {
        Shape? model = isNew ? null : _shapes[ReadIndex()];
        long width = model is null
                ? _numbers.Width.Read(ref _decoder, 0, ZpNumber.Most)
                : model.Width + (long)_numbers.WidthChange.Read(ref _decoder, ZpNumber.Least, ZpNumber.Most),
            height = model is null
                ? _numbers.Height.Read(ref _decoder, 0, ZpNumber.Most)
                : model.Height + (long)_numbers.HeightChange.Read(ref _decoder, ZpNumber.Least, ZpNumber.Most);
        if (width < 0 || height < 0)
            throw DjvuFile.Damaged("a shape has no size");
        _pixels += (width * height) + PixelsOfAShape;
        if (width * height > MaxShapePixels || _pixels > _maxPixels)
            throw new ImageLimitExceededException("The shapes of a mask have too many pixels.");
        if (width == 0 || height == 0)
            return new Shape((int)width, (int)height, []);
        return model is null ? ReadNew((int)width, (int)height) : ReadRefined((int)width, (int)height, model);
    }

    // Each pixel is told from ten before it: two in its row, five in the one above and three in that above.
    private Shape ReadNew(int width, int height)
    {
        byte[] pixels = new byte[width * height],
            rows = new byte[(width + 4) * 3];
        Span<byte> above2 = rows.AsSpan(0, width + 4),
            above = rows.AsSpan(width + 4, width + 4),
            row = rows.AsSpan((width + 4) * 2);
        ZpDecoder decoder = _decoder;
        for (int y = 0; y < height; y++)
        {
            CheckRow(in decoder, y);
            int context = (above2[2] << 8) | (above2[3] << 7) | (above[2] << 4) | (above[3] << 3) | (above[4] << 2);
            // The buffers have two empty pixels on either side.
            for (int x = 2; x < width + 2; x++)
            {
                int bit = decoder.Read(ref _direct[context]) ? 1 : 0;
                row[x] = (byte)bit;
                context = ((context << 1) & 0x37A) | bit;
                if (x + 3 < row.Length)
                    context |= above[x + 3] << 2;
                if (x + 2 < row.Length)
                    context |= above2[x + 2] << 7;
            }

            row.Slice(2, width).CopyTo(pixels.AsSpan(y * width));
            Span<byte> free = above2;
            above2 = above;
            above = row;
            row = free;
        }

        _decoder = decoder;
        return new Shape(width, height, pixels);
    }

    // Each pixel is told from four before it and seven of the model around it, whose middle lies on that of the shape.
    private Shape ReadRefined(int width, int height, Shape model)
    {
        int size = width + 4,
            down = (model.Height - 1 - ((model.Height - 1) >> 1)) - (height - 1 - ((height - 1) >> 1)),
            right = ((model.Width - 1) >> 1) - ((width - 1) >> 1);
        byte[] pixels = new byte[width * height],
            rows = new byte[size * 5];
        Span<byte> above = rows.AsSpan(0, size),
            row = rows.AsSpan(size, size),
            model0 = rows.AsSpan(size * 2, size),
            model1 = rows.AsSpan(size * 3, size),
            model2 = rows.AsSpan(size * 4, size);
        CopyRow(model, down - 1, right, model0);
        CopyRow(model, down, right, model1);
        CopyRow(model, down + 1, right, model2);
        ZpDecoder decoder = _decoder;
        for (int y = 0; y < height; y++)
        {
            CheckRow(in decoder, y);
            int context =
                (above[1] << 9)
                | (above[2] << 8)
                | (model1[0] << 5)
                | (model1[1] << 4)
                | (model1[2] << 3)
                | (model2[0] << 2)
                | (model2[1] << 1)
                | model2[2];
            // The buffers have one empty pixel in front and three behind.
            for (int x = 1; x <= width; x++)
            {
                context |= model0[x] << 6;
                int bit = decoder.Read(ref _refined[context]) ? 1 : 0;
                row[x] = (byte)bit;
                context = ((context << 1) & 0x636) | (above[x + 2] << 8) | (bit << 7) | (model1[x + 2] << 3) | model2[x + 2];
            }

            row.Slice(1, width).CopyTo(pixels.AsSpan(y * width));
            Span<byte> free = above;
            above = row;
            row = free;
            free = model0;
            model0 = model1;
            model1 = model2;
            model2 = free;
            CopyRow(model, down + y + 2, right, model2);
        }

        _decoder = decoder;
        return new Shape(width, height, pixels);
    }

    // Large shapes are where damaged data costs time.
    private readonly void CheckRow(in ZpDecoder decoder, int y)
    {
        if (y % 64 != 0)
            return;
        _cancellationToken.ThrowIfCancellationRequested();
        if (decoder.IsPastEnd)
            throw DjvuFile.Damaged("a mask ends too early");
    }

    // The first place of the row is the pixel before the shape's first one.
    private static void CopyRow(Shape model, int y, int right, Span<byte> row)
    {
        row.Clear();
        if (y < 0 || y >= model.Height)
            return;
        int from = right - 1,
            skipped = Math.Max(-from, 0),
            start = Math.Max(from, 0),
            count = Math.Min(model.Width - start, row.Length - skipped);
        if (count > 0)
            model.Pixels.AsSpan((y * model.Width) + start, count).CopyTo(row[skipped..]);
    }
}
