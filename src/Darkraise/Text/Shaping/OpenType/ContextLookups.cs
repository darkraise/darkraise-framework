// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-layout-gsubgpos.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.OpenType;

// The input, backtrack and lookahead matching, ligation and nested-lookup application shared by GSUB and GPOS, and
// the context (type 5 / 7) and chained context (type 6 / 8) subtables with their rule sets' fast paths. Positions are
// absolute in the table.
internal static class ContextLookups
{
    // match_input: matches count - 1 glyphs after the current one; MatchPositions[0..count) receives their indices.
    public static bool MatchInput(
        ApplyContext c,
        int count,
        int input,
        MatchFunc match,
        out int endPosition,
        out int totalComponentCount
    )
    {
        endPosition = 0;
        totalComponentCount = 0;
        if (count > c.MaxContextLength)
        {
            return false;
        }

        ShapingBuffer buffer = c.Buffer;
        SkippingIterator iterator = c.IterInput;
        iterator.Reset(buffer.Idx);
        iterator.SetMatchFunc(match);
        iterator.SetGlyphData(input);

        // Ligatures cannot form across glyphs attached to different components of earlier ligatures, unless a ligature
        // ligates with its own marks, or two marks of different components of an ignored ligature ligate.
        int firstLigId = LigatureProps.GetLigId(buffer.Cur());
        int firstLigComp = LigatureProps.GetLigComp(buffer.Cur());
        const int notChecked = 0;
        const int mayNotSkip = 1;
        const int maySkip = 2;
        int ligBase = notChecked;

        for (int i = 1; i < count; i++)
        {
            if (!iterator.Next(out int unsafeTo))
            {
                endPosition = unsafeTo;
                return false;
            }

            c.MatchPositions[i] = iterator.Idx;
            ref GlyphInfo info = ref buffer.Info[iterator.Idx];
            int thisLigId = LigatureProps.GetLigId(info);
            int thisLigComp = LigatureProps.GetLigComp(info);
            if (firstLigId != 0 && firstLigComp != 0)
            {
                // A first component attached to an earlier ligature's component asks the same of every other one, unless
                // that ligature is itself skipped.
                if (firstLigId != thisLigId || firstLigComp != thisLigComp)
                {
                    if (ligBase == notChecked)
                    {
                        bool found = false;
                        GlyphInfo[] output = buffer.OutInfo;
                        int j = buffer.OutLen;
                        while (j > 0 && LigatureProps.GetLigId(output[j - 1]) == firstLigId)
                        {
                            if (LigatureProps.GetLigComp(output[j - 1]) == 0)
                            {
                                j--;
                                found = true;
                                break;
                            }

                            j--;
                        }

                        ligBase = found && iterator.MaySkip(output[j]) == MaySkip.Yes ? maySkip : mayNotSkip;
                    }

                    if (ligBase == mayNotSkip)
                    {
                        return false;
                    }
                }
            }
            else if (thisLigId != 0 && thisLigComp != 0 && thisLigId != firstLigId)
            {
                // A first component attached to no ligature allows no other component attached to one but itself.
                return false;
            }

            totalComponentCount += LigatureProps.GetLigNumComps(info);
        }

        endPosition = iterator.Idx + 1;
        totalComponentCount += LigatureProps.GetLigNumComps(buffer.Cur());
        c.MatchPositions[0] = buffer.Idx;
        return true;
    }

