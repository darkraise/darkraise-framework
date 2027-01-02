using System.Text;
using System.Text.Unicode;
using Darkraise.Imaging.Metadata.Iptc;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata;

/// <summary>
/// An IPTC-IIM block: its datasets in file order, text decoded through dataset 1:90 (UTF-8 when it selects UTF-8,
/// Latin-1 otherwise). The model is immutable.
/// </summary>
public sealed class IptcData
{
    private static readonly byte[] Utf8Escape = [0x1B, 0x25, 0x47];

    private readonly bool _isUtf8;

    internal IptcData(IReadOnlyList<IptcDataSet> dataSets)
    {
        DataSets = ReadOnlyViews.Of(dataSets);
        _isUtf8 = IimCodec.DeclaresUtf8(dataSets);
    }

    /// <summary>The datasets in the order they were stored.</summary>
    public IReadOnlyList<IptcDataSet> DataSets { get; }

    /// <summary>Returns the first value of a dataset as text, or <see langword="null"/> when there is none.</summary>
    /// <param name="record">The record number.</param>
    /// <param name="number">The dataset number.</param>
    /// <returns>The decoded text without trailing NULs, or <see langword="null"/>.</returns>
    public string? GetString(byte record, byte number)
    {
        foreach (var set in DataSets)
        {
            if (set.Record == record && set.Number == number)
            {
                return Decode(set.Value.Span);
            }
        }

        return null;
    }

    /// <summary>Returns every value of a repeatable dataset as text, in file order.</summary>
    /// <param name="record">The record number.</param>
    /// <param name="number">The dataset number.</param>
    /// <returns>The decoded values, empty when the dataset is absent.</returns>
    public IReadOnlyList<string> GetStrings(byte record, byte number)
    {
        var values = new List<string>();
        foreach (var set in DataSets)
        {
            if (set.Record == record && set.Number == number)
            {
                values.Add(Decode(set.Value.Span));
            }
        }

        return values;
    }

    /// <summary>
    /// Writes the block as UTF-8: dataset 1:90 selecting UTF-8 first, then every other dataset in order, text
    /// datasets of a Latin-1 block re-encoded.
    /// </summary>
    /// <returns>The IIM bytes.</returns>
    /// <exception cref="LimitExceededException">The block would not fit in one array.</exception>
    public byte[] ToBytes() => IimCodec.Write(InUtf8().DataSets);

    // A new block where every (record, number) dataset is replaced by the values, placed where the first one was or
    // else before the first later dataset. A non-ASCII value turns a Latin-1 block into UTF-8 first.
    internal IptcData With(byte record, byte number, IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        bool ascii = values.All(v => Ascii.IsValid(v));
        var basis = _isUtf8 || ascii ? DataSets : InUtf8().DataSets;
        var sets = new List<IptcDataSet>(basis.Count + values.Count);
        bool placed = false;
        foreach (var set in basis)
        {
            bool same = set.Record == record && set.Number == number;
            bool later = set.Record > record || (set.Record == record && set.Number > number);
            if (!placed && (same || later))
            {
                sets.AddRange(values.Select(v => new IptcDataSet(record, number, Encoding.UTF8.GetBytes(v))));
                placed = true;
            }

            if (!same)
            {
                sets.Add(set);
            }
        }

        if (!placed)
        {
            sets.AddRange(values.Select(v => new IptcDataSet(record, number, Encoding.UTF8.GetBytes(v))));
        }

        return new IptcData(sets);
    }

    internal IptcData Without(byte record, byte number) =>
        new(DataSets.Where(s => s.Record != record || s.Number != number).ToList());

    // The same datasets with 1:90 selecting UTF-8 first; a Latin-1 block's text datasets are re-encoded.
    private IptcData InUtf8()
    {
        var sets = new List<IptcDataSet>(DataSets.Count + 1) { new(1, 90, Utf8Escape) };
        foreach (var set in DataSets)
        {
            if (set.Record == 1 && set.Number == 90)
            {
                continue;
            }

            bool reencode = !_isUtf8 && IimCodec.IsText(set.Record, set.Number) && !Ascii.IsValid(set.Value.Span);
            sets.Add(reencode ? set with { Value = Encoding.UTF8.GetBytes(Encoding.Latin1.GetString(set.Value.Span)) } : set);
        }

        return new IptcData(sets);
    }

    private string Decode(ReadOnlySpan<byte> value)
    {
        int end = value.Length;
        while (end > 0 && value[end - 1] == 0)
        {
            end--;
        }

        value = value[..end];
        return _isUtf8 && Utf8.IsValid(value) ? Encoding.UTF8.GetString(value) : Encoding.Latin1.GetString(value);
    }
}
