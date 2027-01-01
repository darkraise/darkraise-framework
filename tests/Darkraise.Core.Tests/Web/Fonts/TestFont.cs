using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Tests.Web.Fonts;

/// <summary>
/// A TrueType font made in memory, of 1,000 units an em: each character is a bar 700 units high that leaves 50 on both sides of
/// its advance. Chrome takes it too, so what it measured of the same font stands in the tests.
/// </summary>
internal sealed class TestFont
{
    public Dictionary<int, int> Advances { get; } = [];

    public short Ascent { get; init; } = 800;

    public short Descent { get; init; } = 200;

    public short LineGap { get; init; }

    /// <summary>An axis from 100 over 400 to 900, at whose end every advance is 200 units wider.</summary>
    public string? Axis { get; init; }

    /// <summary>Two characters that <c>liga</c> puts one glyph of 700 units for.</summary>
    public string? Ligature { get; init; }

    /// <summary>The feature that the ligature belongs to.</summary>
    public string LigatureFeature { get; init; } = "liga";

    /// <summary>How many times the feature looks for the ligature.</summary>
    public int Lookups { get; init; } = 1;

    /// <summary>A character whose glyph is the first character's bar in red under the second one's in the text's colour.</summary>
    public char? Colored { get; init; }

    // How many layers it says it has; there are two.
    public int Layers { get; init; } = 2;

    /// <summary>Two characters that stand 200 units nearer to each other.</summary>
    public string? Kerned { get; init; }

    /// <summary>Whether the bars' outlines turn the other way.</summary>
    public bool IsTurned { get; init; }

    /// <summary>The points of a zigzag over the bar's place, in the place of the bar; 0 for the bar.</summary>
    public int Zigzag { get; init; }

    public static TestFont Of(string characters, int advance) => new TestFont().With(characters, advance);

    public TestFont With(string characters, int advance)
    {
        foreach (Rune character in characters.EnumerateRunes())
            Advances[character.Value] = advance;
        return this;
    }

    public string DataUri() => "data:font/ttf;base64," + Convert.ToBase64String(Bytes());

    public byte[] Bytes()
    {
        int[] characters = [.. Advances.Keys.Order()];
        int[] advances = [500, .. characters.Select(c => Advances[c]), .. Ligature is null ? [] : new[] { 700 }];
        var glyphs = new Data();
        var places = new Data().U32(0);
        foreach (int advance in advances)
        {
            if (Zigzag > 0)
                AddZigzag(glyphs, advance);
            else
                glyphs.I16(1, 50, 0, advance - 50, 700).I16(3, 0).Raw(1, 1, 1, 1);
            if (Zigzag == 0 && IsTurned)
                glyphs.I16(50, advance - 100, 0, 100 - advance).I16(0, 0, 700, 0);
            else if (Zigzag == 0)
                glyphs.I16(50, 0, advance - 100, 0).I16(0, 700, 0, -700);
            places.U32((uint)glyphs.Length);
        }
        int widest = advances.Max();
        var tables = new SortedDictionary<string, Data>(StringComparer.Ordinal)
        {
            ["head"] = new Data()
                .U32(0x10000, 0x10000, 0, 0x5F0F3CF5)
                .I16(3, 1000)
                .U32(0, 0, 0, 0)
                .I16(0, -Descent, 2000, Ascent, 0, 8, 2, 1, 0),
            ["hhea"] = new Data()
                .U32(0x10000)
                .I16(Ascent, -Descent, LineGap, widest, 50, 50, widest, 1, 0, 0, 0, 0, 0, 0, 0, advances.Length),
            ["maxp"] = new Data().U32(0x10000).I16(advances.Length, 4, 1, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0),
            ["hmtx"] = new Data().I16([.. advances.SelectMany(advance => new[] { advance, 50 })]),
            ["loca"] = places,
            ["glyf"] = glyphs,
            ["cmap"] = CharacterMap(characters),
            ["name"] = new Data().I16(0, 1, 18).I16(3, 1, 0x409, 1, 2, 0).I16('T'),
            ["post"] = new Data().U32(0x30000, 0).I16(-100, 50).U32(0, 0, 0, 0, 0),
            ["OS/2"] = new Data()
                .I16(4, 500, 400, 5, 0, 650, 600, 0, 75, 650, 600, 0, 350, 50, 300, 0)
                .Raw(new byte[10])
                .U32(1, 0, 0, 0, 0x54455354)
                .I16(0x40, 32, 0xFFFF, Ascent, -Descent, LineGap, Ascent, Descent)
                .U32(1, 0)
                .I16(500, 700, 0, 32, 2),
        };
        if (Axis is not null)
            AddAxis(tables, advances.Length);
        if (Colored is { } shown)
        {
            tables["COLR"] = new Data()
                .I16(0, 1)
                .U32(14, 20)
                .I16(2)
                .I16(Array.IndexOf(characters, shown) + 1, 0, Layers)
                .I16(1, 0, 2, 0xFFFF);
            tables["CPAL"] = new Data().I16(0, 1, 1, 1).U32(14).I16(0).Raw(0, 0, 255, 255);
        }
        if (Kerned is { } near)
            tables["kern"] = new Data()
                .I16(0, 1, 0, 20, 1, 1, 6, 0, 0)
                .I16(Array.IndexOf(characters, near[0]) + 1, Array.IndexOf(characters, near[1]) + 1, -200);
        if (Ligature is { } pair)
            tables["GSUB"] = Ligatures(
                Array.IndexOf(characters, pair[0]) + 1,
                Array.IndexOf(characters, pair[1]) + 1,
                advances.Length - 1,
                LigatureFeature,
                Lookups
            );
        return File(tables);
    }

