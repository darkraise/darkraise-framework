// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/font/cpdf_cidfont.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Collections.Concurrent;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Fonts;

/// <summary>A font whose codes have one byte or more and lead to numbered characters, the CIDs.</summary>
internal sealed class CompositeFont : PdfFont
{
    private const int CidCount = 65_536;

    private readonly CMap _map;
    private readonly CharacterSet _set;
    private readonly CharacterCollection? _collection;
    private readonly PdfDictionary _descendant;
    private readonly bool _isTrueType;
    private readonly bool _hasGlyphMap;
    private readonly ReadOnlyMemory<byte> _glyphMap;

    // The first bytes of a Chinese font without a name for its encoding, which are all as wide.
    private readonly bool _hasFixedLatin;
    private readonly int _defaultWidth;
    private readonly int _defaultOriginY = 880;
    private readonly int _defaultAdvance = -1000;
    private readonly Metrics _widths;
    private readonly Metrics _verticals;
    private readonly ConcurrentDictionary<int, GlyphBox> _boxes = new();
    private readonly FontCache _fonts;

    private CompositeFont(
        PdfDictionary dictionary,
        PdfDictionary descendant,
        CMap map,
        PdfFile file,
        PdfWork work,
        CancellationToken cancellationToken
    )
        : base(dictionary, file, work, cancellationToken)
    {
        _fonts = file.Fonts;
        _map = map;
        _descendant = descendant;
        _hasFixedLatin = ReferenceEquals(dictionary, descendant);
        _isTrueType = _hasFixedLatin || descendant.GetName("Subtype") != "CIDFontType0";
        Name = ReadName(descendant);
        if (descendant.GetDictionary("FontDescriptor") is { } descriptor)
            ReadDescriptor(descriptor, work, cancellationToken);
        _set =
            map.Set != CharacterSet.None
                ? map.Set
                : CharacterCollection.FromOrdering(
                    descendant.GetDictionary("CIDSystemInfo")?["Ordering"] switch
                    {
                        PdfString text => System.Text.Encoding.Latin1.GetString(text.Bytes),
                        PdfName name => name.Value,
                        _ => null,
                    }
                );
        _collection = CharacterCollection.Get(_set);
        _defaultWidth = descendant.GetInt32("DW", 1000);
        _widths = Metrics.Read(_hasFixedLatin ? null : descendant.GetArray("W"), 1, work);
        if (!IsEmbedded)
            Program = StandardFonts.Substitute(Name, _isTrueType, Flags, StemWidth * 5, ItalicAngle);
        if (descendant["CIDToGIDMap"] is PdfStream stream)
        {
            _hasGlyphMap = true;
            _glyphMap = Decode(stream, work, cancellationToken);
        }

        if (IsVertical)
        {
            _verticals = Metrics.Read(descendant.GetArray("W2"), 3, work);
            if (descendant.GetArray("DW2") is { } defaults)
                (_defaultOriginY, _defaultAdvance) = (Get(defaults, 0), Get(defaults, 1));
        }

        CompleteMetrics();
    }

    internal override bool IsVertical => _map.IsVertical;

    internal override bool HasOtherWidths => !IsEmbedded && !IsVertical;

    internal static CompositeFont? CreateNamed(
        PdfDictionary dictionary,
        PdfFile file,
        PdfWork work,
        CancellationToken cancellationToken
    )
    {
        if (
            dictionary.GetArray("DescendantFonts") is not { Count: 1 } descendants
            || descendants.GetDictionary(0) is not { } descendant
        )
            return null;
        CMap? map = dictionary["Encoding"] switch
        {
            PdfName name => CMap.Find(name.Value),
            PdfStream stream => CMap.Read(stream.DecodeKnown(work, file.Limits.MaxStreamBytes, cancellationToken), file, work),
            _ => null,
        };
        return map is null ? null : new CompositeFont(dictionary, descendant, map, file, work, cancellationToken);
    }

    /// <summary>One of the Chinese fonts that files name as a TrueType font.</summary>
    internal static CompositeFont CreateChinese(
        PdfDictionary dictionary,
        PdfFile file,
        PdfWork work,
        CancellationToken cancellationToken
    ) => new(dictionary, dictionary, CMap.Find("GBK-EUC-H"), file, work, cancellationToken);

    internal override uint ReadCode(ReadOnlySpan<byte> text, ref int at) => _map.ReadCode(text, ref at);

    internal override int GetLength(uint code) => _map.GetLength(code);

    internal override string GetText(uint code)
    {
        if (base.GetText(code) is { Length: > 0 } text)
            return text;
        char character = _map.Kind switch
        {
            CodeKind.Unicode => (char)code,
            _ when _map.IsKnown => _collection?.GetCharacter(_map.GetCid(code)) ?? '\0',
            _ => '\0',
        };
        return character == '\0' ? "" : character.ToString();
    }

    internal override uint? FindSpace()
    {
        if (base.FindSpace() is > 0 and uint code)
            return code;
        if (_map.Kind == CodeKind.Unknown || (_map.Kind == CodeKind.Cid && _collection is null))
            return 0;
        for (int cid = 0; _map.Kind == CodeKind.Cid && cid < CidCount; cid++)
        {
            if (_collection!.GetCharacter(cid) == ' ')
                return (uint)cid;
        }

        return ' ';
    }

    internal override int GetWidth(uint code) =>
        code < 0x80 && _hasFixedLatin ? (code is >= 32 and < 127 ? 500 : 0)
        : _widths.Find(_map.GetCid(code)) is { } width ? width.A
        : _defaultWidth;

