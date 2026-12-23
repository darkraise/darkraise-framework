namespace Darkraise.Imaging.Codecs.Jbig2;

// A page's size and resolution. Height is the page's own even where the file gives it only through its stripes. The
// resolutions are in pixels per metre, 0 where the file gives none.
internal readonly record struct Jbig2Page(int Width, int Height, uint ResolutionX, uint ResolutionY);

// A JBIG2 file, or one page of a PDF's JBIG2Decode stream: the segment headers read and checked, the pages decoded one
// at a time. The memory passed in is read until the last page is decoded and never written. Not thread safe.
internal sealed class Jbig2Document
{
    private readonly DecodeLimits _limits;
    private readonly List<Jbig2PageSegments> _pages;
    private readonly Dictionary<uint, Jbig2Segment> _byNumber;
    private readonly Jbig2SegmentCache _shared;

    private Jbig2Document(DecodeLimits limits, List<Jbig2PageSegments> pages, Dictionary<uint, Jbig2Segment> byNumber)
    {
        _limits = limits;
        _pages = pages;
        _byNumber = byNumber;
        _shared = new Jbig2SegmentCache(limits.MaxDecompressedBytes);
        Pages = pages.ConvertAll(page => page.FindHeight(limits));
    }

    // The pages in the order of their page information segments, at least one and at most DecodeLimits.MaxFrames, every
    // size within the limits.
    public IReadOnlyList<Jbig2Page> Pages { get; }

    // What the dictionaries and tables kept for later pages cost, at most DecodeLimits.MaxDecompressedBytes.
    internal long SharedUnits => _shared.Units;

    // Reads every segment header of a sequential or random access file, without decoding anything.
    public static Jbig2Document Open(ReadOnlyMemory<byte> file, DecodeLimits limits, CancellationToken cancellationToken) =>
        Create(Jbig2SegmentReader.ReadFile(file, new Jbig2Work(limits, cancellationToken)), limits);

    // Reads the streams a PDF image holds (ISO 32000-1, 7.4.7): globals is the JBIG2Globals stream or empty, page the
    // image's own. The result has one page. It is JBIG2's polarity, 1 black, which JBIG2Decode's output inverts.
    public static Jbig2Document OpenEmbedded(
        ReadOnlyMemory<byte> globals,
        ReadOnlyMemory<byte> page,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        Jbig2Document document = Create(
            Jbig2SegmentReader.ReadEmbedded(globals, page, new Jbig2Work(limits, cancellationToken)),
            limits
        );
        return document.Pages.Count == 1
            ? document
            : throw new MalformedFileException($"The JBIG2 stream of one image holds {document.Pages.Count} pages.");
    }

    // Decodes the page at an index of Pages into a new bitmap of its size, within DecodeLimits.MaxDecompressedBytes of
    // work. A dictionary or table that belongs to no page is kept for later calls with what its decode was charged, and
    // each page that uses it is charged that again, so a page's outcome does not depend on the calls before it. What is
    // kept cost MaxDecompressedBytes in all at most; one past that, and everything else, is dropped with the page.
    public Jbig2Bitmap Decode(int index, CancellationToken cancellationToken) =>
        Decode(index, Jbig2SegmentProcedures.Default, cancellationToken);

    // Decode with other procedures, the same ones for every page of a document.
    internal Jbig2Bitmap Decode(int index, Jbig2SegmentProcedures procedures, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, _pages.Count);
        var work = new Jbig2Work(_limits, cancellationToken);
        return new Jbig2PageDecoder(_pages[index], _byNumber, _shared, procedures, work, cancellationToken).Decode();
    }

    private static Jbig2Document Create(List<Jbig2Segment> segments, DecodeLimits limits)
    {
        var pages = new List<Jbig2PageSegments>();
        var byAssociation = new Dictionary<uint, Jbig2PageSegments>();
        var byNumber = new Dictionary<uint, Jbig2Segment>();
        foreach (Jbig2Segment segment in segments)
        {
            RefuseUnsupported(segment);

            // Nothing is decoded from these, and encoders give the ends of page and file the wrong page or none.
            if (
                segment.Type
                is Jbig2SegmentType.EndOfPage
                    or Jbig2SegmentType.EndOfFile
                    or Jbig2SegmentType.Profiles
                    or Jbig2SegmentType.Extension
            )
            {
                continue;
            }

            // Encoders give one number to several segments no other refers to. The first is meant.
            byNumber.TryAdd(segment.Number, segment);
            if (segment.Page == 0)
            {
                if (segment.IsRegion || segment.Type == Jbig2SegmentType.PageInformation)
                {
                    throw segment.Malformed($"of type {(int)segment.Type} belongs to no page");
                }

                continue;
            }

            if (!byAssociation.TryGetValue(segment.Page, out Jbig2PageSegments? page))
            {
                if (byAssociation.Count >= limits.MaxFrames)
                {
                    throw new ImageLimitExceededException($"The JBIG2 file has more than {limits.MaxFrames} pages, the limit.");
                }

                page = new Jbig2PageSegments();
                byAssociation.Add(segment.Page, page);
            }

            if (segment.Type == Jbig2SegmentType.PageInformation)
            {
                page.ReadInformation(segment, limits);
                pages.Add(page);
            }
            else if (segment.IsRegion && page.Page is null)
            {
                throw segment.Malformed($"is a region of page {segment.Page}, which no page information before it opens");
            }

            page.Segments.Add(segment);
        }

        return pages.Count > 0
            ? new Jbig2Document(limits, pages, byNumber)
            : throw new MalformedFileException("The JBIG2 data holds no page.");
    }

    private static void RefuseUnsupported(Jbig2Segment segment)
    {
        if (!Enum.IsDefined(segment.Type))
        {
            throw new UnsupportedFormatException($"JBIG2 segment {segment.Number} has the reserved type {(int)segment.Type}.");
        }

        // 7.4.14: bit 31 marks an extension the page cannot be decoded without. The defined ones, comments, never are.
        if (segment.Type == Jbig2SegmentType.Extension)
        {
            uint extension = new Jbig2SegmentFields(segment).ReadUInt32();
            if (extension >= 0x8000_0000)
            {
                throw new UnsupportedFormatException(
                    $"JBIG2 segment {segment.Number} is an extension of the unknown type 0x{extension:X8} marked necessary."
                );
            }
        }
    }
}
