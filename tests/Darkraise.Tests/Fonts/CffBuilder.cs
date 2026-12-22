using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

// Writes small CFF fonts by hand. Offsets take five bytes whatever their size, so the dictionaries' lengths are known
// before their contents.
internal sealed class CffBuilder
{
    private static readonly Dictionary<string, byte[]> Operators = new()
    {
        ["hstem"] = [1],
        ["vstem"] = [3],
        ["vmoveto"] = [4],
        ["rlineto"] = [5],
        ["hlineto"] = [6],
        ["vlineto"] = [7],
        ["rrcurveto"] = [8],
        ["callsubr"] = [10],
        ["return"] = [11],
        ["endchar"] = [14],
        ["vsindex"] = [15],
        ["blend"] = [16],
        ["hstemhm"] = [18],
        ["hintmask"] = [19],
        ["cntrmask"] = [20],
        ["rmoveto"] = [21],
        ["hmoveto"] = [22],
        ["vstemhm"] = [23],
        ["rcurveline"] = [24],
        ["rlinecurve"] = [25],
        ["vvcurveto"] = [26],
        ["hhcurveto"] = [27],
        ["callgsubr"] = [29],
        ["vhcurveto"] = [30],
        ["hvcurveto"] = [31],
        ["dotsection"] = [12, 0],
        ["and"] = [12, 3],
        ["or"] = [12, 4],
        ["not"] = [12, 5],
        ["abs"] = [12, 9],
        ["add"] = [12, 10],
        ["sub"] = [12, 11],
        ["div"] = [12, 12],
        ["neg"] = [12, 14],
        ["eq"] = [12, 15],
        ["drop"] = [12, 18],
        ["put"] = [12, 20],
        ["get"] = [12, 21],
        ["ifelse"] = [12, 22],
        ["random"] = [12, 23],
        ["mul"] = [12, 24],
        ["sqrt"] = [12, 26],
        ["dup"] = [12, 27],
        ["exch"] = [12, 28],
        ["index"] = [12, 29],
        ["roll"] = [12, 30],
        ["hflex"] = [12, 34],
        ["flex"] = [12, 35],
        ["hflex1"] = [12, 36],
        ["flex1"] = [12, 37],
    };

    public required byte[][] Glyphs { get; init; }

    public byte[][] Subroutines { get; init; } = [];

    public byte[][] GlobalSubroutines { get; init; } = [];

    public string Name { get; init; } = "Hand";

    public string[] Strings { get; init; } = [];

    // Operators of the top dictionary before the ones written here, and after them, where they override those.
    public byte[] Top { get; init; } = [];

    public byte[] TopEnd { get; init; } = [];

    // Operators of every private dictionary.
    public byte[] Private { get; init; } = [];

    // The data the top dictionary points at, or the number of a predefined one; null leaves the operator out.
    public byte[]? Charset { get; init; }

    public byte[]? Encoding { get; init; }

    // For a CID-keyed font, each font dictionary's own operators and its subroutines.
    public (byte[] Dict, byte[][] Subroutines)[]? Parts { get; init; }

    public byte[] Selection { get; init; } = [];

    // A program or the operands of a dictionary, as text: numbers, operator names and #-led hexadecimal bytes.
    public static byte[] Code(string text) =>
        [
            .. text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .SelectMany(word =>
                    word[0] == '#' ? Convert.FromHexString(word.AsSpan(1))
                    : Operators.TryGetValue(word, out byte[]? code) ? code
                    : Number(double.Parse(word, CultureInfo.InvariantCulture))
                ),
        ];

    public static byte[] Real(string digits)
    {
        string nibbles = digits
            .Replace("E-", "c", StringComparison.Ordinal)
            .Replace('.', 'a')
            .Replace('E', 'b')
            .Replace('-', 'e');
        nibbles += nibbles.Length % 2 == 0 ? "ff" : "f";
        return [30, .. Convert.FromHexString(nibbles)];
    }

    public static byte[] Matrix(params string[] values) => [.. values.SelectMany(Real), 12, 7];

