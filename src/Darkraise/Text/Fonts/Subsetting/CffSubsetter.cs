// Origin: https://github.com/typst/subsetter
// Version: subsetter 0.2.6, ported to C#; what differs is in the README of Darkraise.Text.Fonts.
// Licence: MIT or Apache-2.0, taken under MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Globalization;
using Darkraise.Imaging;
using Darkraise.Text.Fonts.Cff;

namespace Darkraise.Text.Fonts.Subsetting;

// Writes a CID-keyed CFF font whose CIDs are its glyph ids, without subroutines.
internal static class CffSubsetter
{
    private const int CopyrightOperator = 0x0C00;
    private const int NoticeOperator = 1;
    private const int BoundsOperator = 5;
    private const int MatrixOperator = 0x0C07;
    private const int CharsetOperator = 15;
    private const int CharStringsOperator = 17;
    private const int PrivateOperator = 18;
    private const int SubroutinesOperator = 19;
    private const int RosOperator = 0x0C1E;
    private const int CidCountOperator = 0x0C22;
    private const int FontDictsOperator = 0x0C24;
    private const int FontSelectOperator = 0x0C25;
    private const int FontNameOperator = 0x0C26;

    // The part of the font for the glyphs that are composed here, which have no hints and need no dictionary.
    private const int Composed = -1;

    private static readonly FontMatrix Identity = new(1, 0, 0, 1, 0, 0);

    // Null when a glyph's program does something that cannot be copied; the outlines still can.
    public static byte[]? Subset(FontInstance instance, CffFont font, GlyphSet set, MetricWork total)
    {
        var programs = new CffIndexWriter();
        var parts = new Dictionary<int, int>();
        int[] partOfGlyph = new int[set.Glyphs.Count];
        for (int i = 0; i < partOfGlyph.Length; i++)
        {
            ushort glyphId = set.Glyphs[i];
            bool isComposed = set.GetComposed(i) is not null;
            int part = isComposed ? Composed : font.GetPartIndex(glyphId);
            if (!parts.TryGetValue(part, out partOfGlyph[i]))
                parts.Add(part, partOfGlyph[i] = parts.Count);
            if (isComposed)
            {
                WriteOutline(instance, set, i, programs, total);
                continue;
            }

            var work = new GlyphWork(font.Limits, total.CancellationToken, total);
            try
            {
                if (!Type2Inliner.TryInline(font, glyphId, work, programs.Data))
                    return null;
            }
            catch (MalformedFileException e)
            {
                throw GlyphWork.Damaged(glyphId, e);
            }

            programs.End();
        }

        var strings = new CffIndexWriter();
        var kept = parts
            .Keys.Select(index =>
                index == Composed
                    ? new Part(Identity, [], null)
                    : new Part(
                        font.Parts[index].Transform ?? Identity,
                        PrivateDict(font.GetPrivateDict(font.Parts[index].Dict)),
                        AddString(strings, font.GetStringBytes(font.Parts[index].Dict.FontName))
                    )
            )
            .ToList();
        var top = new Top(font.GetNameBytes().ToArray(), font.Matrix, font.Top.Bounds)
        {
            Copyright = AddString(strings, font.GetStringBytes(font.Top.Copyright)),
            Notice = AddString(strings, font.GetStringBytes(font.Top.Notice)),
        };
        return Assemble(top, strings, kept, partOfGlyph, programs);
    }

    // `source` is the font's own CFF table, or null when it has none of version 1.
    public static byte[] FromOutlines(FontInstance font, CffFont? source, GlyphSet set, MetricWork total)
    {
        var programs = new CffIndexWriter();
        for (int i = 0; i < set.Glyphs.Count; i++)
            WriteOutline(font, set, i, programs, total);

        byte[] name = [.. (font.Face.Names.PostScriptName ?? "Font").Where(char.IsAscii).Select(character => (byte)character)];
        FontMatrix matrix = source is { IsVersion2: false } ? source.Matrix : font.Face.FontMatrix;
        var top = new Top(name, matrix, font.Face.Bounds);
        return Assemble(top, new CffIndexWriter(), [new Part(Identity, [], null)], new int[set.Glyphs.Count], programs);
    }

    private static void WriteOutline(FontInstance font, GlyphSet set, int id, CffIndexWriter programs, MetricWork total)
    {
        var outline = new Type2OutlineWriter(programs.Data, set.GetAdvanceWidth(font, id, total));
        set.SendOutline(font, id, outline, total);
        outline.End();
        programs.End();
    }

