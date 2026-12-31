namespace Darkraise.Text.Fonts.Subsetting;

// Collects the entries of a CFF INDEX: write one to Data, then end it.
internal sealed class CffIndexWriter
{
    private readonly List<int> _ends = [];

    public SubsetWriter Data { get; } = new();

    public int Count => _ends.Count;

    public void End() => _ends.Add(Data.Length);

    public void WriteTo(SubsetWriter target)
    {
        target.WriteUInt16(Count);
        if (Count == 0)
            return;
        // Offsets count from the byte before the first entry.
        int offsetBytes = Data.Length switch
        {
            < 0xFF => 1,
            < 0xFFFF => 2,
            < 0xFFFFFF => 3,
            _ => 4,
        };
        target.WriteByte(offsetBytes);
        foreach (int end in _ends.Prepend(0))
        {
            for (int shift = 8 * (offsetBytes - 1); shift >= 0; shift -= 8)
                target.WriteByte((end + 1) >> shift);
        }

        target.Write(Data.Written);
    }
}
