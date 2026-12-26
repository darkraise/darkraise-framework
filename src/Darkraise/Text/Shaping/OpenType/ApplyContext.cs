// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-layout-gsubgpos.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Shaping.OpenType;

// The match functions of hb-ot-layout-gsubgpos.hh: a glyph id, a class of a ClassDef, or a coverage at an offset from
// the subtable. HarfBuzz's cached class functions keep classes in the syllable byte; they only skip work and are not
// ported.
internal enum MatchKind : byte
{
    None,
    Always,
    Glyph,
    Class,
    Coverage,
}

internal readonly record struct MatchFunc(MatchKind Kind, ClassDefinition ClassDef = default, int CoverageBase = 0)
{
    public static MatchFunc Glyph => new(MatchKind.Glyph);

    public bool Matches(TableReader table, in GlyphInfo info, int value) =>
        Kind switch
        {
            MatchKind.Always => true,
            MatchKind.Glyph => info.Codepoint == value,
            MatchKind.Class => ClassDef.GetClass(info.Codepoint) == value,
            MatchKind.Coverage => new Coverage(table, value == 0 ? 0 : CoverageBase + value).GetIndex(info.Codepoint)
                != Coverage.NotCovered,
            _ => false,
        };
}

internal enum MaySkip : byte
{
    No,
    Yes,
    Maybe,
}

// matcher_t and skipping_iterator_t: walks the buffer forward (input and lookahead) or the out-buffer backward
// (backtrack), skipping what the lookup flags and the joiner rules say to skip.
internal sealed class SkippingIterator
{
    // match's results: MATCH, NOT_MATCH and SKIP.
    public const int Matched = 0;
    public const int NotMatched = 1;
    public const int Skipped = 2;

    private ApplyContext _c = null!;
    private int _end;
    private int _lookupProps;
    private uint _mask;
    private bool _ignoreZwnj;
    private bool _ignoreZwj;
    private bool _ignoreHidden;
    private bool _perSyllable;
    private byte _syllable;
    private MatchFunc _match;
    private int _data = -1;

    public int Idx;

    public void Init(ApplyContext c, bool contextMatch)
    {
        _c = c;
        _end = c.Buffer.Len;
        _data = -1;
        _match = default;
        _lookupProps = c.LookupProps;
        // Ignore ZWNJ when matching GPOS, or GSUB context when asked to; ZWJ when matching context, or when asked to.
        _ignoreZwnj = c.TableIndex == 1 || (contextMatch && c.AutoZwnj);
        _ignoreZwj = contextMatch || c.AutoZwj;
        // Hidden glyphs (like CGJ) are skipped during GPOS.
        _ignoreHidden = c.TableIndex == 1;
        _mask = contextMatch ? uint.MaxValue : c.LookupMask;
        // Per-syllable matching is only for GSUB.
        _perSyllable = c.TableIndex == 0 && c.PerSyllable;
        _syllable = 0;
    }

    public void SetMatchFunc(MatchFunc match) => _match = match;

    // GPOS's mark lookups walk with their own props (IgnoreMarks, or the lookup's without its ignore flags).
    public void SetLookupProps(int lookupProps) => _lookupProps = lookupProps;

    // The position in the table of the HBUINT16 values to match, -1 for none.
    public void SetGlyphData(int position) => _data = position;

    public void Reset(int startIndex)
    {
        Idx = startIndex;
        _end = _c.Buffer.Len;
        _syllable = startIndex == _c.Buffer.Idx ? _c.Buffer.Cur().Syllable : (byte)0;
    }

    // reset_fast: GPOS does not change the end or the syllable.
    public void ResetFast(int startIndex) => Idx = startIndex;

    public MaySkip MaySkip(in GlyphInfo info)
    {
        if (!_c.CheckGlyphProperty(info, _lookupProps))
        {
            return OpenType.MaySkip.Yes;
        }

        if (
            UnicodeProps.IsDefaultIgnorable(info)
            && (_ignoreZwnj || !UnicodeProps.IsZwnj(info))
            && (_ignoreZwj || !UnicodeProps.IsZwj(info))
            && (_ignoreHidden || !UnicodeProps.IsHidden(info))
        )
        {
            return OpenType.MaySkip.Maybe;
        }

        return OpenType.MaySkip.No;
    }

    // match: Matched, NotMatched or Skipped.
    public int Match(in GlyphInfo info)
    {
        MaySkip skip = MaySkip(info);
        if (skip == OpenType.MaySkip.Yes)
        {
            return Skipped;
        }

        // may_match: no for a masked-out glyph or another syllable, else the match function's answer, or maybe.
        int match;
        if ((info.Mask & _mask) == 0 || (_perSyllable && _syllable != 0 && _syllable != info.Syllable))
        {
            match = 0;
        }
        else if (_match.Kind != MatchKind.None)
        {
            match = _match.Matches(_c.Table, info, _data < 0 ? 0 : _c.Table.UInt16(_data)) ? 1 : 0;
        }
        else
        {
            match = 2;
        }

        if (match == 1 || (match == 2 && skip == OpenType.MaySkip.No))
        {
            return Matched;
        }

        return skip == OpenType.MaySkip.No ? NotMatched : Skipped;
    }

