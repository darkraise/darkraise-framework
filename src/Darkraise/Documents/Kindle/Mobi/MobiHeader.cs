using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Documents.Kindle.Mobi;

/// <summary>What the first record of a book says of the others, and of the book.</summary>
internal sealed class MobiHeader
{
    /// <summary>What stands where a record is not there.</summary>
    internal const uint None = uint.MaxValue;

    private const int PalmDocBytes = 16;
    private const int MaxValues = 10_000;

    private readonly byte[] _record;
    private readonly int _length;
    private readonly List<(int Type, byte[] Value)> _values = [];

    internal MobiHeader(byte[] record)
    {
        _record = record;
        if (record.Length < PalmDocBytes)
            throw PalmDatabase.Damaged("its first record is too short");
        _length = PalmDocBytes;
        IsMobi = record.AsSpan(PalmDocBytes).StartsWith("MOBI"u8) && record.Length >= 40;
        Encoding = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        if (!IsMobi)
            return;
        _length = (int)Math.Min(PalmDocBytes + (long)BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(20)), record.Length);
        if (Number(28) == 65001)
            Encoding = Encoding.UTF8;
        if ((Number(128, 0) & 0x40) != 0)
            ReadValues(record.AsSpan(_length));
    }

    /// <summary>Whether it is more than text for Palm devices.</summary>
    internal bool IsMobi { get; }

    internal int Compression => BinaryPrimitives.ReadUInt16BigEndian(_record);

    internal int TextRecords => BinaryPrimitives.ReadUInt16BigEndian(_record.AsSpan(8));

    internal bool IsEncrypted => IsMobi && BinaryPrimitives.ReadUInt16BigEndian(_record.AsSpan(12)) != 0;

    /// <summary>Whether text for Palm devices may be encrypted; the same number tells how far a long one was read.</summary>
    internal bool MayBeEncrypted => BinaryPrimitives.ReadUInt16BigEndian(_record.AsSpan(12)) is 1 or 2;

    internal int Version => IsMobi ? (int)Math.Min(Number(36, 0), 1000) : 0;

    internal Encoding Encoding { get; }

    /// <summary>The first record that is a picture, a font or a sound.</summary>
    internal uint Files => Number(108);

    internal uint Phrases => Number(112);

    internal uint PhraseRecords => Number(116, 0);

    /// <summary>Which bytes stand behind the text in each of its records.</summary>
    internal uint Extras => Number(240, 0) is None ? 0 : Number(240, 0);

    internal uint Navigation => Number(244);

    internal uint Flows => Number(192);

    internal uint Fragments => Number(248);

    internal uint Skeletons => Number(252);

    /// <summary>The record in which a second book begins, one of version 8.</summary>
    internal uint SecondBook => ValueOf(121) is { Length: 4 } value ? BinaryPrimitives.ReadUInt32BigEndian(value) : None;

    /// <summary>The place of the cover among the files, or that of its small picture.</summary>
    internal uint Cover =>
        ValueOf(201) is { Length: 4 } cover && BinaryPrimitives.ReadUInt32BigEndian(cover) is var place and not None ? place
        : ValueOf(202) is { Length: 4 } small ? BinaryPrimitives.ReadUInt32BigEndian(small)
        : None;

    internal bool IsRightToLeft =>
        TextOf(527) == "rtl" || TextOf(525)?.EndsWith("-rl", StringComparison.OrdinalIgnoreCase) == true;

    internal bool IsFixedLayout => string.Equals(TextOf(122), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The size of the pages of a fixed layout, where it is told.</summary>
    internal (int Width, int Height)? PageSize =>
        TextOf(126)?.Split('x') is [var width, var height, ..]
        && int.TryParse(width, NumberStyles.None, CultureInfo.InvariantCulture, out int across)
        && int.TryParse(height, NumberStyles.None, CultureInfo.InvariantCulture, out int down)
        && across is > 0 and < 100_000
        && down is > 0 and < 100_000
            ? (across, down)
            : null;

    internal BookMetadata ReadMetadata(string name)
    {
        string? title = TextOf(503) ?? ReadTitle() ?? Clean(name.Replace('_', ' '));
        string? language =
            TextOf(524) ?? MobiLanguages.Find(_length >= 96 && IsMobi ? _record[95] : 0, _record.ElementAtOrDefault(94));
        return new BookMetadata
        {
            Title = title,
            Contributors =
            [
                .. TextsOf(100).Select(author => new BookContributor(author)),
                // calibre names itself, which made the file and not the book.
                .. TextsOf(108)
                    .Where(other => !other.StartsWith("calibre (", StringComparison.Ordinal))
                    .Select(other => new BookContributor(other, "ctb")),
            ],
            Languages = language is null ? [] : [language],
            Identifiers = [.. ReadIdentifiers().DistinctBy(one => one.Value)],
            Subjects = [.. TextsOf(105)],
            Description = TextOf(103),
            Publisher = TextOf(101),
            // calibre writes the first day of the year 101 where it knows none.
            Published = TextOf(106) is { } date && !date.StartsWith("0101-01-01", StringComparison.Ordinal) ? date : null,
            Rights = TextOf(109),
        };
    }

    private IEnumerable<BookIdentifier> ReadIdentifiers()
    {
        foreach (string isbn in TextsOf(104))
            yield return new BookIdentifier(isbn, "ISBN");
        foreach (string asin in TextsOf(113).Concat(TextsOf(504)))
            yield return new BookIdentifier(asin, Guid.TryParse(asin, out _) ? "UUID" : "ASIN");
        foreach (string source in TextsOf(112))
            yield return new BookIdentifier(source.StartsWith("calibre:", StringComparison.Ordinal) ? source[8..] : source);
    }

    private string? ReadTitle()
    {
        uint start = Number(84, 0),
            length = Number(88, 0);
        return IsMobi && start > 0 && length > 0 && start <= _record.Length && length <= _record.Length - start
            ? Clean(Encoding.GetString(_record, (int)start, (int)length))
            : null;
    }

    private uint Number(int at, uint otherwise = None) =>
        IsMobi && at + 4 <= _length ? BinaryPrimitives.ReadUInt32BigEndian(_record.AsSpan(at)) : otherwise;

    private byte[]? ValueOf(int type) => _values.Find(one => one.Type == type).Value;

    private string? TextOf(int type) => TextsOf(type).FirstOrDefault();

    private IEnumerable<string> TextsOf(int type) =>
        _values.Where(one => one.Type == type).Select(one => Clean(Encoding.GetString(one.Value))).OfType<string>();

    private static string? Clean(string text)
    {
        string clean = LooseXml.Clean(WebUtility.HtmlDecode(text)).Trim();
        return clean.Length == 0 ? null : clean;
    }

    private void ReadValues(ReadOnlySpan<byte> table)
    {
        if (table.Length < 12 || !table.StartsWith("EXTH"u8))
            return;
        uint count = Math.Min(BinaryPrimitives.ReadUInt32BigEndian(table[8..]), MaxValues);
        table = table[12..];
        for (; count > 0 && table.Length >= 8; count--)
        {
            uint type = BinaryPrimitives.ReadUInt32BigEndian(table),
                length = BinaryPrimitives.ReadUInt32BigEndian(table[4..]);
            if (length < 8 || length > table.Length)
                return;
            if (type <= int.MaxValue)
                _values.Add(((int)type, table[8..(int)length].ToArray()));
            table = table[(int)length..];
        }
    }
}
