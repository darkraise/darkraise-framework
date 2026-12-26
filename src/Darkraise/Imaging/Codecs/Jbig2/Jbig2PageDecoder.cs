using System.Diagnostics;

namespace Darkraise.Imaging.Codecs.Jbig2;

// Decodes one page (T.88 clause 8): its segments and the dictionaries and tables of no page they use, in the document's
// order. A reference leads to an earlier segment, so what a segment needs is there when its turn comes, and no chain of
// references recurses.
internal sealed partial class Jbig2PageDecoder(
    Jbig2PageSegments page,
    Dictionary<uint, Jbig2Segment> byNumber,
    Jbig2SegmentCache shared,
    Jbig2SegmentProcedures procedures,
    Jbig2Work work,
    CancellationToken cancellationToken
)
{
    private const int ReferencesBetweenChecks = 1 << 16;

    // By Jbig2Segment.Index: a Jbig2PageSymbols, a list of patterns, a Jbig2HuffmanTable or an intermediate region's
    // bitmap.
    private readonly Dictionary<int, object> _results = [];

    public Jbig2Bitmap Decode()
    {
        List<Jbig2Segment> segments = FindSegments();
        Jbig2Page size = page.Page!.Value;
        work.ChargeBitmap(size.Width, size.Height);
        var bitmap = new Jbig2Bitmap(size.Width, size.Height);
        if (page.Black)
        {
            bitmap.Fill(true);
        }

        foreach (Jbig2Segment segment in segments)
        {
            work.Check(Jbig2Checkpoint.Segment, segment.Number);
            if (segment.Page != 0)
            {
                DecodeSegment(segment, bitmap);
            }
            else if (shared.TryGet(segment, out Jbig2SegmentCache.Entry entry))
            {
                work.ChargeRepeated(entry.Cost);
                _results.Add(segment.Index, entry.Result);
            }
            else
            {
                long before = work.Spent;
                DecodeSegment(segment, bitmap);
                if (RefersToKept(segment))
                {
                    shared.Add(segment, new Jbig2SegmentCache.Entry(_results[segment.Index], work.Spent - before));
                }
            }
        }

        return bitmap;
    }

    // The page's segments and every segment of no page that one of them refers to, directly or through another.
    private List<Jbig2Segment> FindSegments()
    {
        List<Jbig2Segment> segments = [.. page.Segments];
        var found = new HashSet<int>();
        for (int i = 0; i < segments.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (Jbig2Segment target in FindTargets(segments[i]))
            {
                if (target.Page == 0 && found.Add(target.Index))
                {
                    segments.Add(target);
                }
            }
        }

        segments.Sort((a, b) => a.Index.CompareTo(b.Index));
        return segments;
    }

    // A segment can name another millions of times, and one of no page is looked at for every page that uses it, so its
    // references are followed once a document. They are charged each time: a page costs the same whichever comes first.
    private Jbig2Segment[] FindTargets(Jbig2Segment segment)
    {
        int references =
            segment.DecodedReferences
            ?? throw segment.Malformed($"of type {(int)segment.Type} refers to {segment.ReferenceCount} segments, not one");
        work.ChargeSteps(references);
        if (segment.Targets is null)
        {
            var targets = new HashSet<Jbig2Segment>();
            for (int i = 0; i < references; i++)
            {
                CheckAt(i);
                targets.Add(FindTarget(segment, segment.Reference(i)));
            }

            segment.Targets = [.. targets];
        }

        return segment.Targets;
    }

    // A dictionary can hand on bitmaps of the ones it refers to, which only their costs account for: kept without them it
    // would hold memory the cache does not count.
    private bool RefersToKept(Jbig2Segment segment) => Array.TrueForAll(segment.Targets!, target => shared.TryGet(target, out _));

    // 7.2.5 and 7.3: a segment refers to earlier ones of its own page or of none, and only to types it can use.
    private Jbig2Segment FindTarget(Jbig2Segment segment, uint number)
    {
        if (!byNumber.TryGetValue(number, out Jbig2Segment? target))
        {
            throw segment.Malformed($"refers to segment {number}, which is missing or holds nothing to decode");
        }

        if (number >= segment.Number || target.Index >= segment.Index)
        {
            throw segment.Malformed($"refers to segment {number}, which does not come before it");
        }

        if (target.Page != 0 && target.Page != segment.Page)
        {
            throw segment.Malformed($"of page {segment.Page} refers to segment {number} of page {target.Page}");
        }

        return segment.MayReferTo(target.Type)
            ? target
            : throw segment.Malformed($"of type {(int)segment.Type} refers to segment {number} of type {(int)target.Type}");
    }

    // A segment may refer to more others than can be looked at between two of the work's checkpoints.
    private void CheckAt(int reference)
    {
        if (reference % ReferencesBetweenChecks == 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private object Result(Jbig2Segment segment, int reference) => _results[byNumber[segment.Reference(reference)].Index];

    private void DecodeSegment(Jbig2Segment segment, Jbig2Bitmap bitmap)
    {
        work.Charge(Jbig2Work.SegmentUnits);
        switch (segment.Type)
        {
            case Jbig2SegmentType.SymbolDictionary:
                _results.Add(segment.Index, DecodeSymbols(segment));
                break;
            case Jbig2SegmentType.PatternDictionary:
                _results.Add(segment.Index, DecodePatterns(segment));
                break;
            case Jbig2SegmentType.Tables:
                _results.Add(segment.Index, procedures.Table(segment.Data, work));
                break;
            default:
                if (segment.IsRegion)
                {
                    DecodeRegion(segment, bitmap);
                }

                break;
        }
    }

    // 8.2, step 5. The page's flags name an operator too, and can promise that every region uses it, which only tells a
    // decoder that the regions may be reordered: a region is combined with its own.
    private void DecodeRegion(Jbig2Segment segment, Jbig2Bitmap bitmap)
    {
        var fields = new Jbig2SegmentFields(segment);
        Jbig2Region region = fields.ReadRegion(work.Limits);
        if (region.Height == 0)
        {
            return;
        }

        Jbig2Operator op = region.Operator;
        Jbig2Bitmap result;
        switch (segment.Type)
        {
            case Jbig2SegmentType.IntermediateText or Jbig2SegmentType.ImmediateText or Jbig2SegmentType.ImmediateLosslessText:
                result = DecodeText(segment, region, ref fields);
                break;
            case Jbig2SegmentType.IntermediateHalftone
            or Jbig2SegmentType.ImmediateHalftone
            or Jbig2SegmentType.ImmediateLosslessHalftone:
                result = DecodeHalftone(segment, region, ref fields);
                break;
            case Jbig2SegmentType.IntermediateGeneric
            or Jbig2SegmentType.ImmediateGeneric
            or Jbig2SegmentType.ImmediateLosslessGeneric:
                result = DecodeGeneric(segment, region, ref fields);
                break;
            case Jbig2SegmentType.IntermediateRefinement
            or Jbig2SegmentType.ImmediateRefinement
            or Jbig2SegmentType.ImmediateLosslessRefinement:
                Jbig2Bitmap reference;
                if (segment.ReferenceCount > 0)
                {
                    reference = (Jbig2Bitmap)Result(segment, 0);
                }
                else
                {
                    // It refines the page, and what it gives takes the place of what was there.
                    reference = CutOut(bitmap, region);
                    op = Jbig2Operator.Replace;
                }

                result = DecodeRefinement(segment, region, reference, ref fields);
                break;
            default:
                throw new UnreachableException();
        }

        if (segment.IsIntermediate)
        {
            _results.Add(segment.Index, result);
        }
        else
        {
            bitmap.Compose(result, region.X, region.Y, op, work);
        }
    }

    // The part of the page a region covers, white where the region lies outside it.
    private Jbig2Bitmap CutOut(Jbig2Bitmap bitmap, Jbig2Region region)
    {
        work.ChargeBitmap(region.Width, region.Height);
        var part = new Jbig2Bitmap(region.Width, region.Height);
        part.Compose(bitmap, -region.X, -region.Y, Jbig2Operator.Replace, work);
        return part;
    }
}