    // ligate_input: replaces the matched glyphs with the ligature and renumbers the marks between and after them.
    public static void LigateInput(ApplyContext c, int count, int matchEnd, int ligatureGlyph, int totalComponentCount)
    {
        ShapingBuffer buffer = c.Buffer;
        buffer.MergeClusters(buffer.Idx, matchEnd);

        // A base ligating with marks stays a base, so later marks can still attach to it; a ligature of marks only is a
        // mark ligature and keeps its old ligature id, so it can attach to a base ligature in GPOS.
        bool isBaseLigature = UnicodeProps.IsBaseGlyph(buffer.Info[c.MatchPositions[0]]);
        bool isMarkLigature = UnicodeProps.IsMarkGlyph(buffer.Info[c.MatchPositions[0]]);
        for (int i = 1; i < count; i++)
        {
            if (!UnicodeProps.IsMarkGlyph(buffer.Info[c.MatchPositions[i]]))
            {
                isBaseLigature = false;
                isMarkLigature = false;
                break;
            }
        }

        bool isLigature = !isBaseLigature && !isMarkLigature;
        int klass = isLigature ? GlyphProps.Ligature : 0;
        int ligId = isLigature ? LigatureProps.AllocateLigId(buffer) : 0;
        int lastLigId = LigatureProps.GetLigId(buffer.Cur());
        int lastNumComponents = LigatureProps.GetLigNumComps(buffer.Cur());
        int componentsSoFar = lastNumComponents;

        if (isLigature)
        {
            LigatureProps.SetForLigature(ref buffer.Cur(), ligId, totalComponentCount);
            if (UnicodeProps.GetGeneralCategory(buffer.Cur()) == GeneralCategory.Mn)
            {
                UnicodeProps.SetGeneralCategory(ref buffer.Cur(), GeneralCategory.Lo);
            }
        }

        c.ReplaceGlyphWithLigature(ligatureGlyph, klass);

        for (int i = 1; i < count; i++)
        {
            while (buffer.Idx < c.MatchPositions[i])
            {
                if (isLigature)
                {
                    int thisComp = LigatureProps.GetLigComp(buffer.Cur());
                    if (thisComp == 0)
                    {
                        thisComp = lastNumComponents;
                    }

                    int newLigComp = componentsSoFar - lastNumComponents + Math.Min(thisComp, lastNumComponents);
                    LigatureProps.SetForMark(ref buffer.Cur(), ligId, newLigComp);
                }

                buffer.NextGlyph();
            }

            lastLigId = LigatureProps.GetLigId(buffer.Cur());
            lastNumComponents = LigatureProps.GetLigNumComps(buffer.Cur());
            componentsSoFar += lastNumComponents;

            // Skip the base glyph.
            buffer.Idx++;
        }

        if (!isMarkLigature && lastLigId != 0)
        {
            // Re-adjust the components of the marks that follow.
            for (int i = buffer.Idx; i < buffer.Len; i++)
            {
                if (lastLigId != LigatureProps.GetLigId(buffer.Info[i]))
                {
                    break;
                }

                int thisComp = LigatureProps.GetLigComp(buffer.Info[i]);
                if (thisComp == 0)
                {
                    break;
                }

                int newLigComp = componentsSoFar - lastNumComponents + Math.Min(thisComp, lastNumComponents);
                LigatureProps.SetForMark(ref buffer.Info[i], ligId, newLigComp);
            }
        }
    }

    public static bool MatchBacktrack(ApplyContext c, int count, int backtrack, MatchFunc match, out int matchStart)
    {
        SkippingIterator iterator = c.IterContext;
        iterator.Reset(c.Buffer.BacktrackLen);
        iterator.SetMatchFunc(match);
        iterator.SetGlyphData(backtrack);
        for (int i = 0; i < count; i++)
        {
            if (!iterator.Prev(out int unsafeFrom))
            {
                matchStart = unsafeFrom;
                return false;
            }
        }

        matchStart = iterator.Idx;
        return true;
    }

    public static bool MatchLookahead(ApplyContext c, int count, int lookahead, MatchFunc match, int startIndex, out int endIndex)
    {
        SkippingIterator iterator = c.IterContext;
        iterator.Reset(startIndex - 1);
        iterator.SetMatchFunc(match);
        iterator.SetGlyphData(lookahead);
        for (int i = 0; i < count; i++)
        {
            if (!iterator.Next(out int unsafeTo))
            {
                endIndex = unsafeTo;
                return false;
            }
        }

        endIndex = iterator.Idx + 1;
        return true;
    }

