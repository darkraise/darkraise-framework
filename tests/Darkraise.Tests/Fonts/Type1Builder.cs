using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Darkraise.Tests.Fonts;

// Writes small Type1 fonts by hand.
internal sealed class Type1Builder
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
        ["closepath"] = [9],
        ["callsubr"] = [10],
        ["return"] = [11],
        ["hsbw"] = [13],
        ["endchar"] = [14],
        ["rmoveto"] = [21],
        ["hmoveto"] = [22],
        ["vhcurveto"] = [30],
        ["hvcurveto"] = [31],
        ["dotsection"] = [12, 0],
        ["vstem3"] = [12, 1],
        ["hstem3"] = [12, 2],
        ["seac"] = [12, 6],
        ["sbw"] = [12, 7],
        ["div"] = [12, 12],
        ["callothersubr"] = [12, 16],
        ["pop"] = [12, 17],
        ["setcurrentpoint"] = [12, 33],
    };

    public string Header { get; init; } = "%!PS-AdobeFont-1.0: Hand";

    // The plain text after the header, up to the encrypted part.
    public string Dictionary { get; init; } = "/FontName /Hand def /FontMatrix [0.001 0 0 0.001 0 0] readonly def";

    public string Encoding { get; init; } = "/Encoding StandardEncoding def";

    // What stands between the operator eexec and the encrypted bytes.
    public string Separator { get; init; } = "\n";

    // The encrypted part up to its subroutines.
    public string Private { get; init; } = "dup /Private 5 dict dup begin";

    public int? Padding { get; init; }

    public (int Number, byte[] Program)[] Subroutines { get; init; } = [];

    public required (string Name, byte[] Program)[] Glyphs { get; init; }

    // The operators that store a subroutine and a glyph.
    public string StoreSubroutine { get; init; } = "NP";

    public string StoreGlyph { get; init; } = "ND";

    public string PrivateEnd { get; init; } = "end end readonly put noaccess put\nmark currentfile closefile\n";

    public string Trailer { get; init; } = new string('0', 512) + "\ncleartomark\n";

    public bool IsHex { get; init; }

    // A program as text: numbers, operator names and #-led hexadecimal bytes.
    public static byte[] Code(string text) =>
        [
            .. text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .SelectMany(word =>
                    word[0] == '#' ? Convert.FromHexString(word.AsSpan(1))
                    : Operators.TryGetValue(word, out byte[]? code) ? code
                    : Number(int.Parse(word, CultureInfo.InvariantCulture))
                ),
        ];

    public byte[] Build() => [.. Clear(), .. Encrypted(), .. Latin1(Trailer)];

    // The same font in segments, the encrypted part cut into two.
    public byte[] BuildSegmented()
    {
        byte[] secret = Encrypted();
        return
        [
            .. Segment(1, Clear()),
            .. Segment(2, secret[..10]),
            .. Segment(2, secret[10..]),
            .. Segment(1, Latin1(Trailer)),
            0x80,
            3,
        ];
    }

    // The same font without its trailer as FontCharstringsTarget takes it, its private part as plain text.
    public byte[] BuildPlain() => [.. "%!Plain"u8, .. Clear().AsSpan("%!PS-AdobeFont".Length), .. Secret()];

    public static byte[] Segment(byte kind, byte[] data)
    {
        byte[] length = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, data.Length);
        return [0x80, kind, .. length, .. data];
    }

    public static byte[] EncryptPart(byte[] text) => Encrypt([1, 2, 3, 4, .. text], 55_665);

    // The encrypted part as plain text, its glyph programs and subroutines encrypted.
    private byte[] Secret()
    {
        var text = new List<byte>(Latin1($"{Private}\n"));
        if (Padding is { } padding)
            text.AddRange(Latin1($"/lenIV {padding} def\n"));
        if (Subroutines.Length > 0)
        {
            text.AddRange(Latin1($"/Subrs {Subroutines.Max(entry => entry.Number) + 1} array\n"));
            foreach ((int number, byte[] program) in Subroutines)
                Add($"dup {number}", program, StoreSubroutine);
            text.AddRange(Latin1("ND\n"));
        }

        text.AddRange(Latin1($"2 index /CharStrings {Glyphs.Length} dict dup begin\n"));
        foreach ((string name, byte[] program) in Glyphs)
            Add($"/{name}", program, StoreGlyph);
        text.AddRange(Latin1(PrivateEnd));
        return [.. text];

        void Add(string key, byte[] program, string store)
        {
            byte[] stored = Padding == -1 ? program : Encrypt([.. new byte[Padding ?? 4], .. program], 4_330);
            text.AddRange(Latin1($"{key} {stored.Length} RD "));
            text.AddRange(stored);
            text.AddRange(Latin1($" {store}\n"));
        }
    }

    private byte[] Clear() => Latin1($"{Header}\n{Dictionary}\n{Encoding}\ncurrentfile eexec{Separator}");

    private byte[] Encrypted()
    {
        byte[] bytes = EncryptPart(Secret());
        return IsHex ? Latin1(string.Join('\n', Convert.ToHexString(bytes).Chunk(63).Select(line => new string(line)))) : bytes;
    }

    private static byte[] Encrypt(byte[] plain, ushort key)
    {
        var bytes = new byte[plain.Length];
        for (int i = 0; i < plain.Length; i++)
        {
            bytes[i] = (byte)(plain[i] ^ (key >> 8));
            key = (ushort)(((bytes[i] + key) * 52_845) + 22_719);
        }

        return bytes;
    }

    private static byte[] Number(int value)
    {
        int rest = Math.Abs(value) - 108;
        return value switch
        {
            >= -107 and <= 107 => [(byte)(value + 139)],
            >= 108 and <= 1_131 => [(byte)(247 + (rest >> 8)), (byte)rest],
            >= -1_131 and <= -108 => [(byte)(251 + (rest >> 8)), (byte)rest],
            _ => [255, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value],
        };
    }

    private static byte[] Latin1(string text) => System.Text.Encoding.Latin1.GetBytes(text);
}