    public bool Next() => Next(out _);

    public bool Next(out int unsafeTo)
    {
        int stop = _end - 1;
        while (Idx < stop)
        {
            Idx++;
            _c.Buffer.ConsumeOperations(1);
            switch (Match(_c.Buffer.Info[Idx]))
            {
                case Matched:
                    AdvanceGlyphData();
                    unsafeTo = 0;
                    return true;
                case NotMatched:
                    unsafeTo = Idx + 1;
                    return false;
            }
        }

        unsafeTo = _end;
        return false;
    }

    public bool Prev(out int unsafeFrom)
    {
        while (Idx > 0)
        {
            Idx--;
            _c.Buffer.ConsumeOperations(1);
            switch (Match(_c.Buffer.OutInfo[Idx]))
            {
                case Matched:
                    AdvanceGlyphData();
                    unsafeFrom = 0;
                    return true;
                case NotMatched:
                    unsafeFrom = Math.Max(1, Idx) - 1;
                    return false;
            }
        }

        unsafeFrom = 0;
        return false;
    }

    private void AdvanceGlyphData()
    {
        if (_data >= 0)
        {
            _data += 2;
        }
    }
}

internal delegate bool RecurseFunc(ApplyContext c, int lookupIndex);

// hb_ot_apply_context_t: the state one table's lookups apply under, shared by GSUB and GPOS.
internal sealed class ApplyContext
{
    private readonly GlyphDefinitionTable _gdef;
    private Sanitizer? _applySanitizer;
    private readonly bool _hasGlyphClasses;
    private readonly List<int[]> _savedMatchPositions = [];
    private int _savedDepth;

    public ApplyContext(int tableIndex, ShapingFont font, ShapingBuffer buffer, LayoutTable table, RecurseFunc recurse)
    {
        TableIndex = tableIndex;
        Font = font;
        Buffer = buffer;
        Layout = table;
        Table = table.Reader;
        _gdef = font.Gdef;
        _hasGlyphClasses = font.Gdef.HasGlyphClasses;
        Recursion = recurse;
        Direction = buffer.Direction;
        MaxContextLength = font.Limits.MaxContextLength;
        NestingLevelLeft = font.Limits.MaxNestingLevel;
        MatchPositions = new int[MaxContextLength + 1];
        InitIterators();
    }

    public int TableIndex { get; }

    public ShapingFont Font { get; }

    public ShapingBuffer Buffer { get; }

    public LayoutTable Layout { get; }

    public TableReader Table { get; }

    public RecurseFunc Recursion { get; }

    public ShapingDirection Direction { get; }

    public int MaxContextLength { get; }

    public int MaxNestingLevel => Font.Limits.MaxNestingLevel;

    public SkippingIterator IterInput { get; } = new();

    public SkippingIterator IterContext { get; } = new();

    public int NestingLevelLeft;
    public uint LookupMask = 1;
    public int LookupIndex = -1;
    public int LookupProps;
    public bool AutoZwnj = true;
    public bool AutoZwj = true;
    public bool PerSyllable;
    public bool Random;

    // GPOS's mark-to-base and mark-to-ligature cache.
    public int LastBase = -1;
    public int LastBaseUntil;

    // The links ReverseCursiveMinorOffset turns around, kept between calls.
    public List<(int From, int To, short Chain, byte Type)> CursiveLinks { get; } = [];

    // The context's own hb_sanitize_context_t over the table: not writable, with a fresh budget for the call, for the
    // GPOS structures that were read past when the table was read (lazy_some_gpos). Made on first use.
    public Sanitizer ApplySanitizer =>
        _applySanitizer ??= Sanitizer.ForApply(
            Table.Data,
            Table.Tag,
            Font.Limits.SanitizeCap(Table.Length),
            Buffer.CancellationToken
        );

    public int[] MatchPositions;

    public void InitIterators()
    {
        IterInput.Init(this, false);
        IterContext.Init(this, true);
    }

    public void SetLookupMask(uint mask)
    {
        LookupMask = mask;
        LastBase = -1;
        LastBaseUntil = 0;
    }

    public void SetLookupProps(int props)
    {
        LookupProps = props;
        InitIterators();
    }

    // recurse: a nested lookup costs one operation; past the nesting level the call fails, as HarfBuzz fails the shape.
    public bool Recurse(int lookupIndex)
    {
        if (NestingLevelLeft == 0)
        {
            throw new ImageLimitExceededException("A contextual lookup nested deeper than ShapingLimits.MaxNestingLevel allows.");
        }

        Buffer.ConsumeOperations(1);
        NestingLevelLeft--;
        try
        {
            return Recursion(this, lookupIndex);
        }
        finally
        {
            NestingLevelLeft++;
        }
    }