    // apply_lookup: applies each LookupRecord at its matched glyph, keeping the match positions in step with what the
    // nested lookups add or remove.
    public static void ApplyLookup(ApplyContext c, int count, int lookupCount, int lookupRecord, int matchEnd)
    {
        ShapingBuffer buffer = c.Buffer;
        int[] positions = c.MatchPositions;

        // Every position is a distance from the start of the output buffer.
        int backtrackLength = buffer.BacktrackLen;
        int end = backtrackLength + matchEnd - buffer.Idx;
        int shift = backtrackLength - buffer.Idx;
        for (int j = 0; j < count; j++)
        {
            positions[j] += shift;
        }

        for (int i = 0; i < lookupCount; i++)
        {
            int record = lookupRecord + (4 * i);
            int idx = c.Table.UInt16(record);
            if (idx >= count)
            {
                continue;
            }

            int originalLength = buffer.BacktrackLen + buffer.LookaheadLen;

            // Earlier nested lookups may have deleted many entries.
            if (positions[idx] >= originalLength)
            {
                continue;
            }

            buffer.MoveTo(positions[idx]);

            // HarfBuzz stops applying nested lookups here and goes on; a cap reached fails the call (shaping plan D11).
            if (buffer.MaxOperations <= 0)
            {
                throw new ImageLimitExceededException(
                    "Shaping took more operations than ShapingLimits.MaxOperationFactor allows."
                );
            }

            if (!c.Recurse(c.Table.UInt16(record + 2)))
            {
                continue;
            }

            int newLength = buffer.BacktrackLen + buffer.LookaheadLen;
            int delta = newLength - originalLength;
            if (delta == 0)
            {
                continue;
            }

            // A longer buffer is taken as glyphs added right after the current position, a shorter one as match positions
            // after it removed (HarfBuzz's own simplification, kept).
            end += delta;
            if (end < positions[idx])
            {
                // Never rewind the end before the current position.
                delta += positions[idx] - end;
                end = positions[idx];
            }

            int next = idx + 1;
            if (delta > 0)
            {
                if (delta + count > c.MaxContextLength)
                {
                    break;
                }
            }
            else
            {
                delta = Math.Max(delta, next - count);
                next -= delta;
            }

            // Shift.
            Array.Copy(positions, next, positions, next + delta, count - next);
            next += delta;
            count += delta;

            // Fill in the new entries, and fix up the rest.
            for (int j = idx + 1; j < next; j++)
            {
                positions[j] = positions[j - 1] + 1;
            }

            for (; next < count; next++)
            {
                positions[next] += delta;
            }
        }

        buffer.MoveTo(end);
    }

    // context_apply_lookup.
    private static bool ContextApplyLookup(
        ApplyContext c,
        int inputCount,
        int input,
        int lookupCount,
        int lookupRecord,
        MatchFunc match
    )
    {
        if (inputCount > c.MaxContextLength)
        {
            return false;
        }

        if (MatchInput(c, inputCount, input, match, out int matchEnd, out _))
        {
            c.Buffer.UnsafeToBreak(c.Buffer.Idx, matchEnd);
            ApplyLookup(c, inputCount, lookupCount, lookupRecord, matchEnd);
            return true;
        }

        c.Buffer.UnsafeToConcat(c.Buffer.Idx, matchEnd);
        return false;
    }

    // chain_context_apply_lookup.
    private static bool ChainContextApplyLookup(ApplyContext c, in ChainRule rule, in ChainMatch match)
    {
        if (rule.InputCount > c.MaxContextLength)
        {
            return false;
        }

        ShapingBuffer buffer = c.Buffer;
        int startIndex = buffer.OutLen;
        int endIndex = buffer.Idx;
        bool matched = MatchInput(c, rule.InputCount, rule.Input, match.Input, out int matchEnd, out _);
        if (matched)
        {
            endIndex = matchEnd;
            matched = MatchLookahead(c, rule.LookaheadCount, rule.Lookahead, match.Lookahead, matchEnd, out endIndex);
        }

        if (!matched)
        {
            buffer.UnsafeToConcat(buffer.Idx, endIndex);
            return false;
        }

        if (!MatchBacktrack(c, rule.BacktrackCount, rule.Backtrack, match.Backtrack, out startIndex))
        {
            buffer.UnsafeToConcatFromOutbuffer(startIndex, endIndex);
            return false;
        }

        buffer.UnsafeToBreakFromOutbuffer(startIndex, endIndex);
        ApplyLookup(c, rule.InputCount, rule.LookupCount, rule.LookupRecord, matchEnd);
        return true;
    }

    // Context::dispatch for apply: formats 1 to 3.
    public static bool ApplyContext(ApplyContext c, int subtable)
    {
        TableReader table = c.Table;
        int glyph = c.Buffer.Cur().Codepoint;
        switch (table.UInt16(subtable))
        {
            case 1:
            {
                int index = new Coverage(table, OffsetFrom(table, subtable, subtable + 2)).GetIndex(glyph);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }

                return ApplyRuleSet(c, OffsetArrayItem(table, subtable, subtable + 4, index), MatchFunc.Glyph);
            }
            case 2:
            {
                int index = new Coverage(table, OffsetFrom(table, subtable, subtable + 2)).GetIndex(glyph);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }

                var classDef = new ClassDefinition(table, OffsetFrom(table, subtable, subtable + 4));
                int klass = classDef.GetClass(glyph);
                return ApplyRuleSet(
                    c,
                    OffsetArrayItem(table, subtable, subtable + 6, klass),
                    new MatchFunc(MatchKind.Class, classDef)
                );
            }
            case 3:
            {
                int glyphCount = table.UInt16(subtable + 2);
                int index = new Coverage(table, OffsetFrom(table, subtable, subtable + 6)).GetIndex(glyph);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }

