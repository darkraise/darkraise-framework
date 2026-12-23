namespace Darkraise.Imaging.Codecs.Jbig2;

// The decoded dictionaries and tables of no page, kept for the document's later pages with what decoding each cost. A
// unit of cost is at least the bit it stands for, so the bound on the costs bounds the memory. One that does not fit any
// more is not kept.
internal sealed class Jbig2SegmentCache(long capacity)
{
    private readonly Dictionary<int, Entry> _entries = [];

    // The costs of all that is kept.
    public long Units { get; private set; }

    public bool TryGet(Jbig2Segment segment, out Entry entry) => _entries.TryGetValue(segment.Index, out entry);

    public void Add(Jbig2Segment segment, Entry entry)
    {
        if (entry.Cost <= capacity - Units)
        {
            _entries.Add(segment.Index, entry);
            Units += entry.Cost;
        }
    }

    public readonly record struct Entry(object Result, long Cost);
}
