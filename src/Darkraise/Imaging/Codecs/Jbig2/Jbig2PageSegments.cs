namespace Darkraise.Imaging.Codecs.Jbig2;

// One page association: its segments in the document's order, and what its page information says once that is read. The
// segments of several pages may alternate, and a page's dictionaries may come before its page information.
internal sealed class Jbig2PageSegments
{
    private const uint UnknownHeight = uint.MaxValue;

    public List<Jbig2Segment> Segments { get; } = [];

    // Null until the page information is read.
    public Jbig2Page? Page { get; private set; }

    // The page's colour before any region.
    public bool Black { get; private set; }

    private bool HeightUnknown { get; set; }

    // 7.4.8. A page of unknown height has height 0 until FindHeight.
    public void ReadInformation(Jbig2Segment segment, DecodeLimits limits)
    {
        if (Page is not null)
        {
            throw segment.Malformed($"gives page {segment.Page} a second page information");
        }

        var fields = new Jbig2SegmentFields(segment);
        uint width = fields.ReadUInt32();
        uint height = fields.ReadUInt32();
        uint resolutionX = fields.ReadUInt32();
        uint resolutionY = fields.ReadUInt32();
        byte flags = fields.ReadByte();
        bool striped = (fields.ReadUInt16() & 0x8000) != 0;
        HeightUnknown = height == UnknownHeight;
        if (width == 0 || height == 0)
        {
            throw segment.Malformed($"gives a page of {width}x{height} pixels");
        }

        if (HeightUnknown && !striped)
        {
            throw segment.Malformed("gives no page height, which only a striped page may do");
        }

        Jbig2SegmentFields.CheckSize(limits, width, HeightUnknown ? 0 : height);
        Page = new Jbig2Page((int)width, HeightUnknown ? 0 : (int)height, resolutionX, resolutionY);
        Black = (flags & 4) != 0;
    }

    // A page of unknown height ends with its last stripe (7.4.10). What a file draws after that one, or without any, still
    // counts where it reaches lower.
    public Jbig2Page FindHeight(DecodeLimits limits)
    {
        Jbig2Page page = Page!.Value;
        if (!HeightUnknown)
        {
            return page;
        }

        int stripe = Segments.FindLastIndex(segment => segment.Type == Jbig2SegmentType.EndOfStripe);
        long height = stripe < 0 ? 0 : new Jbig2SegmentFields(Segments[stripe]).ReadUInt32() + 1L;
        foreach (Jbig2Segment segment in Segments.Skip(stripe + 1))
        {
            if (segment.IsRegion && !segment.IsIntermediate)
            {
                Jbig2Region region = new Jbig2SegmentFields(segment).ReadRegion(limits);
                height = Math.Max(height, (long)region.Y + region.Height);
            }
        }

        if (height == 0)
        {
            throw new MalformedFileException("A JBIG2 page of unknown height has neither a stripe nor a region.");
        }

        Jbig2SegmentFields.CheckSize(limits, (uint)page.Width, height);
        page = page with { Height = (int)height };
        Page = page;
        return page;
    }
}
