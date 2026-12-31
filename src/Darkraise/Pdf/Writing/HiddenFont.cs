using System.Buffers.Binary;
using System.Text;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>
/// The font of text that is found and not seen: one glyph, half an em wide and one high, which stands for every character, as in
/// the files of Tesseract. It has an outline, because PDFium takes the place of a character from that.
/// </summary>
/// <param name="reference">The number its dictionary will have.</param>
internal sealed class HiddenFont(PdfReference reference)
{
    /// <summary>What the pen moves after each glyph, in ems.</summary>
    internal const double Width = 0.5;

    private const int UnitsPerEm = 1000;
    private const int Codes = 0x10000;

    // The codes of halves of pairs, which are no characters, stand for those that need a pair.
    private const int FirstPair = 0xD800;
    private const int EndOfPairs = 0xE000;

    private readonly Dictionary<Rune, ushort> _pairs = [];

    internal PdfReference Reference => reference;

    /// <summary>The code of a character.</summary>
    internal ushort GetCode(Rune character)
    {
        if (character.IsBmp)
            return (ushort)character.Value;
        if (!_pairs.TryGetValue(character, out ushort code))
        {
            if (FirstPair + _pairs.Count == EndOfPairs)
                return (ushort)Rune.ReplacementChar.Value;
            _pairs.Add(character, code = (ushort)(FirstPair + _pairs.Count));
        }

        return code;
    }

    internal void Write(PdfFileWriter file)
    {
        const int SymbolicFixedPitch = 5;
        PdfName name = Values.Name("GlyphlessFont");
        byte[] program = BuildFont();
        PdfReference descriptor = file.Add(
            Values.Dictionary(
                ("Type", Values.Name("FontDescriptor")),
                ("FontName", name),
                ("Flags", Values.Integer(SymbolicFixedPitch)),
                ("FontBBox", Values.Numbers(0, 0, Width * UnitsPerEm, UnitsPerEm)),
                ("ItalicAngle", Values.Integer(0)),
                ("Ascent", Values.Integer(UnitsPerEm)),
                ("Descent", Values.Integer(0)),
                ("CapHeight", Values.Integer(UnitsPerEm)),
                ("StemV", Values.Integer(80)),
                ("FontFile2", file.AddStream(Values.Dictionary(("Length1", Values.Integer(program.Length))), program))
            )
        );
        byte[] glyphs = new byte[2 * Codes];
        for (int i = 1; i < glyphs.Length; i += 2)
            glyphs[i] = 1;
        PdfReference descendant = file.Add(
            Values.Dictionary(
                ("Type", Values.Name("Font")),
                ("Subtype", Values.Name("CIDFontType2")),
                ("BaseFont", name),
                (
                    "CIDSystemInfo",
                    Values.Dictionary(
                        ("Registry", Values.Text("Adobe")),
                        ("Ordering", Values.Text("Identity")),
                        ("Supplement", Values.Integer(0))
                    )
                ),
                ("FontDescriptor", descriptor),
                ("DW", Values.Integer((long)(Width * UnitsPerEm))),
                ("CIDToGIDMap", file.AddStream(PdfDictionary.Empty, glyphs))
            )
        );
        file.Write(
            reference.Number,
            Values.Dictionary(
                ("Type", Values.Name("Font")),
                ("Subtype", Values.Name("Type0")),
                ("BaseFont", name),
                ("Encoding", Values.Name("Identity-H")),
                ("DescendantFonts", Values.Array(descendant)),
                ("ToUnicode", file.AddStream(PdfDictionary.Empty, WriteTexts()))
            )
        );
    }

    // Each code is its own text. A range may not go over a change of the first byte.
    private ReadOnlyMemory<byte> WriteTexts()
    {
        const int MostPerBlock = 100,
            Ranges = 256;
        var map = new SyntaxWriter();
        map.Raw(
            """
            /CIDInit /ProcSet findresource begin
            12 dict begin
            begincmap
            /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def
            /CMapName /Adobe-Identity-UCS def
            /CMapType 2 def
            1 begincodespacerange
            <0000> <FFFF>
            endcodespacerange

            """.ReplaceLineEndings("\n")
        );
        IEnumerable<int> whole = Enumerable.Range(0, Ranges).Where(high => high is < FirstPair >> 8 or >= EndOfPairs >> 8);
        foreach (int[] block in whole.Chunk(MostPerBlock))
        {
            map.Integer(block.Length).Raw("beginbfrange\n");
            foreach (int high in block)
                map.Raw($"<{high:X2}00> <{high:X2}FF> <{high:X2}00>\n");
            map.Raw("endbfrange\n");
        }

        foreach (KeyValuePair<Rune, ushort>[] block in _pairs.Chunk(MostPerBlock))
        {
            map.Integer(block.Length).Raw("beginbfchar\n");
            foreach ((Rune character, ushort code) in block)
                map.Raw($"<{code:X4}> ").Hex(Values.Unicode(character.ToString()).AsSpan(2)).Raw("\n");
            map.Raw("endbfchar\n");
        }

        map.Raw("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return map.Written;
    }

    // The tables that a font in a PDF file has to have (ISO 32000-1, 9.9), for an empty glyph and a box.
    private static byte[] BuildFont()
    {
        const int Glyphs = 2;
        // One outline of four points, each on the curve and one line from the last.
        byte[] box =
        [
            .. Shorts(1, 0, 0, UnitsPerEm / 2, UnitsPerEm, 3, 0),
            .. (byte[])[1, 1, 1, 1],
            .. Shorts(0, 0, UnitsPerEm / 2, 0, 0, UnitsPerEm, 0, -UnitsPerEm),
        ];
        (string Tag, byte[] Data)[] tables =
        [
            ("glyf", box),
            (
                "head",
                [
                    .. Shorts(1, 0, 1, 0, 0, 0, 0x5F0F, 0x3CF5, 0, UnitsPerEm),
                    .. new byte[16],
                    .. Shorts(0, 0, UnitsPerEm / 2, UnitsPerEm, 0, 3, 2, 0, 0),
                ]
            ),
            ("hhea", Shorts(1, 0, UnitsPerEm, 0, 0, UnitsPerEm / 2, 0, 0, UnitsPerEm / 2, 1, 0, 0, 0, 0, 0, 0, 0, 1)),
            ("hmtx", Shorts(UnitsPerEm / 2, 0, 0)),
            ("loca", Shorts(0, 0, box.Length / 2)),
            ("maxp", Shorts(1, 0, Glyphs, 4, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0)),
        ];
        const int Header = 12,
            Entry = 16;
        int at = Header + Entry * tables.Length;
        var directory = new List<byte>(Shorts(1, 0, tables.Length, 64, 2, Entry * tables.Length - 64));
        var data = new List<byte>();
        foreach ((string tag, byte[] table) in tables)
        {
            byte[] whole = new byte[(table.Length + 3) / 4 * 4];
            table.CopyTo(whole, 0);
            uint sum = 0;
            for (int i = 0; i < whole.Length; i += 4)
                sum += BinaryPrimitives.ReadUInt32BigEndian(whole.AsSpan(i));
            directory.AddRange(tag.Select(letter => (byte)letter));
            directory.AddRange(
                Shorts((int)(sum >> 16), (int)(sum & 0xFFFF), 0, at + data.Count, table.Length >> 16, table.Length & 0xFFFF)
            );
            data.AddRange(whole);
        }

        return [.. directory, .. data];
    }

    private static byte[] Shorts(params ReadOnlySpan<int> values)
    {
        byte[] bytes = new byte[2 * values.Length];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(2 * i), (ushort)values[i]);
        return bytes;
    }
}