    public byte[] Build()
    {
        byte[] head = [1, 0, 4, 4, .. Index(System.Text.Encoding.Latin1.GetBytes(Name))];
        byte[] tail = [.. Index([.. Strings.Select(System.Text.Encoding.Latin1.GetBytes)]), .. Index(GlobalSubroutines)];
        int start = head.Length + Index(TopDict(0, 0, 0, 0, 0, 0, 0)).Length + tail.Length;

        var data = new List<byte>();
        int charset = Place(Charset);
        int encoding = Place(Encoding);
        int glyphs = Place(Index(Glyphs));
        if (Parts is null)
        {
            (int offset, int length) = PlacePrivate(Subroutines);
            return [.. head, .. Index(TopDict(charset, encoding, glyphs, offset, length, 0, 0)), .. tail, .. data];
        }

        byte[][] dicts =
        [
            .. Parts.Select(part =>
            {
                (int offset, int length) = PlacePrivate(part.Subroutines);
                return (byte[])[.. part.Dict, .. Long5(length), .. Long5(offset), 18];
            }),
        ];
        int parts = Place(Index(dicts));
        int selection = Place(Selection);
        return [.. head, .. Index(TopDict(charset, encoding, glyphs, 0, 0, parts, selection)), .. tail, .. data];

        int Place(byte[]? bytes)
        {
            int offset = start + data.Count;
            data.AddRange(bytes ?? []);
            return offset;
        }

        (int Offset, int Length) PlacePrivate(byte[][] subroutines)
        {
            int length = Private.Length + (subroutines.Length == 0 ? 0 : 6);
            int offset = Place(subroutines.Length == 0 ? Private : [.. Private, .. Long5(length), 19]);
            if (subroutines.Length > 0)
                Place(Index(subroutines));
            return (offset, length);
        }
    }

    // The font as the CFF table of an sfnt font that gives every glyph 500 units.
    public SfntBuilder Wrap() =>
        new SfntBuilder()
            .Remove("glyf")
            .Remove("loca")
            .Set("maxp", [0, 0, 0x50, 0, .. Words(Glyphs.Length)])
            .Set("hhea", Header(800, -200, 0, 1))
            .Set("hmtx", Words([500, .. new int[Glyphs.Length]]))
            .Set("CFF ", Build());

    public static byte[] Index(params byte[][] entries)
    {
        if (entries.Length == 0)
            return [0, 0];

        var offsets = new List<byte>(Long(1));
        int next = 1;
        foreach (byte[] entry in entries)
            offsets.AddRange(Long(next += entry.Length));
        return [.. Words(entries.Length), 4, .. offsets, .. entries.SelectMany(entry => entry)];
    }

    private byte[] TopDict(int charset, int encoding, int glyphs, int priv, int privateLength, int parts, int selection) =>
        [
            .. Parts is null ? [] : Code("391 392 0 #0C1E"),
            .. Top,
            .. Charset is null ? [] : (byte[])[.. Long5(charset), 15],
            .. Encoding is null ? [] : (byte[])[.. Long5(encoding), 16],
            .. Long5(glyphs),
            17,
            .. Parts is null
                ? (byte[])[.. Long5(privateLength), .. Long5(priv), 18]
                : [.. Long5(parts), 12, 36, .. Long5(selection), 12, 37],
            .. TopEnd,
        ];

    private static byte[] Long5(int value) => [29, .. Long(value)];

    private static byte[] Number(double value)
    {
        if (value != Math.Floor(value))
        {
            var bytes = new byte[5];
            bytes[0] = 255;
            BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(1), (int)Math.Round(value * 65_536));
            return bytes;
        }

        int number = (int)value;
        return number switch
        {
            >= -107 and <= 107 => [(byte)(number + 139)],
            >= 108 and <= 1_131 => [(byte)(247 + ((number - 108) >> 8)), (byte)(number - 108)],
            >= -1_131 and <= -108 => [(byte)(251 + ((-number - 108) >> 8)), (byte)(-number - 108)],
            _ => [28, .. Words(number)],
        };
    }
}
