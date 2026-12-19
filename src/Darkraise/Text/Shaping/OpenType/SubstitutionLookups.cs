// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/OT/Layout/GSUB/GSUB.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.OpenType;

// Every GSUB lookup type (the files of OT/Layout/GSUB): single, multiple, alternate, ligature, context, chained
// context, extension and reverse chained single substitution. Positions are absolute in the table; 0 is a Null
// subtable, which applies nowhere.
internal static class SubstitutionLookups
{
    public const int Single = 1;
    public const int Multiple = 2;
    public const int Alternate = 3;
    public const int Ligature = 4;
    public const int Context = 5;
    public const int ChainContext = 6;
    public const int Extension = 7;
    public const int ReverseChainSingle = 8;

    // SubstLookup::is_reverse: an Extension lookup takes its first subtable's type.
    public static bool IsReverse(LayoutTable gsub, int lookup)
    {
        int type = gsub.GetLookupType(lookup);
        if (type == Extension)
        {
            if (gsub.GetSubtableCount(lookup) == 0)
            {
                return false;
            }

            int subtable = gsub.GetSubtableOffset(lookup, 0);
            TableReader table = gsub.Reader;
            type = subtable != 0 && table.UInt16(subtable) == 1 ? table.UInt16(subtable + 2) : 0;
        }

        return type == ReverseChainSingle;
    }

    // hb_ot_layout_lookup_accelerator_t::apply: the first subtable that applies at the current glyph.
    public static bool ApplyLookup(ApplyContext c, int lookup)
    {
        LayoutTable gsub = c.Layout;
        int type = gsub.GetLookupType(lookup);
        int count = gsub.GetSubtableCount(lookup);
        // The first subtable is paid for by the glyph's step of the lookup's walk, or by the nested lookup's operation.
        c.Buffer.ConsumeOperations(Math.Max(0, count - 1));
        for (int i = 0; i < count; i++)
        {
            if (Apply(c, type, gsub.GetSubtableOffset(lookup, i)))
            {
                return true;
            }
        }

        return false;
    }

    // SubstLookup::dispatch_recurse_func: a nested lookup applies at the current glyph with its own flags and match
    // positions, whatever its mask.
    public static bool Recurse(ApplyContext c, int lookupIndex)
    {
        LayoutTable gsub = c.Layout;
        int lookup = gsub.LookupOffset(lookupIndex);
        int savedProps = c.LookupProps;
        int savedIndex = c.LookupIndex;
        c.LookupIndex = lookupIndex;
        c.SetLookupProps(gsub.GetLookupProps(lookup));
        int[] savedPositions = c.SwapInMatchPositions();
        try
        {
            return lookupIndex < gsub.LookupCount && ApplyLookup(c, lookup);
        }
        finally
        {
            c.RestoreMatchPositions(savedPositions);
            c.LookupIndex = savedIndex;
            c.SetLookupProps(savedProps);
        }
    }

    // SubstLookupSubTable::dispatch for apply.
    public static bool Apply(ApplyContext c, int type, int subtable)
    {
        if (subtable == 0)
        {
            return false;
        }

        TableReader table = c.Table;
        switch (type)
        {
            case Single:
                return ApplySingle(c, table, subtable);
            case Multiple:
            {
                if (table.UInt16(subtable) != 1)
                {
                    return false;
                }

                int index = CoverageIndex(c, table, subtable);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }

                return ApplySequence(c, table, ContextLookups.OffsetArrayItem(table, subtable, subtable + 4, index));
            }
            case Alternate:
            {
                if (table.UInt16(subtable) != 1)
                {
                    return false;
                }

                int index = CoverageIndex(c, table, subtable);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }

                return ApplyAlternateSet(c, table, ContextLookups.OffsetArrayItem(table, subtable, subtable + 4, index));
            }
            case Ligature:
            {
                if (table.UInt16(subtable) != 1)
                {
                    return false;
                }

                int index = CoverageIndex(c, table, subtable);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }

