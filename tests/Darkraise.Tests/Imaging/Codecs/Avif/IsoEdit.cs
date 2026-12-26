using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// Byte edits of a file AvifCodec wrote (ftyp, meta, moov of one track, then mdat; iloc version 0 with 4-byte offsets
// and one extent per item).
internal static class IsoEdit
{
    public const string SampleTable = "moov/trak/mdia/minf/stbl";

    // (start, size) of the first box along a slash-separated path of types.
    public static (int Start, int Size) Find(byte[] file, string path)
    {
        int start = 0;
        int end = file.Length;
        (int Start, int Size) found = (-1, 0);
        foreach (string type in path.Split('/'))
        {
            found = (-1, 0);
            for (int at = start; at + 8 <= end; at += Size(file, at))
            {
                if (Type(file, at) == type)
                {
                    found = (at, Size(file, at));
                    break;
                }
            }

            if (found.Start < 0)
                throw new InvalidOperationException($"no box {type} on the path {path}");
            start = found.Start + 8 + ChildrenAfter(type);
            end = found.Start + found.Size;
        }

        return found;
    }

    // Every box of the type before mdat, nested or not, by a scan of the box headers.
    public static List<int> FindAll(byte[] file, string type)
    {
        var found = new List<int>();
        Scan(file, 0, Find(file, "mdat").Start, type, found);
        return found;
    }

    // Replaces a box of the sample table with a box no larger, filling the rest with a free box, so no offset moves.
    public static byte[] ReplaceInSampleTable(byte[] file, string type, byte[] box)
    {
        (int at, int size) = Find(file, $"{SampleTable}/{type}");
        int rest = size - box.Length;
        if (rest is < 0 or > 0 and < 8)
            throw new ArgumentException($"a {box.Length}-byte box cannot replace the {size}-byte {type}", nameof(box));
        byte[] edited = (byte[])file.Clone();
        box.CopyTo(edited, at);
        if (rest > 0)
        {
            BinaryPrimitives.WriteUInt32BigEndian(edited.AsSpan(at + box.Length), (uint)rest);
            "free"u8.CopyTo(edited.AsSpan(at + box.Length + 4));
            edited.AsSpan(at + box.Length + 8, rest - 8).Clear();
        }

        return edited;
    }

    // Appends a box to the av01 sample entry, growing its enclosing boxes and moving the chunk and item offsets behind it.
    public static byte[] InsertInSampleEntry(byte[] file, byte[] box)
    {
        string path = $"{SampleTable}/stsd/av01";
        string[] types = path.Split('/');
        int[] enclosing = [.. Enumerable.Range(1, types.Length).Select(n => Find(file, string.Join('/', types[..n])).Start)];
        (int entry, int entrySize) = Find(file, path);
        int at = entry + entrySize;
        byte[] edited = [.. file.AsSpan(0, at), .. box, .. file.AsSpan(at)];
        foreach (int start in enclosing)
            Add(edited, start, box.Length, 0);

        (int stco, _) = Find(edited, $"{SampleTable}/stco");
        uint chunks = BinaryPrimitives.ReadUInt32BigEndian(edited.AsSpan(stco + 12));
        for (int i = 0; i < chunks; i++)
            Add(edited, stco + 16 + (4 * i), box.Length, at);
        (int iloc, _) = Find(edited, "meta/iloc");
        int items = BinaryPrimitives.ReadUInt16BigEndian(edited.AsSpan(iloc + 14));
        for (int i = 0; i < items; i++)
            Add(edited, iloc + 16 + (14 * i) + 6, box.Length, at);
        return edited;
    }

    private static void Scan(byte[] file, int start, int end, string type, List<int> found)
    {
        for (int at = start; at + 8 <= end; at += Size(file, at))
        {
            string name = Type(file, at);
            if (name == type)
                found.Add(at);
            if (name is "meta" or "iprp" or "ipco" or "moov" or "trak" or "mdia" or "minf" or "stbl" or "stsd" or "av01")
                Scan(file, at + 8 + ChildrenAfter(name), at + Size(file, at), type, found);
        }
    }

    private static int ChildrenAfter(string type) =>
        type switch
        {
            "meta" => 4,
            "stsd" => 8,
            "av01" => 78,
            _ => 0,
        };

    private static int Size(byte[] file, int at) => (int)BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));

    private static string Type(byte[] file, int at) => Encoding.ASCII.GetString(file, at + 4, 4);

    private static void Add(byte[] file, int at, int delta, int from)
    {
        uint value = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));
        if (value >= from)
            BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at), (uint)(value + delta));
    }
}
