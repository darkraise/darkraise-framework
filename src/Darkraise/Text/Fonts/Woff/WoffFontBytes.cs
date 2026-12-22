using System.IO.Compression;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts.Sfnt;

namespace Darkraise.Text.Fonts.Woff;

// The unpacked tables of a WOFF font, one after another. A table is unpacked each time it is read, as far as it is asked
// for, and what is unpacked is charged to the load first.
internal sealed class WoffFontBytes(FontBytes file, WoffTable[] tables, LoadContext context) : FontBytes
{
    private const int BytesPerTokenCheck = 1_048_576;

    public override long Length { get; } = tables.Sum(table => (long)table.Record.Length);

    public MemoryFontBytes Unpack()
    {
        context.Charge(Length, "WOFF font");
        byte[] unpacked = AllocationHook.Allocate<byte>(Length);
        foreach (WoffTable table in tables)
        {
            Unpack(table, unpacked.AsSpan((int)table.Record.Offset, (int)table.Record.Length));
        }

        return new MemoryFontBytes(unpacked);
    }

    // Tables are read from their start, whole or in part.
    protected override ReadOnlyMemory<byte> Fetch(long offset, int length, string structure)
    {
        WoffTable table = tables.First(table => table.Record.Offset == offset && table.Record.Length >= length);
        context.Charge(length, structure);
        byte[] unpacked = AllocationHook.Allocate<byte>(length);
        Unpack(table, unpacked);
        return unpacked;
    }

    private void Unpack(WoffTable table, Span<byte> target)
    {
        context.CancellationToken.ThrowIfCancellationRequested();
        string name = $"{SfntTag.ToText(table.Record.Tag)} table";
        if (!table.IsCompressed)
        {
            file.Read(table.Offset, target.Length, name).Span.CopyTo(target);
            return;
        }

        ReadOnlyMemory<byte> stored = file.Read(table.Offset, table.StoredLength, name);
        try
        {
            Inflate(stored, target, isWhole: target.Length == table.Record.Length, name);
        }
        // zlib's own errors, such as an unknown compression method, arrive as an IOException; the input is in memory.
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            throw new MalformedFileException($"The WOFF font's {name} is not valid zlib data.", e);
        }
    }

    private void Inflate(ReadOnlyMemory<byte> stored, Span<byte> target, bool isWhole, string name)
    {
        MemoryMarshal.TryGetArray(stored, out ArraySegment<byte> segment);
        using var input = new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        while (!target.IsEmpty)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            int read = zlib.Read(target[..Math.Min(target.Length, BytesPerTokenCheck)]);
            if (read == 0)
            {
                throw new MalformedFileException($"The WOFF font's {name} unpacks to {target.Length} bytes too few.");
            }

            target = target[read..];
        }

        // Reading on also has zlib compare the checksum at the end.
        if (isWhole && zlib.ReadByte() >= 0)
        {
            throw new MalformedFileException($"The WOFF font's {name} unpacks to more bytes than it declares.");
        }
    }
}
