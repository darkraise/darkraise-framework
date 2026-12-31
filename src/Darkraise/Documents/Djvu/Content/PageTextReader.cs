using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using Darkraise.Documents.Djvu.Coding;
using Darkraise.Imaging;

namespace Darkraise.Documents.Djvu.Content;

/// <summary>Reads the text of a page and the places of its pieces (DjVu 3 specification, 8.3.5).</summary>
internal ref struct PageTextReader
{
    private const int MaxTextBytes = 1 << 24;
    private const int MaxZones = 1 << 20;
    private const int MaxDepth = 64;
    private const int ZoneBytes = 17;

    private readonly ReadOnlySpan<byte> _zones;
    private readonly int[] _places;
    private readonly PagePlaces _page;
    private int _at;

    // How many pieces no other one has claimed.
    private int _free;

    private PageTextReader(ReadOnlySpan<byte> zones, int[] places, PagePlaces page)
    {
        _zones = zones;
        _places = places;
        _page = page;
        _free = Math.Min(zones.Length / ZoneBytes, MaxZones) - 1;
    }

    // A place as the file has it.
    private readonly record struct Place(long Left, long Bottom, long Width, long Height, long Start, long Length);

    internal static DjvuPageText Read(DjvuPage page, CancellationToken cancellationToken)
    {
        DjvuPart part = page.GetOwnParts().Find(part => part.Name is "TXTa" or "TXTz");
        if (part.Name is null)
            return DjvuPageText.Empty;
        long most = Math.Min(MaxTextBytes + (MaxZones * ZoneBytes), page.Options.MaxPartBytes);
        byte[] data =
            part.Name == "TXTz" ? BzzDecoder.Decode(part.Read(), most, cancellationToken: cancellationToken) : part.Read();
        if (data.Length < 3)
            return DjvuPageText.Empty;
        int length = (data[0] << 16) | (data[1] << 8) | data[2];
        if (length > data.Length - 3)
            throw DjvuFile.Damaged("the text of a page ends too early");
        (string text, int[] places) = Decode(data.AsSpan(3, length));
        // A byte of version stands between the text and the places.
        ReadOnlySpan<byte> zones = data.AsSpan(Math.Min(length + 4, data.Length));
        if (zones.Length < ZoneBytes)
            return new DjvuPageText(text, null);
        var reader = new PageTextReader(zones, places, new PagePlaces(page.Info));
        return new DjvuPageText(text, reader.ReadZone(null, null, 0, out _));
    }

    // The places are counted in bytes in the file, and in letters here.
    private static (string Text, int[] Places) Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > MaxTextBytes)
            throw new ImageLimitExceededException("The text of a page of the DjVu file is too long.");
        var text = new StringBuilder(bytes.Length);
        int[] places = new int[bytes.Length + 1];
        for (int i = 0; i < bytes.Length; )
        {
            Rune.DecodeFromUtf8(bytes[i..], out Rune rune, out int count);
            places.AsSpan(i, count).Fill(text.Length);
            // The ends of columns, regions and paragraphs.
            if (rune.Value is 0x0B or 0x1D or 0x1F)
                text.Append('\n');
            else
                text.Append(rune);
            i += count;
        }

        places[^1] = text.Length;
        return (text.ToString(), places);
    }

    private DjvuTextZone ReadZone(Place? parent, Place? before, int depth, out Place place)
    {
        if (_zones.Length - _at < ZoneBytes || depth == MaxDepth)
            throw DjvuFile.Damaged("the places of a page's text do not fit it");
        ReadOnlySpan<byte> zone = _zones.Slice(_at, ZoneBytes);
        _at += ZoneBytes;
        var kind = (DjvuTextZoneKind)zone[0];
        if (kind is < DjvuTextZoneKind.Page or > DjvuTextZoneKind.Character)
            throw DjvuFile.Damaged("a page's text has a piece of an unknown kind");
        long left = Signed(zone[1..]),
            bottom = Signed(zone[3..]),
            width = Signed(zone[5..]),
            height = Signed(zone[7..]),
            start = Signed(zone[9..]),
            length = Long(zone[11..]);
        int count = Long(zone[14..]);
        if (before is { } sibling)
        {
            if (kind is DjvuTextZoneKind.Page or DjvuTextZoneKind.Paragraph or DjvuTextZoneKind.Line)
            {
                left += sibling.Left;
                bottom = sibling.Bottom - (bottom + height);
            }
            else
            {
                left += sibling.Left + sibling.Width;
                bottom += sibling.Bottom;
            }

            start += sibling.Start + sibling.Length;
        }
        else if (parent is { } around)
        {
            left += around.Left;
            bottom = around.Bottom + around.Height - (bottom + height);
            start += around.Start;
        }

        place = new Place(left, bottom, width, height, start, length);
        if (count > _free)
            throw DjvuFile.Damaged("the places of a page's text end too early");
        _free -= count;
        var children = new DjvuTextZone[count];
        Place? last = null;
        for (int i = 0; i < count; i++)
        {
            children[i] = ReadZone(place, last, depth + 1, out Place child);
            last = child;
        }

        int from = _places[Math.Clamp(start, 0, _places.Length - 1)],
            to = _places[Math.Clamp(start + length, 0, _places.Length - 1)];
        return new DjvuTextZone(kind, _page.Turn(left, bottom, width, height), from, Math.Max(to - from, 0), children);
    }

    private static int Signed(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt16BigEndian(data) - 0x8000;

    private static int Long(ReadOnlySpan<byte> data) => (data[0] << 16) | (data[1] << 8) | data[2];
}
