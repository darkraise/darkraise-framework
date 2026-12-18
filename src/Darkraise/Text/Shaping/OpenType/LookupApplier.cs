// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-layout.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.OpenType;

// hb_ot_map_t::apply for GSUB and GPOS: each stage's lookups over the whole buffer, then the stage's pause. HarfBuzz's
// buffer and lookup digests only skip lookups that could not apply, and are not ported.
internal static class LookupApplier
{
    // hb_ot_map_t::substitute.
    public static void Substitute(ShapePlan plan, ShapingFont font, ShapingBuffer buffer) =>
        Apply(plan, font, buffer, 0, font.Gsub, SubstitutionLookups.Recurse);

    // hb_ot_map_t::position.
    public static void Position(ShapePlan plan, ShapingFont font, ShapingBuffer buffer) =>
        Apply(plan, font, buffer, 1, font.Gpos, PositioningLookups.Recurse);

    // hb_ot_layout_substitute_lookup over a synthesized table, as the Arabic fallback runs its lookups: lookup i under
    // masks[i], with a fresh context's defaults.
    public static void SubstituteSynthesized(ShapingFont font, ShapingBuffer buffer, LayoutTable table, ReadOnlySpan<uint> masks)
    {
        var c = new ApplyContext(0, font, buffer, table, SubstitutionLookups.Recurse);
        for (int i = 0; i < masks.Length; i++)
        {
            buffer.CancellationToken.ThrowIfCancellationRequested();
            c.SetLookupMask(masks[i]);
            ApplyString(c, table.LookupOffset(i));
        }
    }

    // hb_ot_layout_lookup_would_substitute: whether a GSUB lookup would substitute the glyphs as its whole input.
    public static bool WouldSubstitute(
        ShapingFont font,
        int lookupIndex,
        ReadOnlySpan<int> glyphs,
        bool zeroContext,
        ShapingBuffer budget
    )
    {
        LayoutTable gsub = font.Gsub;
        if ((uint)lookupIndex >= (uint)gsub.LookupCount || glyphs.IsEmpty)
        {
            return false;
        }

        if (!gsub.GetLookupDigest(lookupIndex, SubstitutionLookups.CollectCoverage, budget).MayHave((uint)glyphs[0]))
        {
            return false;
        }

        TableReader table = gsub.Reader;
        int lookup = gsub.LookupOffset(lookupIndex);
        int type = gsub.GetLookupType(lookup);
        for (int i = 0; i < gsub.GetSubtableCount(lookup); i++)
        {
            if (SubstitutionLookups.WouldApply(table, type, gsub.GetSubtableOffset(lookup, i), glyphs, zeroContext, budget))
            {
                return true;
            }
        }

        return false;
    }

    private static void Apply(
        ShapePlan plan,
        ShapingFont font,
        ShapingBuffer buffer,
        int tableIndex,
        LayoutTable layout,
        RecurseFunc recurse
    )
    {
        var c = new ApplyContext(tableIndex, font, buffer, layout, recurse);
        List<FeatureMap.LookupMap> lookups = plan.Map.Lookups[tableIndex];
        int i = 0;
        foreach (FeatureMap.StageMap stage in plan.Map.Stages[tableIndex])
        {
            for (; i < stage.LastLookup; i++)
            {
                FeatureMap.LookupMap lookup = lookups[i];
                if ((uint)lookup.Index >= (uint)layout.LookupCount)
                {
                    continue;
                }

                buffer.CancellationToken.ThrowIfCancellationRequested();
                c.LookupIndex = lookup.Index;
                c.SetLookupMask(lookup.Mask);
                c.AutoZwj = lookup.AutoZwj;
                c.AutoZwnj = lookup.AutoZwnj;
                c.Random = lookup.Random;
                c.PerSyllable = lookup.PerSyllable;
                ApplyString(c, layout.LookupOffset(lookup.Index));
            }

            stage.Pause?.Invoke(plan, font, buffer);
        }
    }

    // apply_string: a forward GSUB lookup writes to the out-buffer, a GPOS one works in place; a reverse one rewrites in
    // place from the end.
    private static bool ApplyString(ApplyContext c, int lookup)
    {
        ShapingBuffer buffer = c.Buffer;
        if (buffer.Len == 0 || c.LookupMask == 0)
        {
            return false;
        }

        // The walk over the buffer, which HarfBuzz skips by the lookup's digest when no glyph can match.
        buffer.ConsumeOperations(buffer.Len);
        c.SetLookupProps(c.Layout.GetLookupProps(lookup));
        if (c.TableIndex == 1)
        {
            buffer.Idx = 0;
            return ApplyForward(c, lookup);
        }

        if (!SubstitutionLookups.IsReverse(c.Layout, lookup))
        {
            buffer.ClearOutput();
            buffer.Idx = 0;
            bool applied = ApplyForward(c, lookup);
            buffer.Sync();
            return applied;
        }

        buffer.Idx = buffer.Len - 1;
        return ApplyBackward(c, lookup);
    }

    private static bool ApplyForward(ApplyContext c, int lookup)
    {
        bool applied = false;
        ShapingBuffer buffer = c.Buffer;
        int steps = 0;
        while (buffer.Idx < buffer.Len)
        {
            if ((++steps & 1023) == 0)
            {
                buffer.CancellationToken.ThrowIfCancellationRequested();
            }

            ref GlyphInfo cur = ref buffer.Cur();
            if ((cur.Mask & c.LookupMask) != 0 && c.CheckGlyphProperty(cur, c.LookupProps) && ApplyLookup(c, lookup))
            {
                applied = true;
            }
            else
            {
                buffer.NextGlyph();
            }
        }

        return applied;
    }

    private static bool ApplyLookup(ApplyContext c, int lookup) =>
        c.TableIndex == 0 ? SubstitutionLookups.ApplyLookup(c, lookup) : PositioningLookups.ApplyLookup(c, lookup);

    private static bool ApplyBackward(ApplyContext c, int lookup)
    {
        bool applied = false;
        ShapingBuffer buffer = c.Buffer;
        int steps = 0;
        do
        {
            if ((++steps & 1023) == 0)
            {
                buffer.CancellationToken.ThrowIfCancellationRequested();
            }

            ref GlyphInfo cur = ref buffer.Cur();
            if ((cur.Mask & c.LookupMask) != 0 && c.CheckGlyphProperty(cur, c.LookupProps))
            {
                applied |= SubstitutionLookups.ApplyLookup(c, lookup);
            }

            // The reverse lookup does not advance the cursor.
            buffer.Idx--;
        } while (buffer.Idx >= 0);

        return applied;
    }
}
