using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Dng;

/// <summary>
/// One image directory of a DNG. Every read checks the value's type and that it lies inside the file before it allocates,
/// and allocates for the values asked for, not for the count the file declares.
/// </summary>
internal sealed class DngDirectory(TiffReader reader, TiffIfd entries)
{
    private const int LongestText = 256;
    private const int ShortType = 3;

    public bool LittleEndian => reader.LittleEndian;

    public bool Has(ushort tag) => Entry(tag) is not null;

    /// <summary>How many values the file declares for a tag; 0 when it is absent.</summary>
    public ulong Count(ushort tag) => Entry(tag)?.Count ?? 0;

    /// <summary>The bytes the file declares for the value of a tag, whether it has them or not; 0 when the tag is absent.</summary>
    public Int128 StoredBytes(ushort tag) => Entry(tag) is { } entry ? (Int128)entry.StoredSize : 0;

    /// <summary>The first value of an integer tag, or null when it is absent.</summary>
    public long? Integer(ushort tag)
    {
        if (Entry(tag) is not { } entry)
            return null;

        Span<long> value = stackalloc long[1];
        reader.ReadInt64s(entry, value);
        return value[0];
    }

    /// <summary>At most <paramref name="most"/> values of an integer tag; none when it is absent.</summary>
    public long[] Integers(ushort tag, long most)
    {
        if (Entry(tag) is not { } entry)
            return [];

        reader.ReadInt64s(entry, []);
        long[] values = AllocationHook.Allocate<long>((long)Math.Min(entry.Count, (ulong)most));
        reader.ReadInt64s(entry, values);
        return values;
    }

    /// <summary>
    /// At most <paramref name="most"/> values of a numeric tag; none when it is absent. The rational 0/0, which cameras
    /// write for 0, reads as 0.
    /// </summary>
    public double[] Numbers(ushort tag, long most)
    {
        if (Entry(tag) is not { } entry)
            return [];

        reader.ReadDoubles(entry, []);
        double[] values = AllocationHook.Allocate<double>((long)Math.Min(entry.Count, (ulong)most));
        reader.ReadDoubles(entry, values);
        if (entry.Type is 5 or 10)
        {
            foreach (ref double value in values.AsSpan())
                value = double.IsNaN(value) ? 0 : value;
        }

        return values;
    }

    /// <summary>The value of a text tag up to its first NUL, without the blanks around it; empty when it is absent.</summary>
    public string Text(ushort tag)
    {
        if (Entry(tag) is not { } entry)
            return "";

        Span<byte> text = stackalloc byte[LongestText];
        text = text[..reader.ReadBytes(entry, text)];
        int end = text.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? text : text[..end]).Trim();
    }

    /// <summary>The bytes of a tag as stored; none when it is absent.</summary>
    public byte[] Bytes(ushort tag) => Entry(tag) is { } entry ? reader.ReadBytes(entry) : [];

    /// <summary>At most <paramref name="most"/> values of a tag of 16-bit integers; none when it is absent.</summary>
    /// <exception cref="MalformedFileException">The tag has another type.</exception>
    public ushort[] Shorts(ushort tag, long most)
    {
        if (Entry(tag) is not { } entry)
            return [];
        if (entry.Type != ShortType)
            throw new MalformedFileException($"The values of tag {tag} are not 16-bit integers, but of type {entry.Type}.");

        reader.ReadBytes(entry, []);
        ushort[] values = AllocationHook.Allocate<ushort>((long)Math.Min(entry.Count, (ulong)most));
        reader.ReadBytes(entry, MemoryMarshal.AsBytes(values.AsSpan()));
        if (LittleEndian != BitConverter.IsLittleEndian)
            BinaryPrimitives.ReverseEndianness(values, values);
        return values;
    }

    private TiffEntry? Entry(ushort tag) => entries.Find(tag) is { Count: > 0 } entry ? entry : null;
}
