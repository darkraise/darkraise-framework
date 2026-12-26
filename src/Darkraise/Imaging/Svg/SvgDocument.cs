using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Svg;

/// <summary>What an SVG document says of itself: its intrinsic size and the elements it holds.</summary>
/// <param name="Width">The intrinsic width in CSS pixels: the root's width in an absolute unit, else the viewBox's.</param>
/// <param name="Height">The intrinsic height in CSS pixels.</param>
/// <param name="ViewBox">The root's viewBox, when it has a valid one.</param>
/// <param name="ElementNames">The local names of the SVG elements, each once, in document order.</param>
public sealed record SvgDocumentInfo(double Width, double Height, RectD? ViewBox, IReadOnlyList<string> ElementNames)
{
    /// <summary>The elements of the document <paramref name="rasterizer"/> does not draw, in document order.</summary>
    public IReadOnlyList<string> UnsupportedBy(ISvgRasterizer rasterizer)
    {
        ArgumentNullException.ThrowIfNull(rasterizer);
        return [.. ElementNames.Where(name => !rasterizer.SupportedElements.Contains(name))];
    }
}

/// <summary>Reads SVG documents without drawing them; drawing is an <see cref="ISvgRasterizer"/>'s.</summary>
public static class SvgDocument
{
    /// <summary>The SVG namespace.</summary>
    public const string Namespace = "http://www.w3.org/2000/svg";

    /// <summary>The largest document read: 32 MB.</summary>
    public const int MaxBytes = 32 * 1024 * 1024;

    // What a document's entities may grow to.
    private const int MaxEntityCharacters = 1 << 20;

    /// <summary>The size of a document that states none, as for any replaced element in CSS.</summary>
    public const double DefaultWidth = 300;

    /// <inheritdoc cref="DefaultWidth"/>
    public const double DefaultHeight = 150;

    // A document of this many pixels a side has no sensible intrinsic size; it is held to it.
    private const double MaxIntrinsic = SvgRasterRequest.MaxSide;