                return ContextApplyLookup(
                    c,
                    glyphCount,
                    subtable + 8,
                    table.UInt16(subtable + 4),
                    subtable + 6 + (2 * glyphCount),
                    new MatchFunc(MatchKind.Coverage, default, subtable)
                );
            }
            default:
                return false;
        }
    }

    // Context::dispatch for hb_would_apply_context_t. Formats 2 and 3 do not check the first glyph's coverage: the
    // lookup's digest stands in for it.
    public static bool WouldApplyContext(TableReader table, int subtable, ReadOnlySpan<int> glyphs, ShapingBuffer budget)
    {
        switch (table.UInt16(subtable))
        {
            case 1:
            {
                int index = new Coverage(table, OffsetFrom(table, subtable, subtable + 2)).GetIndex(glyphs[0]);
                return WouldApplyRuleSet(
                    table,
                    OffsetArrayItem(table, subtable, subtable + 4, index),
                    glyphs,
                    MatchFunc.Glyph,
                    budget
                );
            }
            case 2:
            {
                var classDef = new ClassDefinition(table, OffsetFrom(table, subtable, subtable + 4));
                int ruleSet = OffsetArrayItem(table, subtable, subtable + 6, classDef.GetClass(glyphs[0]));
                return WouldApplyRuleSet(table, ruleSet, glyphs, new MatchFunc(MatchKind.Class, classDef), budget);
            }
            case 3:
                return WouldMatchInput(
                    table,
                    glyphs,
                    table.UInt16(subtable + 2),
                    subtable + 8,
                    new MatchFunc(MatchKind.Coverage, default, subtable)
                );
            default:
                return false;
        }
    }

    // ChainContext::dispatch for hb_would_apply_context_t, as WouldApplyContext.
    public static bool WouldApplyChainContext(
        TableReader table,
        int subtable,
        ReadOnlySpan<int> glyphs,
        bool zeroContext,
        ShapingBuffer budget
    )
    {
        switch (table.UInt16(subtable))
        {
            case 1:
            {
                int index = new Coverage(table, OffsetFrom(table, subtable, subtable + 2)).GetIndex(glyphs[0]);
                return WouldApplyChainRuleSet(
                    table,
                    OffsetArrayItem(table, subtable, subtable + 4, index),
                    glyphs,
                    zeroContext,
                    MatchFunc.Glyph,
                    budget
                );
            }
            case 2:
            {
                var input = new ClassDefinition(table, OffsetFrom(table, subtable, subtable + 6));
                int ruleSet = OffsetArrayItem(table, subtable, subtable + 10, input.GetClass(glyphs[0]));
                return WouldApplyChainRuleSet(table, ruleSet, glyphs, zeroContext, new MatchFunc(MatchKind.Class, input), budget);
            }
            case 3:
            {
                int backtrackCount = table.UInt16(subtable + 2);
                int inputArray = subtable + 4 + (2 * backtrackCount);
                int inputCount = table.UInt16(inputArray);
                int lookaheadCount = table.UInt16(inputArray + 2 + (2 * inputCount));
                return (!zeroContext || (backtrackCount == 0 && lookaheadCount == 0))
                    && WouldMatchInput(
                        table,
                        glyphs,
                        inputCount,
                        inputArray + 4,
                        new MatchFunc(MatchKind.Coverage, default, subtable)
                    );
            }
            default:
                return false;
        }
    }

    private static bool WouldApplyRuleSet(
        TableReader table,
        int ruleSet,
        ReadOnlySpan<int> glyphs,
        MatchFunc match,
        ShapingBuffer budget
    )
    {
        int numRules = ruleSet == 0 ? 0 : table.UInt16(ruleSet);
        budget.ConsumeOperations(numRules);
        for (int i = 0; i < numRules; i++)
        {
            int rule = OffsetFrom(table, ruleSet, ruleSet + 2 + (2 * i));
            if (WouldMatchInput(table, glyphs, rule == 0 ? 0 : table.UInt16(rule), rule + 4, match))
            {
                return true;
            }
        }

        return false;
    }

    private static bool WouldApplyChainRuleSet(
        TableReader table,
        int ruleSet,
        ReadOnlySpan<int> glyphs,
        bool zeroContext,
        MatchFunc match,
        ShapingBuffer budget
    )
    {
        int numRules = ruleSet == 0 ? 0 : table.UInt16(ruleSet);
        budget.ConsumeOperations(numRules);
        for (int i = 0; i < numRules; i++)
        {
            ChainRule rule = ReadChainRule(table, OffsetFrom(table, ruleSet, ruleSet + 2 + (2 * i)));
            if (
                (!zeroContext || (rule.BacktrackCount == 0 && rule.LookaheadCount == 0))
                && WouldMatchInput(table, glyphs, rule.InputCount, rule.Input, match)
            )
            {
                return true;
            }
        }

        return false;
    }

    // would_match_input: count glyphs, the first not matched, the rest against the input array from its second value.
    private static bool WouldMatchInput(TableReader table, ReadOnlySpan<int> glyphs, int count, int input, MatchFunc match)
    {
        if (count != glyphs.Length)
        {
            return false;
        }

        for (int i = 1; i < count; i++)
        {
            if (!match.Matches(table, new GlyphInfo { Codepoint = glyphs[i] }, table.UInt16(input + (2 * (i - 1)))))
            {
                return false;
            }
        }

        return true;
    }

    // RuleSet::apply, with its fast path for more than four rules.
    private static bool ApplyRuleSet(ApplyContext c, int ruleSet, MatchFunc match)
    {
        TableReader table = c.Table;
        int numRules = ruleSet == 0 ? 0 : table.UInt16(ruleSet);
        c.Buffer.ConsumeOperations(numRules);
        if (numRules <= 4)
        {
            return ApplyRules(c, ruleSet, numRules, match, onlyShort: false);
        }

        // Match the first and second components here instead of in the matching code (as LigatureSet::apply does).
        SkippingIterator iterator = c.IterInput;
        iterator.Reset(c.Buffer.Idx);
        iterator.SetMatchFunc(new MatchFunc(MatchKind.Always));
        iterator.SetGlyphData(-1);
        int unsafeTo = -1;
        int unsafeTo1 = 0;
        int unsafeTo2 = 0;
        int first = -1;
        int second = -1;
        if (iterator.Next())
        {
            first = iterator.Idx;
            unsafeTo = iterator.Idx + 1;
            if (iterator.MaySkip(c.Buffer.Info[iterator.Idx]) != MaySkip.No)
            {
                // A skippable next glyph, such as a default ignorable, rules the fast path out.
                return ApplyRules(c, ruleSet, numRules, match, onlyShort: false);
            }
        }
        else
        {
            // No next glyph: only rules with no further input can apply.
            return ApplyRules(c, ruleSet, numRules, match, onlyShort: true);
        }

        if (iterator.Next() && iterator.MaySkip(c.Buffer.Info[iterator.Idx]) == MaySkip.No)
        {
            second = iterator.Idx;
            unsafeTo2 = iterator.Idx + 1;
        }

        for (int i = 0; i < numRules; i++)
        {
            int rule = OffsetFrom(table, ruleSet, ruleSet + 2 + (2 * i));
            int inputCount = rule == 0 ? 0 : table.UInt16(rule);
            if (inputCount <= 1 || match.Matches(table, c.Buffer.Info[first], table.UInt16(rule + 4)))
            {
                if (second < 0 || inputCount <= 2 || match.Matches(table, c.Buffer.Info[second], table.UInt16(rule + 6)))
                {
                    if (ApplyRule(c, rule, match))
                    {
                        if (unsafeTo != -1)
                        {
                            c.Buffer.UnsafeToConcat(c.Buffer.Idx, unsafeTo);
                        }

                        return true;
                    }
                }
                else
                {
                    unsafeTo = unsafeTo2;
                }
            }
            else if (unsafeTo == -1)
            {
                unsafeTo = unsafeTo1;
            }
        }

        if (unsafeTo != -1)
        {
            c.Buffer.UnsafeToConcat(c.Buffer.Idx, unsafeTo);
        }

        return false;
    }

    private static bool ApplyRules(ApplyContext c, int ruleSet, int numRules, MatchFunc match, bool onlyShort)
    {
        for (int i = 0; i < numRules; i++)
        {
            int rule = OffsetFrom(c.Table, ruleSet, ruleSet + 2 + (2 * i));
            if (onlyShort && rule != 0 && c.Table.UInt16(rule) > 1)
            {
                continue;
            }

            if (ApplyRule(c, rule, match))
            {
                return true;
            }
        }

        return false;
    }

    // Rule::apply; a Null rule (offset 0) has no input and no lookups, so it matches the current glyph alone.
    private static bool ApplyRule(ApplyContext c, int rule, MatchFunc match)
    {
        int inputCount = rule == 0 ? 0 : c.Table.UInt16(rule);
        int lookupCount = rule == 0 ? 0 : c.Table.UInt16(rule + 2);
        int lookupRecord = rule + 4 + (2 * (inputCount == 0 ? 0 : inputCount - 1));
        return ContextApplyLookup(c, inputCount, rule + 4, lookupCount, lookupRecord, match);
    }

    // ChainContext::dispatch for apply: formats 1 to 3.
    public static bool ApplyChainContext(ApplyContext c, int subtable)
    {
        TableReader table = c.Table;
        int glyph = c.Buffer.Cur().Codepoint;
        switch (table.UInt16(subtable))
        {
            case 1:
            {
                int index = new Coverage(table, OffsetFrom(table, subtable, subtable + 2)).GetIndex(glyph);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }

                var match = new ChainMatch(MatchFunc.Glyph, MatchFunc.Glyph, MatchFunc.Glyph);
                return ApplyChainRuleSet(c, OffsetArrayItem(table, subtable, subtable + 4, index), match);
            }
            case 2:
            {
                int index = new Coverage(table, OffsetFrom(table, subtable, subtable + 2)).GetIndex(glyph);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }

                var backtrack = new ClassDefinition(table, OffsetFrom(table, subtable, subtable + 4));
                var input = new ClassDefinition(table, OffsetFrom(table, subtable, subtable + 6));
                var lookahead = new ClassDefinition(table, OffsetFrom(table, subtable, subtable + 8));
                var match = new ChainMatch(
                    new MatchFunc(MatchKind.Class, backtrack),
                    new MatchFunc(MatchKind.Class, input),
                    new MatchFunc(MatchKind.Class, lookahead)
                );
                int klass = input.GetClass(glyph);
                return ApplyChainRuleSet(c, OffsetArrayItem(table, subtable, subtable + 10, klass), match);
            }
            case 3:
            {
                int backtrackCount = table.UInt16(subtable + 2);
                int inputArray = subtable + 4 + (2 * backtrackCount);
                int inputCount = table.UInt16(inputArray);
                int firstCoverage = inputCount == 0 ? 0 : OffsetFrom(table, subtable, inputArray + 2);
                if (new Coverage(table, firstCoverage).GetIndex(glyph) == Coverage.NotCovered)
                {
                    return false;
                }

                int lookaheadArray = inputArray + 2 + (2 * inputCount);
                int lookaheadCount = table.UInt16(lookaheadArray);
                int lookupArray = lookaheadArray + 2 + (2 * lookaheadCount);
                var coverage = new MatchFunc(MatchKind.Coverage, default, subtable);
                var rule = new ChainRule(
                    backtrackCount,
                    subtable + 4,
                    inputCount,
                    inputArray + 4,
                    lookaheadCount,
                    lookaheadArray + 2,
                    table.UInt16(lookupArray),
                    lookupArray + 2
                );
                return ChainContextApplyLookup(c, rule, new ChainMatch(coverage, coverage, coverage));
            }
            default:
                return false;
        }
    }

    // ChainRuleSet::apply, with its fast path for more than four rules and automatic joiners.
    private static bool ApplyChainRuleSet(ApplyContext c, int ruleSet, in ChainMatch match)
    {
        TableReader table = c.Table;
        int numRules = ruleSet == 0 ? 0 : table.UInt16(ruleSet);
        c.Buffer.ConsumeOperations(numRules);

        // With manual joiners (the Indic shapers) the fast path cannot tell input from lookahead matching.
        if (numRules <= 4 || !c.AutoZwnj || !c.AutoZwj)
        {
            return ApplyChainRules(c, ruleSet, numRules, match, onlyShort: false);
        }

        SkippingIterator iterator = c.IterInput;
        iterator.Reset(c.Buffer.Idx);
        iterator.SetMatchFunc(new MatchFunc(MatchKind.Always));
        iterator.SetGlyphData(-1);
        int unsafeTo = -1;
        int unsafeTo1 = 0;
        int unsafeTo2 = 0;
        int first;
        int second = -1;
        if (iterator.Next())
        {
            first = iterator.Idx;
            unsafeTo1 = iterator.Idx + 1;
            if (iterator.MaySkip(c.Buffer.Info[iterator.Idx]) != MaySkip.No)
            {
                return ApplyChainRules(c, ruleSet, numRules, match, onlyShort: false);
            }
        }
        else
        {
            // No next glyph: only rules with no further input and no lookahead can apply.
            return ApplyChainRules(c, ruleSet, numRules, match, onlyShort: true);
        }

        if (iterator.Next() && iterator.MaySkip(c.Buffer.Info[iterator.Idx]) == MaySkip.No)
        {
            second = iterator.Idx;
            unsafeTo2 = iterator.Idx + 1;
        }

        for (int i = 0; i < numRules; i++)
        {
            ChainRule r = ReadChainRule(table, OffsetFrom(table, ruleSet, ruleSet + 2 + (2 * i)));
            int lenP1 = Math.Max(r.InputCount, 1);
            bool firstMatches =
                lenP1 > 1
                    ? match.Input.Matches(table, c.Buffer.Info[first], table.UInt16(r.Input))
                    : r.LookaheadCount == 0 || match.Lookahead.Matches(table, c.Buffer.Info[first], table.UInt16(r.Lookahead));
            if (firstMatches)
            {
                bool secondMatches =
                    second < 0
                    || (
                        lenP1 > 2
                            ? match.Input.Matches(table, c.Buffer.Info[second], table.UInt16(r.Input + 2))
                            : r.LookaheadCount <= 2 - lenP1
                                || match.Lookahead.Matches(
                                    table,
                                    c.Buffer.Info[second],
                                    table.UInt16(r.Lookahead + (2 * (2 - lenP1)))
                                )
                    );
                if (secondMatches)
                {
                    if (ChainContextApplyLookup(c, r, match))
                    {
                        if (unsafeTo != -1)
                        {
                            c.Buffer.UnsafeToConcat(c.Buffer.Idx, unsafeTo);
                        }

                        return true;
                    }
                }
                else
                {
                    unsafeTo = unsafeTo2;
                }
            }
            else if (unsafeTo == -1)
            {
                unsafeTo = unsafeTo1;
            }
        }

        if (unsafeTo != -1)
        {
            c.Buffer.UnsafeToConcat(c.Buffer.Idx, unsafeTo);
        }

        return false;
    }

    private static bool ApplyChainRules(ApplyContext c, int ruleSet, int numRules, in ChainMatch match, bool onlyShort)
    {
        for (int i = 0; i < numRules; i++)
        {
            ChainRule rule = ReadChainRule(c.Table, OffsetFrom(c.Table, ruleSet, ruleSet + 2 + (2 * i)));
            if (onlyShort && (rule.InputCount > 1 || rule.LookaheadCount != 0))
            {
                continue;
            }

            if (ChainContextApplyLookup(c, rule, match))
            {
                return true;
            }
        }

        return false;
    }

    // ChainRule: backtrack, input (a headless array), lookahead and lookup records, one after another; a Null rule has
    // none of them.
    private static ChainRule ReadChainRule(TableReader table, int rule)
    {
        if (rule == 0)
        {
            return default;
        }

        int backtrackCount = table.UInt16(rule);
        int input = rule + 2 + (2 * backtrackCount);
        int inputCount = table.UInt16(input);
        int lookahead = input + 2 + (2 * Math.Max(inputCount - 1, 0));
        int lookaheadCount = table.UInt16(lookahead);
        int lookup = lookahead + 2 + (2 * lookaheadCount);
        return new ChainRule(
            backtrackCount,
            rule + 2,
            inputCount,
            input + 2,
            lookaheadCount,
            lookahead + 2,
            table.UInt16(lookup),
            lookup + 2
        );
    }

    // this+offset: 0 (Null) for a Null offset.
    public static int OffsetFrom(TableReader table, int @base, int field)
    {
        int offset = table.UInt16(field);
        return offset == 0 ? 0 : @base + offset;
    }

    // this+array[index] for an Array16OfOffset16To: Null past the array or for a Null offset.
    public static int OffsetArrayItem(TableReader table, int @base, int array, int index)
    {
        if ((uint)index >= table.UInt16(array))
        {
            return 0;
        }

        return OffsetFrom(table, @base, array + 2 + (2 * index));
    }

    // Context::sanitize and ChainContext::sanitize.
    public static bool SanitizeContext(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 2))
        {
            return false;
        }

        switch (s.UInt16(position))
        {
            case 1:
                return s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.Offset16Array(position + 4, position, static (s, set) => s.Offset16Array(set, set, SanitizeRule));
            case 2:
                return s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.Offset16(position + 4, position, ClassDefinition.Sanitize)
                    && s.Offset16Array(position + 6, position, static (s, set) => s.Offset16Array(set, set, SanitizeRule));
            case 3:
            {
                if (!s.CheckStruct(position, 6))
                {
                    return false;
                }

                int count = s.UInt16(position + 2);
                if (count == 0 || !s.CheckArray(position + 6, count, 2))
                {
                    return false;
                }

                for (int i = 0; i < count; i++)
                {
                    if (!s.Offset16(position + 6 + (2 * i), position, Coverage.Sanitize))
                    {
                        return false;
                    }
                }

                return s.CheckArray(position + 6 + (2 * count), s.UInt16(position + 4), 4);
            }
            default:
                return true;
        }
    }

    public static bool SanitizeChainContext(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 2))
        {
            return false;
        }

        switch (s.UInt16(position))
        {
            case 1:
                return s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.Offset16Array(position + 4, position, static (s, set) => s.Offset16Array(set, set, SanitizeChainRule));
            case 2:
                return s.Offset16(position + 2, position, Coverage.Sanitize)
                    && s.Offset16(position + 4, position, ClassDefinition.Sanitize)
                    && s.Offset16(position + 6, position, ClassDefinition.Sanitize)
                    && s.Offset16(position + 8, position, ClassDefinition.Sanitize)
                    && s.Offset16Array(position + 10, position, static (s, set) => s.Offset16Array(set, set, SanitizeChainRule));
            case 3:
            {
                int backtrack = position + 2;
                if (!s.Offset16Array(backtrack, position, Coverage.Sanitize))
                {
                    return false;
                }

                int input = backtrack + 2 + (2 * s.UInt16(backtrack));
                if (!s.Offset16Array(input, position, Coverage.Sanitize) || s.UInt16(input) == 0)
                {
                    return false;
                }

                int lookahead = input + 2 + (2 * s.UInt16(input));
                if (!s.Offset16Array(lookahead, position, Coverage.Sanitize))
                {
                    return false;
                }

                return s.CheckArray16(lookahead + 2 + (2 * s.UInt16(lookahead)), 4);
            }
            default:
                return true;
        }
    }

    private static bool SanitizeRule(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 4))
        {
            return false;
        }

        int inputCount = s.UInt16(position);
        long length = (2L * (inputCount == 0 ? 0 : inputCount - 1)) + (4L * s.UInt16(position + 2));
        return s.CheckRange(position + 4, length);
    }

    // ChainRule::sanitize: only the counts and the lookup records are checked; each count's check bounds the array before.
    private static bool SanitizeChainRule(Sanitizer s, int position)
    {
        if (!s.CheckStruct(position, 2))
        {
            return false;
        }

        int input = position + 2 + (2 * s.UInt16(position));
        if (!s.CheckStruct(input, 2))
        {
            return false;
        }

        int lookahead = input + 2 + (2 * Math.Max(s.UInt16(input) - 1, 0));
        if (!s.CheckStruct(lookahead, 2))
        {
            return false;
        }

        return s.CheckArray16(lookahead + 2 + (2 * s.UInt16(lookahead)), 4);
    }

    private readonly record struct ChainMatch(MatchFunc Backtrack, MatchFunc Input, MatchFunc Lookahead);

    // A chained rule's arrays: the input array starts with its second glyph, as HarfBuzz passes it.
    private readonly record struct ChainRule(
        int BacktrackCount,
        int Backtrack,
        int InputCount,
        int Input,
        int LookaheadCount,
        int Lookahead,
        int LookupCount,
        int LookupRecord
    );
}
