// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/font/cpdf_cmap.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>What the codes of a CMap are.</summary>
internal enum CodeKind
{
    Unknown,
    Cid,

    /// <summary>UTF-16, or its first plane.</summary>
    Unicode,

    /// <summary>One of the older encodings of East Asia.</summary>
    Local,
}

/// <summary>How the bytes of a text make codes, and the CID of each code.</summary>
internal sealed class CMap
{
    private const int TableSize = 65_536;

    // Without the ending -H or -V. The bytes are those that a second one follows; without any, all codes have two.
    private static readonly Dictionary<string, (CharacterSet Set, CodeKind Kind, byte[] LeadBytes)> Predefined = new()
    {
        ["GB-EUC"] = (CharacterSet.GB1, CodeKind.Local, [0xA1, 0xFE]),
        ["GBpc-EUC"] = (CharacterSet.GB1, CodeKind.Local, [0xA1, 0xFC]),
        ["GBK-EUC"] = (CharacterSet.GB1, CodeKind.Local, [0x81, 0xFE]),
        ["GBKp-EUC"] = (CharacterSet.GB1, CodeKind.Local, [0x81, 0xFE]),
        ["GBK2K-EUC"] = (CharacterSet.GB1, CodeKind.Local, [0x81, 0xFE]),
        ["GBK2K"] = (CharacterSet.GB1, CodeKind.Local, [0x81, 0xFE]),
        ["UniGB-UCS2"] = (CharacterSet.GB1, CodeKind.Unicode, []),
        ["UniGB-UTF16"] = (CharacterSet.GB1, CodeKind.Unicode, []),
        ["B5pc"] = (CharacterSet.CNS1, CodeKind.Local, [0xA1, 0xFC]),
        ["HKscs-B5"] = (CharacterSet.CNS1, CodeKind.Local, [0x88, 0xFE]),
        ["ETen-B5"] = (CharacterSet.CNS1, CodeKind.Local, [0xA1, 0xFE]),
        ["ETenms-B5"] = (CharacterSet.CNS1, CodeKind.Local, [0xA1, 0xFE]),
        ["UniCNS-UCS2"] = (CharacterSet.CNS1, CodeKind.Unicode, []),
        ["UniCNS-UTF16"] = (CharacterSet.CNS1, CodeKind.Unicode, []),
        ["83pv-RKSJ"] = (CharacterSet.Japan1, CodeKind.Local, [0x81, 0x9F, 0xE0, 0xFC]),
        ["90ms-RKSJ"] = (CharacterSet.Japan1, CodeKind.Local, [0x81, 0x9F, 0xE0, 0xFC]),
        ["90msp-RKSJ"] = (CharacterSet.Japan1, CodeKind.Local, [0x81, 0x9F, 0xE0, 0xFC]),
        ["90pv-RKSJ"] = (CharacterSet.Japan1, CodeKind.Local, [0x81, 0x9F, 0xE0, 0xFC]),
        ["Add-RKSJ"] = (CharacterSet.Japan1, CodeKind.Local, [0x81, 0x9F, 0xE0, 0xFC]),
        ["EUC"] = (CharacterSet.Japan1, CodeKind.Local, [0x8E, 0x8E, 0xA1, 0xFE]),
        // Named H and V: nothing is left before the ending.
        [""] = (CharacterSet.Japan1, CodeKind.Local, []),
        ["Ext-RKSJ"] = (CharacterSet.Japan1, CodeKind.Local, [0x81, 0x9F, 0xE0, 0xFC]),
        ["UniJIS-UCS2"] = (CharacterSet.Japan1, CodeKind.Unicode, []),
        ["UniJIS-UCS2-HW"] = (CharacterSet.Japan1, CodeKind.Unicode, []),
        ["UniJIS-UTF16"] = (CharacterSet.Japan1, CodeKind.Unicode, []),
        ["KSC-EUC"] = (CharacterSet.Korea1, CodeKind.Local, [0xA1, 0xFE]),
        ["KSCms-UHC"] = (CharacterSet.Korea1, CodeKind.Local, [0x81, 0xFE]),
        ["KSCms-UHC-HW"] = (CharacterSet.Korea1, CodeKind.Local, [0x81, 0xFE]),
        ["KSCpc-EUC"] = (CharacterSet.Korea1, CodeKind.Local, [0xA1, 0xFD]),
        ["UniKS-UCS2"] = (CharacterSet.Korea1, CodeKind.Unicode, []),
        ["UniKS-UTF16"] = (CharacterSet.Korea1, CodeKind.Unicode, []),
    };

    // For each count of bytes up to 4, the range that decides about each first byte.
    private readonly CodeRange[] _ranges = new CodeRange[4 * 256];
    private readonly List<CidRange> _longCodes = [];
    private int _rangeCount;
    private int _onlyLength;
    private Scheme _scheme = Scheme.TwoBytes;
    private byte[] _leadBytes = [];
    private PackedCMap? _packed;
    private ushort[]? _table;