    /// <summary>The format of every rasterised SVG: 8-bit BGRA with premultiplied alpha.</summary>
    public static PixelFormat PixelFormat { get; } =
        new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Bgr);

    /// <summary>Whether <paramref name="path"/> names an SVG file by its extension.</summary>
    public static bool IsSvgPath(string path) =>
        Path.GetExtension(path.AsSpan()).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads the root's size and the names of the elements. Nothing a document type declaration names outside the
    /// document is read: when it declares an external entity, a document that refers to any entity fails as malformed.
    /// </summary>
    /// <exception cref="MalformedFileException">The bytes are not well-formed XML, or the root is not an <c>svg</c> element.</exception>
    /// <exception cref="ImageLimitExceededException">The document is larger than <see cref="MaxBytes"/>.</exception>
    public static SvgDocumentInfo Read(ReadOnlyMemory<byte> document, CancellationToken cancellationToken = default)
    {
        try
        {
            using XmlReader reader = OpenXml(document);
            return ReadElements(reader, cancellationToken);
        }
        catch (XmlException exception)
        {
            throw new MalformedFileException($"The SVG document is not well-formed XML: {exception.Message}", exception);
        }
    }

    // XmlReader is given text, never bytes: its own byte decoding switches encoding at the XML declaration and
    // throws ArgumentOutOfRangeException on invalid bytes there (svg-read crash-36e17195d4da). A byte-order mark
    // still selects UTF-16 or UTF-32; anything else is read as UTF-8, invalid bytes as U+FFFD, which changes no
    // element name or size attribute, all of which are ASCII.
    private static StreamReader OpenText(ReadOnlyMemory<byte> document)
    {
        if (document.Length > MaxBytes)
            throw new ImageLimitExceededException(
                $"The SVG document is {document.Length:N0} bytes; at most {MaxBytes:N0} are read."
            );

        byte[] array;
        int offset;
        if (MemoryMarshal.TryGetArray(document, out ArraySegment<byte> segment))
            (array, offset) = (segment.Array!, segment.Offset);
        else
            (array, offset) = (document.ToArray(), 0);
        return new StreamReader(
            new MemoryStream(array, offset, document.Length, writable: false),
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true
        );
    }

    /// <summary>
    /// A reader that has not passed the root yet. It expands the entities a document declares with a text of its own,
    /// as editors write their namespaces, and refuses every entity of a document that declares an external one: another
    /// drawing engine given the same bytes might fetch it.
    /// </summary>
    internal static XmlReader OpenXml(ReadOnlyMemory<byte> document)
    {
        XmlReader reader = Open(DtdProcessing.Parse);
        try
        {
            while (reader.Read() && reader.NodeType is not (XmlNodeType.Element or XmlNodeType.DocumentType)) { }
            if (reader.NodeType != XmlNodeType.DocumentType || !DeclaresExternal(reader.Value))
                return reader;
        }
        catch
        {
            reader.Dispose();
            throw;
        }

        reader.Dispose();
        return Open(DtdProcessing.Ignore);

        XmlReader Open(DtdProcessing processing) =>
            XmlReader.Create(
                OpenText(document),
                new XmlReaderSettings
                {
                    CloseInput = true,
                    DtdProcessing = processing,
                    XmlResolver = null,
                    IgnoreComments = true,
                    IgnoreProcessingInstructions = true,
                    MaxCharactersInDocument = MaxBytes,
                    MaxCharactersFromEntities = MaxEntityCharacters,
                }
            );
    }

    private static bool DeclaresExternal(string subset) =>
        subset.Contains("SYSTEM", StringComparison.Ordinal) || subset.Contains("PUBLIC", StringComparison.Ordinal);

    private static SvgDocumentInfo ReadElements(XmlReader reader, CancellationToken cancellationToken)
    {
        if (reader.MoveToContent() != XmlNodeType.Element || reader.LocalName != "svg" || !IsSvg(reader.NamespaceURI, ""))
            throw new MalformedFileException("The document's root is not an SVG svg element.");

        // A root without the namespace is read as SVG, as Direct2D and most editors read it.
        string rootNamespace = reader.NamespaceURI;
        (double width, double height, RectD? viewBox) = Size(
            reader.GetAttribute("width"),
            reader.GetAttribute("height"),
            reader.GetAttribute("viewBox")
        );
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int nodes = 0;
        do
        {
            if ((++nodes & 1023) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            if (reader.NodeType == XmlNodeType.Element && IsSvg(reader.NamespaceURI, rootNamespace) && seen.Add(reader.LocalName))
                names.Add(reader.LocalName);
        } while (reader.Read());

        return new SvgDocumentInfo(width, height, viewBox, names);
    }

    private static bool IsSvg(string elementNamespace, string rootNamespace) =>
        elementNamespace == Namespace || (elementNamespace.Length == 0 && rootNamespace.Length == 0);

    private static (double Width, double Height, RectD? ViewBox) Size(string? widthText, string? heightText, string? viewBoxText)
    {
        double? width = Length(widthText);
        double? height = Length(heightText);
        RectD? viewBox = ViewBoxOf(viewBoxText);
        double? ratio = viewBox is { } box ? box.Width / box.Height : null;

        (double w, double h) = (width, height, ratio) switch
        {
            ({ } w1, { } h1, _) => (w1, h1),
            ({ } w2, null, { } r2) => (w2, w2 / r2),
            (null, { } h3, { } r3) => (h3 * r3, h3),
            (null, null, not null) => (viewBox!.Value.Width, viewBox.Value.Height),
            ({ } w4, null, null) => (w4, DefaultHeight),
            (null, { } h5, null) => (DefaultWidth, h5),
            _ => (DefaultWidth, DefaultHeight),
        };
        return (Hold(w), Hold(h), viewBox);
    }

    private static double Hold(double length) => Math.Clamp(length, 1, MaxIntrinsic);

    // An absolute length in CSS pixels; null for a percentage, a relative unit, zero or anything unreadable.
    private static double? Length(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        ReadOnlySpan<char> span = text.AsSpan().Trim();
        int end = span.Length;
        while (end > 0 && char.IsAsciiLetter(span[end - 1]))
            end--;
        double perUnit = span[end..] switch
        {
            "" or "px" => 1,
            "pt" => 96d / 72,
            "pc" => 16,
            "mm" => 96 / 25.4,
            "cm" => 96 / 2.54,
            "in" => 96,
            _ => 0,
        };
        if (perUnit == 0 || !double.TryParse(span[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            return null;

        double pixels = value * perUnit;
        return double.IsFinite(pixels) && pixels > 0 ? pixels : null;
    }

    private static RectD? ViewBoxOf(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        string[] parts = text.Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4)
            return null;

        Span<double> values = stackalloc double[4];
        for (int i = 0; i < 4; i++)
        {
            if (
                !double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])
                || !double.IsFinite(values[i])
            )
                return null;
        }

        return values[2] > 0 && values[3] > 0 ? new RectD(values[0], values[1], values[2], values[3]) : null;
    }
}
