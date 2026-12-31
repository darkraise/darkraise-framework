// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/font/cpdf_tounicodemap.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>The texts of a font's codes, which the file gives so that they can be copied and searched.</summary>
internal sealed class ToUnicodeMap
{
    // As many as PDFium takes in one block; the specification says 100.
    private const int MaxEntries = 160_000;

    private readonly Dictionary<uint, string> _texts = [];
    private readonly PdfWork _work;
    private CharacterCollection? _collection;

    private ToUnicodeMap(PdfWork work) => _work = work;

    /// <summary>The last code whose text is a blank, or 0.</summary>
    internal uint Space { get; private set; }

    internal static ToUnicodeMap Read(ReadOnlyMemory<byte> data, PdfFile file, PdfWork work)
    {
        var map = new ToUnicodeMap(work);
        using var words = new CMapWords(data, file, work);
        long count = -1;
        while (words.Next() is var token and not PdfToken.End)
        {
            if (token == PdfToken.Keyword && words.IsWord("beginbfchar"u8))
                map.ReadBlock(words, count, isRanges: false);
            else if (token == PdfToken.Keyword && words.IsWord("beginbfrange"u8))
                map.ReadBlock(words, count, isRanges: true);
            else if (
                token == PdfToken.Name
                && words.GetText() is ['A', 'd', 'o', 'b', 'e', '-', .. var ordering, '-', 'U', 'C', 'S', '2']
            )
                map._collection = CharacterCollection.Get(CharacterCollection.FromOrdering(ordering)) ?? map._collection;
            // PDFium takes a word that is no number for none.
            count =
                token != PdfToken.Number ? 0
                : words.TryGetCode(out uint number) ? number
                : -1;
        }

        return map;
    }

    /// <summary>The text of a code; empty when the map has none.</summary>
    internal string Find(uint code) =>
        _texts.TryGetValue(code, out string? text) ? text
        : code <= ushort.MaxValue && _collection?.GetCharacter((int)code) is { } character and not '\0' ? character.ToString()
        : "";

    // A block with anything wrong in it, or another count of entries than it says, counts for nothing.
    private void ReadBlock(CMapWords words, long count, bool isRanges)
    {
        var entries = new List<(uint Code, string Text)>();
        long found = 0;
        bool isValid = count is >= 0 and <= MaxEntries;
        while (words.Next() is var token and not PdfToken.End)
        {
            if (token == PdfToken.Keyword && words.IsWord(isRanges ? "endbfrange"u8 : "endbfchar"u8))
                break;
            if (!isValid)
                continue;
            isValid =
                token == PdfToken.HexString
                && words.TryGetCode(out uint first)
                && (isRanges ? ReadRange(words, first, entries) : ReadCharacter(words, first, entries))
                && ++found <= count;
        }

        if (!isValid || found != count)
            return;
        foreach ((uint code, string text) in entries)
        {
            // Some programs write the last number for a glyph whose character they do not know.
            if (text.Length > 0 && text != "\uFFFF")
                _texts[code] = text;
            if (text == " ")
                Space = code;
        }
    }

    private bool ReadCharacter(CMapWords words, uint code, List<(uint Code, string Text)> entries)
    {
        Add(entries, (uint)code, words.Next() == PdfToken.HexString ? words.GetUtf16() : "");
        return true;
    }

    private bool ReadRange(CMapWords words, uint first, List<(uint Code, string Text)> entries)
    {
        if (words.Next() != PdfToken.HexString || !words.TryGetCode(out uint last))
            return false;
        // Only the last byte may differ.
        last = (first & 0xFFFF_FF00) | (last & 0xFF);
        if (first > last)
            return false;

        PdfToken token = words.Next();
        if (token == PdfToken.ArrayStart)
        {
            for (long code = first; code <= last; code++)
                Add(entries, (uint)code, words.Next() == PdfToken.HexString ? words.GetUtf16() : "");
            return words.Next() == PdfToken.ArrayEnd;
        }

        string text = token == PdfToken.HexString ? words.GetUtf16() : "";
        for (long code = first; code <= last; code++, text = GetNext(text))
            Add(entries, (uint)code, text);
        return true;
    }

    private void Add(List<(uint Code, string Text)> entries, uint code, string text)
    {
        _work.Charge(32 + (2 * text.Length));
        entries.Add((code, text));
    }

    // The next text, as if its characters were the digits of a number.
    private static string GetNext(string text)
    {
        char[] next = text.ToCharArray();
        for (int i = next.Length - 1; i >= 0 && ++next[i] == 0; i--) { }

        return new string(next);
    }
}