                return ApplyLigatureSet(c, table, ContextLookups.OffsetArrayItem(table, subtable, subtable + 4, index));
            }
            case Context:
                return ContextLookups.ApplyContext(c, subtable);
            case ChainContext:
                return ContextLookups.ApplyChainContext(c, subtable);
            case Extension:
            {
                if (table.UInt16(subtable) != 1)
                {
                    return false;
                }

                long target = subtable + (long)table.UInt32(subtable + 4);
                return target != subtable && target <= int.MaxValue && Apply(c, table.UInt16(subtable + 2), (int)target);
            }
            case ReverseChainSingle:
                return ApplyReverseChainSingle(c, table, subtable);
            default:
                return false;
        }
    }

    // SubstLookupSubTable::dispatch for hb_would_apply_context_t: whether the subtable would substitute the glyphs, all
    // of them its input; zeroContext refuses chained rules with backtrack or lookahead.
    public static bool WouldApply(
        TableReader table,
        int type,
        int subtable,
        ReadOnlySpan<int> glyphs,
        bool zeroContext,
        ShapingBuffer budget
    )
    {
        if (subtable == 0)
        {
            return false;
        }

        budget.ConsumeOperations(1);

        int format = table.UInt16(subtable);
        switch (type)
        {
            case Single when format is 1 or 2:
            case Multiple when format == 1:
            case Alternate when format == 1:
            case ReverseChainSingle when format == 1:
                return glyphs.Length == 1 && FirstCoverage(table, subtable).GetIndex(glyphs[0]) != Coverage.NotCovered;
            case Ligature when format == 1:
            {
                int index = FirstCoverage(table, subtable).GetIndex(glyphs[0]);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }

                // LigatureSet::would_apply and Ligature::would_apply: the same glyphs as one ligature's components.
                int ligatureSet = ContextLookups.OffsetArrayItem(table, subtable, subtable + 4, index);
                int count = ligatureSet == 0 ? 0 : table.UInt16(ligatureSet);
                budget.ConsumeOperations(count);
                for (int i = 0; i < count; i++)
                {
                    int ligature = ContextLookups.OffsetFrom(table, ligatureSet, ligatureSet + 2 + (2 * i));
                    int lenP1 = ligature == 0 ? 0 : table.UInt16(ligature + 2);
                    if (glyphs.Length != lenP1)
                    {
                        continue;
                    }

                    int j = 1;
                    while (j < glyphs.Length && glyphs[j] == table.UInt16(ligature + 4 + (2 * (j - 1))))
                    {
                        j++;
                    }

                    if (j == glyphs.Length)
                    {
                        return true;
                    }
                }

                return false;
            }
            case Context:
                return ContextLookups.WouldApplyContext(table, subtable, glyphs, budget);
            case ChainContext:
                return ContextLookups.WouldApplyChainContext(table, subtable, glyphs, zeroContext, budget);
            case Extension when format == 1:
            {
                long target = subtable + (long)table.UInt32(subtable + 4);
                return target != subtable
                    && target <= int.MaxValue
                    && WouldApply(table, table.UInt16(subtable + 2), (int)target, glyphs, zeroContext, budget);
            }
            default:
                return false;
        }
    }

    // hb_collect_coverage_context_t over one subtable, the accelerator's digest: the coverage of its first glyph; a
    // format the dispatch does not know adds nothing.
    public static int CollectCoverage(TableReader table, int type, int subtable, ref SetDigest digest)
    {
        if (subtable == 0)
        {
            return 0;
        }

        int format = table.UInt16(subtable);
        switch (type)
        {
            case Single when format is 1 or 2:
            case Multiple when format == 1:
            case Alternate when format == 1:
            case Ligature when format == 1:
            case ReverseChainSingle when format == 1:
            case Context or ChainContext when format is 1 or 2:
                return FirstCoverage(table, subtable).Collect(ref digest);
            case Context when format == 3:
                return new Coverage(table, ContextLookups.OffsetFrom(table, subtable, subtable + 6)).Collect(ref digest);
            case ChainContext when format == 3:
            {
                int input = subtable + 4 + (2 * table.UInt16(subtable + 2));
                int first = table.UInt16(input) == 0 ? 0 : ContextLookups.OffsetFrom(table, subtable, input + 2);
                return new Coverage(table, first).Collect(ref digest);
            }
            case Extension when format == 1:
            {
                long target = subtable + (long)table.UInt32(subtable + 4);
                return target != subtable && target <= int.MaxValue
                    ? CollectCoverage(table, table.UInt16(subtable + 2), (int)target, ref digest)
                    : 0;
            }
            default:
                return 0;
        }
    }

    private static Coverage FirstCoverage(TableReader table, int subtable) =>
        new(table, ContextLookups.OffsetFrom(table, subtable, subtable + 2));

    private static int CoverageIndex(ApplyContext c, TableReader table, int subtable) =>
        new Coverage(table, ContextLookups.OffsetFrom(table, subtable, subtable + 2)).GetIndex(c.Buffer.Cur().Codepoint);

    private static bool ApplySingle(ApplyContext c, TableReader table, int subtable)
    {
        switch (table.UInt16(subtable))
        {
            case 1:
            {
                if (CoverageIndex(c, table, subtable) == Coverage.NotCovered)
                {
                    return false;
                }

                int glyph = (c.Buffer.Cur().Codepoint + table.UInt16(subtable + 4)) & 0xFFFF;
                c.ReplaceGlyph(glyph);
                return true;
            }
            case 2:
            {
                int index = CoverageIndex(c, table, subtable);
                if (index == Coverage.NotCovered || index >= table.UInt16(subtable + 4))
                {
                    return false;
                }

                c.ReplaceGlyph(table.UInt16(subtable + 6 + (2 * index)));
                return true;
            }
            default:
                return false;
        }
    }

    // Sequence::apply: one glyph replaces in place; none deletes (the spec forbids it, Uniscribe allows it); more
    // output components.
    private static bool ApplySequence(ApplyContext c, TableReader table, int sequence)
    {
        int count = sequence == 0 ? 0 : table.UInt16(sequence);
        if (count == 1)
        {
            c.ReplaceGlyph(table.UInt16(sequence + 2));
            return true;
        }

        if (count == 0)
        {
            c.Buffer.DeleteGlyph();
            return true;
        }

        ShapingBuffer buffer = c.Buffer;
        int klass = UnicodeProps.IsLigatureGlyph(buffer.Cur()) ? GlyphProps.BaseGlyph : 0;
        int ligId = LigatureProps.GetLigId(buffer.Cur());
        for (int i = 0; i < count; i++)
        {
            // A glyph attached to a ligature keeps that attachment.
            if (ligId == 0)
            {
                LigatureProps.SetForComponent(ref buffer.Cur(), i);
            }

            c.OutputGlyphForComponent(table.UInt16(sequence + 2 + (2 * i)), klass);
        }

        buffer.SkipGlyph();
        return true;
    }

    // AlternateSet::apply: the feature's value picks the alternate, at random for 'rand' at its maximum value.
    private static bool ApplyAlternateSet(ApplyContext c, TableReader table, int alternateSet)
    {
        int count = alternateSet == 0 ? 0 : table.UInt16(alternateSet);
        if (count == 0)
        {
            return false;
        }

        uint glyphMask = c.Buffer.Cur().Mask;
        uint lookupMask = c.LookupMask;

        // Breaks if two features enabled this lookup together, as HarfBuzz's.
        int shift = System.Numerics.BitOperations.TrailingZeroCount(lookupMask);
        uint altIndex = (lookupMask & glyphMask) >> shift;
        if (altIndex == FeatureMap.MaxValue && c.Random)
        {
            c.Buffer.UnsafeToBreak(0, c.Buffer.Len);
            altIndex = (c.RandomNumber() % (uint)count) + 1;
        }

        if (altIndex > count || altIndex == 0)
        {
            return false;
        }

        c.ReplaceGlyph(table.UInt16(alternateSet + 2 + (2 * ((int)altIndex - 1))));
        return true;
    }

    // LigatureSet::apply with its fast path for more than one ligature (HarfBuzz's 'seconds' digest belongs to its
    // lookup cache, which is not ported).
    private static bool ApplyLigatureSet(ApplyContext c, TableReader table, int ligatureSet)
    {
        int numLigatures = ligatureSet == 0 ? 0 : table.UInt16(ligatureSet);
        c.Buffer.ConsumeOperations(numLigatures);
        if (numLigatures <= 1)
        {
            return ApplyLigatures(c, table, ligatureSet, numLigatures);
        }

        // Match the second component here instead of in the ligation code.
        SkippingIterator iterator = c.IterInput;
        iterator.Reset(c.Buffer.Idx);
        iterator.SetMatchFunc(new MatchFunc(MatchKind.Always));
        iterator.SetGlyphData(-1);
        if (!iterator.Next(out int unsafeTo))
        {
            return ApplyLigatures(c, table, ligatureSet, numLigatures);
        }

        int second = c.Buffer.Info[iterator.Idx].Codepoint;
        unsafeTo = iterator.Idx + 1;
        if (iterator.MaySkip(c.Buffer.Info[iterator.Idx]) != MaySkip.No)
        {
            // A skippable next glyph, such as a default ignorable, rules the fast path out.
            return ApplyLigatures(c, table, ligatureSet, numLigatures);
        }

        bool unsafeToConcat = false;
        for (int i = 0; i < numLigatures; i++)
        {
            int ligature = ContextLookups.OffsetFrom(table, ligatureSet, ligatureSet + 2 + (2 * i));
            int lenP1 = ligature == 0 ? 0 : table.UInt16(ligature + 2);
            if (lenP1 <= 1 || table.UInt16(ligature + 4) == second)
            {
                if (ApplyLigature(c, table, ligature))
                {
                    if (unsafeToConcat)
                    {
                        c.Buffer.UnsafeToConcat(c.Buffer.Idx, unsafeTo);
                    }

                    return true;
                }
            }
            else
            {
                unsafeToConcat = true;
            }
        }

        if (unsafeToConcat)
        {
            c.Buffer.UnsafeToConcat(c.Buffer.Idx, unsafeTo);
        }

        return false;
    }

    private static bool ApplyLigatures(ApplyContext c, TableReader table, int ligatureSet, int numLigatures)
    {
        for (int i = 0; i < numLigatures; i++)
        {
            if (ApplyLigature(c, table, ContextLookups.OffsetFrom(table, ligatureSet, ligatureSet + 2 + (2 * i))))
            {
                return true;
            }
        }

        return false;
    }

    // Ligature::apply: a ligature of one component replaces in place and is not a ligation.
    private static bool ApplyLigature(ApplyContext c, TableReader table, int ligature)
    {
        int count = ligature == 0 ? 0 : table.UInt16(ligature + 2);
        if (count == 0)
        {
            return false;
        }

        int ligatureGlyph = table.UInt16(ligature);
        if (count == 1)
        {
            c.ReplaceGlyph(ligatureGlyph);
            return true;
        }

        if (count > c.MaxContextLength)
        {
            return false;
        }

        if (!ContextLookups.MatchInput(c, count, ligature + 4, MatchFunc.Glyph, out int matchEnd, out int totalComponents))
        {
            c.Buffer.UnsafeToConcat(c.Buffer.Idx, matchEnd);
            return false;
        }

        ContextLookups.LigateInput(c, count, matchEnd, ligatureGlyph, totalComponents);
        return true;
    }

    // ReverseChainSingleSubstFormat1::apply: only at the top level, never through a context lookup.
    private static bool ApplyReverseChainSingle(ApplyContext c, TableReader table, int subtable)
    {
        if (table.UInt16(subtable) != 1)
        {
            return false;
        }

        int index = CoverageIndex(c, table, subtable);
        if (index == Coverage.NotCovered)
        {
            return false;
        }

        if (c.NestingLevelLeft != c.MaxNestingLevel)
        {
            return false;
        }

        int backtrack = subtable + 4;
        int backtrackCount = table.UInt16(backtrack);
        int lookahead = backtrack + 2 + (2 * backtrackCount);
        int lookaheadCount = table.UInt16(lookahead);
        int substitute = lookahead + 2 + (2 * lookaheadCount);
        if (index >= table.UInt16(substitute))
        {
            return false;
        }

        var coverage = new MatchFunc(MatchKind.Coverage, default, subtable);
        int endIndex = 0;
        if (
            ContextLookups.MatchBacktrack(c, backtrackCount, backtrack + 2, coverage, out int startIndex)
            && ContextLookups.MatchLookahead(c, lookaheadCount, lookahead + 2, coverage, c.Buffer.Idx + 1, out endIndex)
        )
        {
            c.Buffer.UnsafeToBreakFromOutbuffer(startIndex, endIndex);
            c.ReplaceGlyphInplace(table.UInt16(substitute + 2 + (2 * index)));

            // The main loop, not this, moves back a glyph, so a context lookup reaching here is not surprised.
            return true;
        }

        c.Buffer.UnsafeToConcatFromOutbuffer(startIndex, endIndex);
        return false;
    }

    // SubstLookupSubTable::dispatch for sanitize; an unknown type is accepted unread, an unknown format of a known type
    // after its format is read, and neither applies anywhere.
    public static bool Sanitize(Sanitizer s, int position, int type)
    {
        if (type is < Single or > ReverseChainSingle)
        {
            return true;
        }

        if (!s.CheckStruct(position, 2))
        {
            return false;
        }

        int format = s.UInt16(position);
        switch (type)
        {
            case Single when format == 1:
                // A range coverage names many glyphs in few bytes; the budget pays for half of them.
                return s.CheckStruct(position, 6)
                    && s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.CheckOps(
                        new Coverage(s.Reader, ContextLookups.OffsetFrom(s.Reader, position, position + 2)).GetPopulation() >> 1
                    );
            case Single when format == 2:
                return s.Offset16(position + 2, position, Coverage.Sanitize) && s.CheckArray16(position + 4, 2);
            case Multiple or Alternate when format == 1:
                return s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.Offset16Array(position + 4, position, static (s, array) => s.CheckArray16(array, 2));
            case Ligature when format == 1:
                return s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.Offset16Array(position + 4, position, static (s, set) => s.Offset16Array(set, set, SanitizeLigature));
            case Context:
                return ContextLookups.SanitizeContext(s, position);
            case ChainContext:
                return ContextLookups.SanitizeChainContext(s, position);
            case Extension when format == 1:
            {
                if (!s.CheckStruct(position, 8) || s.UInt16(position + 2) == Extension)
                {
                    return false;
                }

                // The extension's offset is followed without neutering: a bad one fails the lookup's own offset. A Null
                // or far one is HarfBuzz's Null subtable, which fails the format check of a known type.
                int inner = s.UInt16(position + 2);
                long target = position + (long)s.UInt32(position + 4);
                if (target == position || target > int.MaxValue)
                {
                    return inner is < Single or > ReverseChainSingle;
                }

                return Sanitize(s, (int)target, inner);
            }
            case ReverseChainSingle when format == 1:
            {
                if (
                    !s.Offset16(position + 2, position, Coverage.Sanitize)
                    || !s.Offset16Array(position + 4, position, Coverage.Sanitize)
                )
                {
                    return false;
                }

                int lookahead = position + 6 + (2 * s.UInt16(position + 4));
                if (!s.Offset16Array(lookahead, position, Coverage.Sanitize))
                {
                    return false;
                }

                return s.CheckArray16(lookahead + 2 + (2 * s.UInt16(lookahead)), 2);
            }
            default:
                return true;
        }
    }

    private static bool SanitizeLigature(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 2) || !s.CheckStruct(position + 2, 2))
        {
            return false;
        }

        int lenP1 = s.UInt16(position + 2);
        return lenP1 == 0 || s.CheckArray(position + 4, lenP1 - 1, 2);
    }
}