    /// <summary>How far a code moves the next one down, mostly a negative number.</summary>
    internal int GetVerticalAdvance(uint code) =>
        _verticals.Find(_map.GetCid(code)) is { } metric ? (short)metric.A : (short)_defaultAdvance;

    /// <summary>Where the middle of a glyph's upper edge is, which vertical texts are placed by.</summary>
    internal (int X, int Y) GetVerticalOrigin(uint code)
    {
        int cid = _map.GetCid(code);
        return _verticals.Find(cid) is { } metric
            ? ((short)metric.B, (short)metric.C)
            : ((short)((_widths.Find(cid)?.A ?? _defaultWidth) / 2), (short)_defaultOriginY);
    }

    internal override GlyphBox GetBox(uint code) =>
        GetGlyph(code) is var glyph and >= 0 and <= ushort.MaxValue ? _boxes.GetOrAdd(glyph, MeasureBox) : default;

    private GlyphBox MeasureBox(int glyph)
    {
        const int BytesPerBox = 64;
        _fonts.Count(BytesPerBox);
        return Program?.GetBox(glyph, CancellationToken.None) is { } box
            ? box with
            {
                Top = (int)Math.Min(box.Top + (box.Top / 64L), int.MaxValue),
            }
            : default;
    }

    internal override int GetGlyph(uint code)
    {
        int cid = _map.GetCid(code);
        if (!IsEmbedded && (!_hasGlyphMap || _collection is not null))
            return FindCharacter(code, cid);
        if (!_hasGlyphMap)
            return cid;
        int at = cid * 2;
        return at + 2 <= _glyphMap.Length ? (_glyphMap.Span[at] << 8) | _glyphMap.Span[at + 1] : -1;
    }

    // The glyph of a font that stands in for the file's.
    private int FindCharacter(uint code, int cid)
    {
        string text = cid != 0 && _collection?.GetCharacter(cid) is { } known and not '\0' ? known.ToString() : GetText(code);
        if (text.Length == 0)
        {
            const int FirstCid = 31;
            // The standard characters of Courier Std by their numbers.
            if (
                Name is "CourierStd" or "CourierStd-Bold" or "CourierStd-BoldOblique" or "CourierStd-Oblique"
                && code < 256 - FirstCid
                && FontEncodings.GetName(FontEncodingKind.WinAnsi, (int)code + FirstCid) is { } name
                && Program!.Unicode?.Find(FontEncodings.GetText(name)) is { } glyph and > 0
            )
                return glyph;
            return code == 0 ? -1 : (int)Math.Min(code, int.MaxValue);
        }

        if (_set == CharacterSet.Japan1)
        {
            text = text switch
            {
                "\\" => "/",
                "\u00A5" => "\\",
                _ => text,
            };
        }

        return Program!.Unicode?.Find(text) is { } found and > 0 ? found : -1;
    }

    /// <summary>Numbers given for ranges of CIDs, of which the first range with a CID counts.</summary>
    private readonly struct Metrics
    {
        private const int RowLength = 256;
        private const int BytesPerRange = 24;

        // By rows, since the fonts of most files have only a few of their glyphs.
        private readonly List<Metric>? _ranges;
        private readonly int[]?[]? _rangeOfCid;

        private Metrics(List<Metric> ranges, PdfWork work)
        {
            work.Charge(CidCount / RowLength * 8);
            _ranges = ranges;
            _rangeOfCid = new int[CidCount / RowLength][];
            for (int i = 0; i < ranges.Count; i++)
            {
                int first = Math.Max(ranges[i].First, 0),
                    last = Math.Min(ranges[i].Last, CidCount - 1);
                work.Charge(Math.Max((long)last - first + 1, 0) + 8);
                for (int cid = first; cid <= last; cid++)
                {
                    ref int[]? row = ref _rangeOfCid[cid / RowLength];
                    if (row is null)
                    {
                        work.Charge(RowLength * sizeof(int));
                        row = new int[RowLength];
                    }

                    if (row[cid % RowLength] == 0)
                        row[cid % RowLength] = i + 1;
                }
            }
        }

        internal Metric? Find(int cid) =>
            _rangeOfCid?[cid / RowLength]?[cid % RowLength] is > 0 and var place ? _ranges![place - 1] : null;

        // Either a first CID and an array of each one's numbers, or a first and a last CID and the numbers of all.
        internal static Metrics Read(PdfArray? array, int count, PdfWork work)
        {
            var ranges = new List<Metric>();
            int first = 0,
                last = 0,
                known = 0;
            Span<int> values = stackalloc int[3];
            for (int i = 0; i < array?.Count; i++)
            {
                PdfObject item = array[i];
                if (item is PdfArray each)
                {
                    if (known != 1)
                        break;
                    known = 0;
                    for (int j = 0; j < each.Count && first < CidCount; j += count, first++)
                        Add(new Metric(first, first, Get(each, j), Get(each, j + 1), Get(each, j + 2)));
                }
                else if (item is not PdfNull)
                {
                    int value = (item as PdfNumber)?.ToInt32() ?? 0;
                    if (known == 0)
                        first = value;
                    else if (known == 1)
                        last = value;
                    else
                        values[known - 2] = value;
                    if (++known == 2 + count)
                    {
                        Add(new Metric(first, last, values[0], values[1], values[2]));
                        known = 0;
                    }
                }
            }

            return ranges.Count == 0 ? default : new Metrics(ranges, work);

            void Add(Metric range)
            {
                work.Charge(BytesPerRange);
                ranges.Add(range);
            }
        }
    }

    private readonly record struct Metric(int First, int Last, int A, int B, int C);
}
