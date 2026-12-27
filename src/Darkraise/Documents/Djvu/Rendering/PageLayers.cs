using System.Buffers.Binary;
using Darkraise.Documents.Djvu.Mask;
using Darkraise.Documents.Djvu.Wavelets;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.IO.Compression;

namespace Darkraise.Documents.Djvu.Rendering;

/// <summary>What a page is made of: its ground, the colours of what is written on it, and where that is.</summary>
internal sealed class PageLayers
{
    // Pictures are smaller than the masks over them, and take more memory for each pixel.
    private const long MaxPicturePixels = 1L << 26;

    // A picture may be larger than its page, but not by so much that it takes more than the page may.
    private const long MaxFreePixels = 1L << 20;

    // A page has one of its own at most, and that goes on from a shared one.
    private const int MaxDictionaries = 4;

    private static readonly CodecRegistry s_codecs = CodecRegistry.CreateDefault();

    internal ColourPlane? Ground { get; private set; }

    internal ColourPlane? Ink { get; private set; }

    internal PageMask? Mask { get; private set; }

    internal Palette? Palette { get; private set; }

    internal static PageLayers Read(DjvuPage page, DjvuDocument document, CancellationToken cancellationToken)
    {
        long pagePixels = (long)page.Info.Width * page.Info.Height,
            maxPixels = Math.Min(page.Options.MaxPixels, Math.Max(pagePixels * 4, MaxFreePixels)),
            maxPicture = Math.Min(maxPixels, MaxPicturePixels),
            maxBytes = page.Options.MaxPartBytes;
        List<DjvuPart> parts = page.GetParts();
        var layers = new PageLayers();
        if (parts.Find(part => part.Name == "FGbz") is { Name: not null } colours)
            layers.Palette = Palette.Read(colours.Read(), maxBytes);
        WaveletPicture ground = new(maxPicture),
            ink = new(maxPicture);
        List<Shape>? shapes = null;
        int dictionaries = 0;
        foreach (DjvuPart part in parts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (part.Name)
            {
                case "Djbz":
                    if (++dictionaries > MaxDictionaries)
                        throw new ImageLimitExceededException("A page of the DjVu file has too many dictionaries.");
                    shapes = ReadShapes(part.Read(), shapes, document, page.Options.MaxPixels, cancellationToken);
                    break;
                case "Sjbz" when layers.Mask is null:
                    layers.Mask = MaskDecoder.ReadPage(
                        part.Read(),
                        shapes,
                        maxPixels,
                        layers.Palette is { } palette ? palette.Find : null,
                        cancellationToken
                    );
                    break;
                case "Smmr" when layers.Mask is null:
                    layers.Mask = ReadFax(part.Read(), maxPixels, cancellationToken);
                    break;
                case "BG44" or "BM44" or "PM44":
                    Add(ground, part, cancellationToken);
                    break;
                case "FG44" when ink.IsEmpty:
                    Add(ink, part, cancellationToken);
                    break;
                case "BGjp" or "BG2k" when layers.Ground is null:
                    layers.Ground = ReadPicture(part.Read(), maxPicture, cancellationToken);
                    break;
                case "FGjp" or "FG2k" when layers.Ink is null:
                    layers.Ink = ReadPicture(part.Read(), maxPicture, cancellationToken);
                    break;
            }
        }

        if (!ground.IsEmpty)
            layers.Ground = ground.Restore(cancellationToken);
        if (!ink.IsEmpty)
            layers.Ink = ink.Restore(cancellationToken);
        return layers;
    }

    private static List<Shape> ReadShapes(
        byte[] data,
        List<Shape>? inherited,
        DjvuDocument document,
        long maxPixels,
        CancellationToken cancellationToken
    )
    {
        if (inherited is null && document.SharedShapes is { } shared && shared.Data.AsSpan().SequenceEqual(data))
            return shared.Shapes;
        List<Shape> shapes = MaskDecoder.ReadDictionary(data, inherited, maxPixels, cancellationToken);
        if (inherited is null)
            document.SharedShapes = (data, shapes);
        return shapes;
    }

    // Each part makes the picture better, so what came before a damaged one can be shown.
    private static void Add(WaveletPicture picture, DjvuPart part, CancellationToken cancellationToken)
    {
        try
        {
            picture.Add(part.Read(), cancellationToken);
        }
        catch (MalformedFileException) when (!picture.IsEmpty) { }
    }

    private static PageMask ReadFax(byte[] data, long maxPixels, CancellationToken cancellationToken)
    {
        if (data.Length < 8 || !data.AsSpan().StartsWith("MMR"u8))
            throw DjvuFile.Damaged("a fax page has no size");
        if ((data[3] & 2) != 0)
            throw new UnsupportedFormatException("A page of the DjVu file is a fax in stripes.");
        bool isInverted = (data[3] & 1) != 0;
        (int width, int height) = (
            BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4)),
            BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(6))
        );
        if (width == 0 || height == 0)
            throw DjvuFile.Damaged("a fax page has no size");
        if ((long)width * height > maxPixels)
            throw new ImageLimitExceededException($"A page has {width}x{height} pixels; the limit is {maxPixels}.");
        var mask = new PageMask(width, height, hasColours: false);
        var decoder = new CcittFaxDecoder(data.AsMemory(8), new CcittFaxOptions(CcittFaxCoding.Group4), width);
        byte[] line = new byte[(width + 7) / 8];
        for (int y = 0; y < height; y++)
        {
            if (y % 64 == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (decoder.ReadLine(line) == CcittFaxLine.PastEnd)
                break;
            Span<byte> row = mask.Pixels.AsSpan(y * width, width);
            for (int x = 0; x < width; x++)
                row[x] = (byte)(((line[x >> 3] >> (7 - (x & 7))) & 1) ^ (isInverted ? 1 : 0));
        }

        return mask;
    }

    private static ColourPlane ReadPicture(byte[] data, long maxPixels, CancellationToken cancellationToken)
    {
        using PixelBuffer picture = s_codecs.DecodeToBuffer(
            ByteSource.FromMemory(data),
            limits: new DecodeLimits { MaxPixels = maxPixels },
            target: PixelFormat.Rgba8,
            cancellationToken: cancellationToken
        );
        var plane = new ColourPlane(picture.Width, picture.Height);
        for (int y = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> from = picture.GetRow(0, y);
            Span<byte> to = plane.Row(y);
            for (int x = 0; x < picture.Width; x++)
                from.Slice(x * 4, 3).CopyTo(to[(x * 3)..]);
        }

        return plane;
    }
}