    private static byte[] Assemble(Top top, CffIndexWriter strings, List<Part> parts, int[] partOfGlyph, CffIndexWriter programs)
    {
        int registry = AddString(strings, "Adobe"u8)!.Value,
            ordering = AddString(strings, "Identity"u8)!.Value;
        var names = new CffIndexWriter();
        names.Data.Write(top.Name);
        names.End();
        var font = new SubsetWriter();
        font.Write([1, 0, 4, 4]);
        names.WriteTo(font);

        // Offsets always take five bytes, so the dictionary is as long with the right ones.
        int start = font.Length;
        TopDict(0, 0, 0, 0).WriteTo(font);
        strings.WriteTo(font);
        // No global subroutines.
        font.WriteUInt16(0);

        int charset = font.Length;
        font.WriteByte(partOfGlyph.Length == 1 ? 0 : 2);
        if (partOfGlyph.Length > 1)
        {
            font.WriteUInt16(1);
            font.WriteUInt16(partOfGlyph.Length - 2);
        }

        var dicts = new CffIndexWriter();
        foreach (Part part in parts)
        {
            Matrix(dicts.Data, part.Matrix);
            if (part.Name is { } name)
                Entry(dicts.Data, FontNameOperator, name);
            Offset(dicts.Data, part.Private.Length);
            Offset(dicts.Data, font.Length);
            Operator(dicts.Data, PrivateOperator);
            dicts.End();
            font.Write(part.Private);
        }

        int selection = font.Length;
        WriteSelection(font, partOfGlyph);
        int fontDicts = font.Length;
        dicts.WriteTo(font);
        int charStrings = font.Length;
        programs.WriteTo(font);

        byte[] file = font.ToArray();
        var final = new SubsetWriter();
        TopDict(charset, charStrings, fontDicts, selection).WriteTo(final);
        final.Written.CopyTo(file.AsSpan(start));
        return file;

        CffIndexWriter TopDict(int charset, int charStrings, int fontDicts, int selection)
        {
            var index = new CffIndexWriter();
            SubsetWriter dict = index.Data;
            Entry(dict, RosOperator, registry, ordering, 0);
            if (top.Copyright is { } copyright)
                Entry(dict, CopyrightOperator, copyright);
            if (top.Notice is { } notice)
                Entry(dict, NoticeOperator, notice);
            // Some printers want both matrices even where they are the defaults.
            Matrix(dict, top.Matrix);
            Entry(dict, BoundsOperator, top.Bounds.XMin, top.Bounds.YMin, top.Bounds.XMax, top.Bounds.YMax);
            Offset(dict, charset);
            Operator(dict, CharsetOperator);
            Offset(dict, charStrings);
            Operator(dict, CharStringsOperator);
            Entry(dict, CidCountOperator, ushort.MaxValue);
            // Apple's Preview shows nothing when these two follow the first entry.
            Offset(dict, fontDicts);
            Operator(dict, FontDictsOperator);
            Offset(dict, selection);
            Operator(dict, FontSelectOperator);
            index.End();
            return index;
        }
    }

    private static void WriteSelection(SubsetWriter font, int[] partOfGlyph)
    {
        int[] starts = [.. Enumerable.Range(0, partOfGlyph.Length).Where(i => i == 0 || partOfGlyph[i] != partOfGlyph[i - 1])];
        font.WriteByte(3);
        font.WriteUInt16(starts.Length);
        foreach (int start in starts)
        {
            font.WriteUInt16(start);
            font.WriteByte(partOfGlyph[start]);
        }

        font.WriteUInt16(partOfGlyph.Length);
    }

    // The entries as they are, without the place of the subroutines.
    private static byte[] PrivateDict(ReadOnlyMemory<byte> source)
    {
        var dict = new SubsetWriter();
        var reader = new FontReader(source.Span, "Private DICT");
        int start = 0;
        while (reader.Remaining > 0)
        {
            int first = reader.ReadByte();
            switch (first)
            {
                case 12:
                    reader.Skip(1);
                    break;
                case 28:
                    reader.Skip(2);
                    continue;
                case 29:
                    reader.Skip(4);
                    continue;
                case 30:
                    int digits;
                    do
                    {
                        digits = reader.ReadByte();
                    } while ((digits & 0x0F) != 0x0F && digits >> 4 != 0x0F);
                    continue;
                case >= 247 and <= 254:
                    reader.Skip(1);
                    continue;
                case > 21:
                    continue;
            }

            if (first != SubroutinesOperator)
                dict.Write(source.Span[start..reader.Position]);
            start = reader.Position;
        }

        return dict.ToArray();
    }

    private static int? AddString(CffIndexWriter strings, ReadOnlySpan<byte> text)
    {
        if (text.IsEmpty)
            return null;
        strings.Data.Write(text);
        strings.End();
        return CffStandardStrings.All.Length + strings.Count - 1;
    }

    private static void Matrix(SubsetWriter dict, FontMatrix matrix) =>
        Entry(dict, MatrixOperator, matrix.A, matrix.B, matrix.C, matrix.D, matrix.E, matrix.F);

    private static void Entry(SubsetWriter dict, int code, params ReadOnlySpan<double> operands)
    {
        foreach (double operand in operands)
        {
            if (operand == Math.Floor(operand) && Math.Abs(operand) <= int.MaxValue)
                Offset(dict, (int)operand);
            else
                Real(dict, operand);
        }

        Operator(dict, code);
    }

    private static void Operator(SubsetWriter dict, int code)
    {
        if (code > byte.MaxValue)
            dict.WriteByte(code >> 8);
        dict.WriteByte(code & byte.MaxValue);
    }

    private static void Offset(SubsetWriter dict, int value)
    {
        dict.WriteByte(29);
        dict.WriteUInt32((uint)value);
    }

    private static void Real(SubsetWriter dict, double value)
    {
        var digits = new List<int>();
        foreach (char character in value.ToString("E15", CultureInfo.InvariantCulture))
        {
            switch (character)
            {
                case '.':
                    digits.Add(0xA);
                    break;
                case 'E':
                    digits.Add(0xB);
                    break;
                case '-':
                    // The exponent's sign is one code with its letter.
                    if (digits is [.., 0xB])
                        digits[^1] = 0xC;
                    else
                        digits.Add(0xE);
                    break;
                case >= '0' and <= '9':
                    digits.Add(character - '0');
                    break;
            }
        }

        digits.Add(0xF);
        if (digits.Count % 2 != 0)
            digits.Add(0xF);
        dict.WriteByte(30);
        for (int i = 0; i < digits.Count; i += 2)
            dict.WriteByte((digits[i] << 4) | digits[i + 1]);
    }

    private sealed record Part(FontMatrix Matrix, byte[] Private, int? Name);

    private sealed record Top(byte[] Name, FontMatrix Matrix, FontBounds Bounds)
    {
        public int? Copyright { get; init; }

        public int? Notice { get; init; }
    }
}