    // The recursed lookup's own match positions (the hb_vector_t dispatch_recurse_func swaps in).
    public int[] SwapInMatchPositions()
    {
        int[] saved = MatchPositions;
        if (_savedDepth == _savedMatchPositions.Count)
        {
            _savedMatchPositions.Add(new int[MaxContextLength + 1]);
        }

        MatchPositions = _savedMatchPositions[_savedDepth++];
        return saved;
    }

    public void RestoreMatchPositions(int[] saved)
    {
        _savedDepth--;
        MatchPositions = saved;
    }

    // random_number: minstd_rand, with HarfBuzz's 32-bit product wrapping before the modulo.
    public uint RandomNumber()
    {
        Buffer.RandomState = unchecked(Buffer.RandomState * 48271u) % 2147483647u;
        return Buffer.RandomState;
    }

    public bool MatchPropertiesMark(in GlyphInfo info, int glyphProps, int matchProps)
    {
        // With a mark filtering set, the high 16 bits of the lookup props are its index.
        if ((matchProps & LayoutTable.UseMarkFilteringSet) != 0)
        {
            return _gdef.MarkSetCovers(matchProps >>> 16, info.Codepoint);
        }

        // Otherwise the high byte asks to ignore marks of another attachment type.
        if ((matchProps & LayoutTable.MarkAttachmentType) != 0)
        {
            return (matchProps & LayoutTable.MarkAttachmentType) == (glyphProps & LayoutTable.MarkAttachmentType);
        }

        return true;
    }

    public bool CheckGlyphProperty(in GlyphInfo info, int matchProps)
    {
        int glyphProps = info.GlyphProps;

        // Not covered when, for example, the glyph is a ligature and the props ignore ligatures.
        if ((glyphProps & matchProps & LayoutTable.IgnoreFlags) != 0)
        {
            return false;
        }

        if ((glyphProps & GlyphProps.Mark) != 0)
        {
            return MatchPropertiesMark(info, glyphProps, matchProps);
        }

        return true;
    }

    public void ReplaceGlyph(int glyph)
    {
        SetGlyphClass(glyph);
        Buffer.ReplaceGlyph(glyph);
    }

    public void ReplaceGlyphInplace(int glyph)
    {
        SetGlyphClass(glyph);
        Buffer.Cur().Codepoint = glyph;
    }

    public void ReplaceGlyphWithLigature(int glyph, int classGuess)
    {
        SetGlyphClass(glyph, classGuess, ligature: true);
        Buffer.ReplaceGlyph(glyph);
    }

    public void OutputGlyphForComponent(int glyph, int classGuess)
    {
        SetGlyphClass(glyph, classGuess, ligature: false, component: true);
        Buffer.OutputGlyph(glyph);
    }

    // _set_glyph_class: the substitution history bits, and the new glyph's GDEF class (or the guess without GDEF).
    private void SetGlyphClass(int glyph, int classGuess = 0, bool ligature = false, bool component = false)
    {
        ref GlyphInfo cur = ref Buffer.Cur();
        int props = cur.GlyphProps | GlyphProps.Substituted;
        if (ligature)
        {
            // Uniscribe cares only about the last transformation between ligation and multiplication.
            props |= GlyphProps.Ligated;
            props &= ~GlyphProps.Multiplied;
        }

        if (component)
        {
            props |= GlyphProps.Multiplied;
        }

        if (_hasGlyphClasses)
        {
            props &= GlyphProps.Preserve;
            cur.GlyphProps = (ushort)(props | _gdef.GetGlyphProps(glyph));
        }
        else if (classGuess != 0)
        {
            props &= GlyphProps.Preserve;
            cur.GlyphProps = (ushort)(props | classGuess);
        }
        else
        {
            cur.GlyphProps = (ushort)props;
        }
    }
}

// The lig_props() accessors of hb-ot-layout.hh: a ligature id in the top three bits, IS_LIG_BASE, and a component
// number or a component count in the low four.
internal static class LigatureProps
{
    private const int IsLigBase = 0x10;

    public static void SetForLigature(ref GlyphInfo info, int ligId, int numComponents) =>
        info.LigProps = (byte)((ligId << 5) | IsLigBase | (numComponents & 0x0F));

    public static void SetForMark(ref GlyphInfo info, int ligId, int component) =>
        info.LigProps = (byte)((ligId << 5) | (component & 0x0F));

    public static void SetForComponent(ref GlyphInfo info, int component) => SetForMark(ref info, 0, component);

    public static int GetLigId(in GlyphInfo info) => info.LigProps >> 5;

    public static int GetLigComp(in GlyphInfo info) => (info.LigProps & IsLigBase) != 0 ? 0 : info.LigProps & 0x0F;

    public static int GetLigNumComps(in GlyphInfo info) =>
        (info.GlyphProps & GlyphProps.Ligature) != 0 && (info.LigProps & IsLigBase) != 0 ? info.LigProps & 0x0F : 1;

    // _hb_allocate_lig_id: the buffer's serial in three bits, never 0.
    public static int AllocateLigId(ShapingBuffer buffer)
    {
        int ligId = buffer.NextSerial() & 0x07;
        while (ligId == 0)
        {
            ligId = buffer.NextSerial() & 0x07;
        }

        return ligId;
    }
}