    private CMap() { }

    private enum Scheme
    {
        OneByte,
        TwoBytes,
        OneOrTwoBytes,
        UpToFourBytes,
    }

    internal CodeKind Kind { get; private set; }

    internal CharacterSet Set { get; private set; }

    internal bool IsVertical { get; private set; }

    /// <summary>Whether its codes lead to CIDs; those of an unknown name may mean anything.</summary>
    internal bool IsKnown => _table is not null || _packed is not null || Kind == CodeKind.Cid;

    /// <summary>A CMap by its name. An unknown one takes two bytes for a code, which is its CID.</summary>
    internal static CMap Find(string name)
    {
        var map = new CMap { IsVertical = name.EndsWith('V') };
        if (name is "Identity-H" or "Identity-V")
        {
            map.Kind = CodeKind.Cid;
            return map;
        }

        string key =
            name is "H" or "V" ? ""
            : name.Length > 2 ? name[..^2]
            : name;
        if ((key.Length > 0 || name.Length == 1) && Predefined.TryGetValue(key, out var known))
        {
            map.Set = known.Set;
            map.Kind = known.Kind;
            map._leadBytes = known.LeadBytes;
            map._scheme = known.LeadBytes.Length > 0 ? Scheme.OneOrTwoBytes : Scheme.TwoBytes;
            map._packed = CharacterCollection.Get(known.Set)!.FindMap(name);
        }

        return map;
    }

    /// <summary>A CMap that the file has.</summary>
    internal static CMap Read(ReadOnlyMemory<byte> data, PdfFile file, PdfWork work)
    {
        work.Charge(TableSize * sizeof(ushort));
        var map = new CMap { _table = new ushort[TableSize] };
        using var words = new CMapWords(data, file, work);
        while (words.Next() is var token and not PdfToken.End)
        {
            if (token == PdfToken.Name && words.IsWord("WMode"u8))
                map.IsVertical = words.Next() == PdfToken.Number && words.TryGetCode(out uint mode) && mode != 0;
            else if (token == PdfToken.Name && words.IsWord("Ordering"u8))
                map.Set = words.Next() == PdfToken.LiteralString ? CharacterCollection.FromOrdering(words.GetText()) : map.Set;
            else if (token == PdfToken.Keyword && words.IsWord("begincodespacerange"u8))
                map.ReadCodeSpace(words, work);
            else if (token == PdfToken.Keyword && words.IsWord("begincidchar"u8))
                map.ReadCids(words, 2, work);
            else if (token == PdfToken.Keyword && words.IsWord("begincidrange"u8))
                map.ReadCids(words, 3, work);
        }

        map._longCodes.Sort((a, b) => a.Last.CompareTo(b.Last));
        return map;
    }

    internal int GetCid(uint code)
    {
        if (_packed is { } packed && Kind != CodeKind.Cid)
            return packed.GetCid(code);
        if (_table is null || Kind == CodeKind.Cid)
            return (ushort)code;
        if (code < TableSize)
            return _table[code];
        int low = 0,
            high = _longCodes.Count;
        while (low < high)
        {
            int middle = (low + high) / 2;
            if (_longCodes[middle].Last < code)
                low = middle + 1;
            else
                high = middle;
        }

        return low < _longCodes.Count && _longCodes[low] is var range && range.First <= code
            ? (ushort)(range.Cid + (code - range.First))
            : 0;
    }

    /// <summary>The next code of a text, whose missing bytes are 0.</summary>
    internal uint ReadCode(ReadOnlySpan<byte> text, ref int at)
    {
        uint first = Next(text, ref at);
        switch (_scheme)
        {
            case Scheme.OneByte:
                return first;
            case Scheme.TwoBytes:
                return (first << 8) | Next(text, ref at);
            case Scheme.OneOrTwoBytes:
                return IsLeadByte(first) ? (first << 8) | Next(text, ref at) : first;
        }

        Span<byte> bytes = stackalloc byte[4];
        bytes[0] = (byte)first;
        uint code = first;
        for (int length = 1; ; code = (code << 8) | bytes[length++])
        {
            switch (Match(bytes[..length]))
            {
                case CodeMatch.None:
                    return 0;
                case CodeMatch.Whole:
                    return code;
            }

            if (length == 4 || at >= text.Length)
                return 0;
            bytes[length] = text[at++];
        }

        static uint Next(ReadOnlySpan<byte> text, ref int at) => at < text.Length ? text[at++] : 0u;
    }

    /// <summary>How many bytes a code has.</summary>
    internal int GetLength(uint code) =>
        _scheme switch
        {
            Scheme.OneByte => 1,
            Scheme.TwoBytes => 2,
            Scheme.OneOrTwoBytes => code < 0x100 ? 1 : 2,
            _ => code < 0x100 ? 1
            : code < 0x10000 ? 2
            : code < 0x1000000 ? 3
            : 4,
        };