    private void AddZigzag(Data glyphs, int advance)
    {
        glyphs.I16(1, 50, 0, advance - 50, 700).I16(Zigzag - 1, 0).Raw([.. Enumerable.Repeat((byte)1, Zigzag)]);
        (int X, int Y)[] points =
        [
            .. Enumerable.Range(0, Zigzag).Select(i => (50 + i * 137 % (advance - 100), (int)(i * 271L % 700))),
        ];
        (int X, int Y)[] before = [(0, 0), .. points];
        glyphs.I16([.. points.Select((point, i) => point.X - before[i].X)]);
        glyphs.I16([.. points.Select((point, i) => point.Y - before[i].Y)]);
    }

    private static Data CharacterMap(int[] characters)
    {
        int[] near = [.. characters.Where(c => c < 0xFFFF)];
        int count = near.Length + 1,
            power = (int)Math.Log2(count);
        int[] glyphs = [.. near.Select(c => Array.IndexOf(characters, c) + 1 - c)];
        Data narrow = new Data()
            .I16(4, 16 + 8 * count, 0, 2 * count, 2 << power, power, 2 * count - (2 << power))
            .I16([.. near, 0xFFFF, 0])
            .I16([.. near, 0xFFFF])
            .I16([.. glyphs, 1])
            .I16(new int[count]);
        Data wide = new Data().I16(12, 0).U32((uint)(16 + 12 * characters.Length), 0, (uint)characters.Length);
        for (int i = 0; i < characters.Length; i++)
            wide.U32((uint)characters[i], (uint)characters[i], (uint)i + 1);
        return new Data()
            .I16(0, 2, 3, 1)
            .U32(20)
            .I16(3, 10)
            .U32((uint)(20 + narrow.Length))
            .Raw(narrow.ToArray())
            .Raw(wide.ToArray());
    }

    private void AddAxis(SortedDictionary<string, Data> tables, int glyphs)
    {
        tables["fvar"] = new Data()
            .I16(1, 0, 16, 2, 1, 20, 0, 8)
            .Raw(Encoding.ASCII.GetBytes(Axis!))
            .U32(100 << 16, 400 << 16, 900 << 16)
            .I16(0, 1);
        Data region = new Data().I16(1, 1, 0, 0x4000, 0x4000);
        tables["HVAR"] = new Data()
            .U32(0x10000, 20, 0, 0, 0)
            .I16(1)
            .U32(12)
            .I16(1)
            .U32((uint)(12 + region.Length))
            .Raw(region.ToArray())
            .I16(glyphs, 1, 1, 0)
            .I16([.. Enumerable.Repeat(200, glyphs)]);
        tables["gvar"] = new Data()
            .I16(1, 0, 1, 0)
            .U32((uint)(20 + 2 * (glyphs + 1)))
            .I16(glyphs, 0)
            .U32((uint)(20 + 2 * (glyphs + 1)))
            .I16(new int[glyphs + 1]);
    }

    private static Data Ligatures(int first, int second, int made, string feature, int lookups) =>
        new Data()
            .U32(0x10000)
            .I16(10, 30, 42 + 2 * lookups)
            .I16(1)
            .Raw("DFLT"u8.ToArray())
            .I16(8, 4, 0, 0, 0xFFFF, 1, 0)
            .I16(1)
            .Raw(Encoding.ASCII.GetBytes(feature))
            .I16(8, 0, lookups)
            .I16([.. Enumerable.Range(0, lookups)])
            .I16(lookups)
            .I16([.. Enumerable.Repeat(2 + 2 * lookups, lookups)])
            .I16(4, 0, 1, 8)
            .I16(1, 8, 1, 14, 1, 1, first, 1, 4, made, 2, second);

    private static byte[] File(SortedDictionary<string, Data> tables)
    {
        int power = (int)Math.Log2(tables.Count);
        Data directory = new Data().U32(0x10000).I16(tables.Count, 16 << power, power, 16 * tables.Count - (16 << power));
        var body = new Data();
        int start = 12 + 16 * tables.Count;
        foreach ((string tag, Data table) in tables)
        {
            byte[] bytes = table.ToArray();
            byte[] padded = [.. bytes, .. new byte[-bytes.Length & 3]];
            uint sum = 0;
            for (int i = 0; i < padded.Length; i += 4)
                sum += BinaryPrimitives.ReadUInt32BigEndian(padded.AsSpan(i));
            directory.Raw(Encoding.ASCII.GetBytes(tag)).U32(sum, (uint)(start + body.Length), (uint)bytes.Length);
            body.Raw(padded);
        }
        return [.. directory.ToArray(), .. body.ToArray()];
    }

    private sealed class Data
    {
        private readonly List<byte> _bytes = [];

        public int Length => _bytes.Count;

        public Data I16(params int[] values)
        {
            foreach (int value in values)
                _bytes.AddRange([(byte)(value >> 8), (byte)value]);
            return this;
        }

        public Data U32(params uint[] values)
        {
            foreach (uint value in values)
                _bytes.AddRange([(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value]);
            return this;
        }

        public Data Raw(params byte[] values)
        {
            _bytes.AddRange(values);
            return this;
        }

        public byte[] ToArray() => [.. _bytes];
    }
}