    private bool IsLeadByte(uint value)
    {
        for (int i = 0; i < _leadBytes.Length; i += 2)
        {
            if (value >= _leadBytes[i] && value <= _leadBytes[i + 1])
                return true;
        }

        return false;
    }

    // The last range that has the first byte decides, whatever the others are.
    private CodeMatch Match(ReadOnlySpan<byte> bytes)
    {
        CodeRange range = _ranges[((bytes.Length - 1) * 256) + bytes[0]];
        return range.Length == 0 ? CodeMatch.None
            : range.Length == bytes.Length ? CodeMatch.Whole
            : CodeMatch.Part;
    }

    private void AddRange(CodeRange range, PdfWork work)
    {
        _rangeCount++;
        _onlyLength = range.Length;
        for (int length = 0; length < range.Length; length++)
        {
            int first = range.GetFirst(0),
                count = range.GetLast(0) - first + 1;
            if (count <= 0)
                return;
            work.Charge(count);
            _ranges.AsSpan((length * 256) + first, count).Fill(range);
        }
    }

    private void ReadCodeSpace(CMapWords words, PdfWork work)
    {
        while (words.Next() == PdfToken.HexString && words.TryGetCode(out uint first))
        {
            int length = words.CodeLength;
            if (words.Next() != PdfToken.HexString || !words.TryGetCode(out uint last))
                break;
            if (length is >= 1 and <= 4)
                AddRange(new CodeRange(length, first, last), work);
        }

        _scheme = _rangeCount switch
        {
            0 => _scheme,
            1 => _onlyLength == 2 ? Scheme.TwoBytes : Scheme.OneByte,
            _ => Scheme.UpToFourBytes,
        };
    }

    // A code or two, and a CID.
    private void ReadCids(CMapWords words, int count, PdfWork work)
    {
        Span<uint> values = stackalloc uint[3];
        while (true)
        {
            for (int i = 0; i < count; i++)
            {
                if (words.Next() is not (PdfToken.HexString or PdfToken.Number) || !words.TryGetCode(out values[i]))
                    return;
            }

            uint first = values[0],
                last = values[count - 2];
            ushort cid = (ushort)values[count - 1];
            if (last >= TableSize)
            {
                work.Charge(16);
                _longCodes.Add(new CidRange(first, last, cid));
                continue;
            }

            work.Charge(first <= last ? last - first + 1 : 1);
            for (uint code = first; code <= last; code++)
                _table![code] = (ushort)(cid + (code - first));
        }
    }

    private enum CodeMatch
    {
        None,
        Part,
        Whole,
    }

    private readonly record struct CidRange(uint First, uint Last, ushort Cid);

    private readonly record struct CodeRange(int Length, uint First, uint Last)
    {
        internal byte GetFirst(int index) => (byte)(First >> ((Length - 1 - index) * 8));

        internal byte GetLast(int index) => (byte)(Last >> ((Length - 1 - index) * 8));
    }
}

/// <summary>The words of a CMap.</summary>
internal sealed class CMapWords(ReadOnlyMemory<byte> data, PdfFile file, PdfWork work) : IDisposable
{
    private readonly PdfReader _reader = new(ByteSource.FromMemory(data), file, work);

    /// <summary>How many bytes the last code is written with.</summary>
    internal int CodeLength { get; private set; }

    public void Dispose() => _reader.Dispose();

    internal PdfToken Next()
    {
        work.Charge(8);
        return _reader.Next();
    }

    internal bool IsWord(ReadOnlySpan<byte> word) => _reader.IsKeyword(word);

    internal string GetText() => System.Text.Encoding.Latin1.GetString(_reader.Text);

    /// <summary>The last word as a code: a number, or the digits of a string, whose count may be odd.</summary>
    internal bool TryGetCode(out uint code)
    {
        code = 0;
        ReadOnlySpan<byte> word = data.Span[(int)_reader.TokenStart..(int)_reader.Position];
        if (word is not [(byte)'<', ..])
            return _reader.TryGetInteger(out long number) && number <= uint.MaxValue && (code = (uint)number) == number;
        int digits = 0;
        foreach (byte value in word)
        {
            if (PdfReader.HexValue(value) is var digit and >= 0)
            {
                if (code > uint.MaxValue >> 4)
                    return false;
                code = (code << 4) | (uint)digit;
                digits++;
            }
        }

        CodeLength = (digits + 1) / 2;
        return digits > 0;
    }

    /// <summary>The last word, a string, as UTF-16.</summary>
    internal string GetUtf16()
    {
        ReadOnlySpan<byte> bytes = _reader.Text;
        return System.Text.Encoding.BigEndianUnicode.GetString(bytes[..(bytes.Length & ~1)]);
    }
}
