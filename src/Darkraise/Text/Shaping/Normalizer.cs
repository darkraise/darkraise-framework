// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shape-normalize.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Shaping.Shapers;

namespace Darkraise.Text.Shaping;

// HarfBuzz's font-aware normalization: decompose what the font lacks, reorder marks by modified combining class, and
// recompose what the font has, keeping each character's glyph in GlyphIndex.
internal static class Normalizer
{
    // HB_OT_SHAPE_MAX_COMBINING_MARKS: longer mark runs are not reordered, to keep the sort linear.
    private const int MaxCombiningMarks = 32;

    // hb_ot_shape_normalize_context_t.
    internal sealed class Context(ShapePlan plan, ShapingBuffer buffer, ShapingFont font)
    {
        public ShapePlan Plan => plan;

        public ShapingBuffer Buffer => buffer;

        public ShapingFont Font => font;

        public bool Decompose(int ab, out int a, out int b) => plan.Shaper.Decompose(this, ab, out a, out b);

        public bool Compose(int a, int b, out int ab) => plan.Shaper.Compose(this, a, b, out ab);
    }

    public static void Normalize(ShapePlan plan, ShapingBuffer buffer, ShapingFont font)
    {
        if (buffer.Len == 0)
        {
            return;
        }

        NormalizationMode mode = plan.Shaper.NormalizationPreference;
        if (mode == NormalizationMode.Auto)
        {
            // https://github.com/harfbuzz/harfbuzz/issues/653#issuecomment-423905920: composed either way.
            mode = NormalizationMode.ComposedDiacritics;
        }

        var c = new Context(plan, buffer, font);
        bool alwaysShortCircuit = mode == NormalizationMode.None;
        bool mightShortCircuit =
            alwaysShortCircuit
            || (mode != NormalizationMode.Decomposed && mode != NormalizationMode.ComposedDiacriticsNoShortCircuit);

        // First round: decompose.
        bool allSimple = true;
        buffer.ClearOutput();
        int count = buffer.Len;
        buffer.Idx = 0;
        do
        {
            buffer.CancellationToken.ThrowIfCancellationRequested();
            int end;
            for (end = buffer.Idx + 1; end < count; end++)
            {
                if (UnicodeProps.IsUnicodeMark(buffer.Info[end]))
                {
                    break;
                }
            }

            if (end < count)
            {
                // Leave one base for the marks to cluster with.
                end--;
            }

            // From Idx to end are simple clusters.
            if (mightShortCircuit)
            {
                int done = 0;
                while (
                    buffer.Idx + done < end && font.TryGetNominalGlyph(buffer.Info[buffer.Idx + done].Codepoint, out int glyph)
                )
                {
                    buffer.Info[buffer.Idx + done].GlyphIndex = glyph;
                    done++;
                }

                buffer.NextGlyphs(done);
            }

            while (buffer.Idx < end)
            {
                DecomposeCurrentCharacter(c, mightShortCircuit);
            }

            if (buffer.Idx == count)
            {
                break;
            }

            allSimple = false;

            // All the marks now.
            for (end = buffer.Idx + 1; end < count; end++)
            {
                if (!UnicodeProps.IsUnicodeMark(buffer.Info[end]))
                {
                    break;
                }
            }

            // Idx to end is one non-simple cluster.
            DecomposeMultiCharCluster(c, end, alwaysShortCircuit);
        } while (buffer.Idx < count);

        buffer.Sync();

        // Second round: reorder in place.
        if (!allSimple)
        {
            count = buffer.Len;
            GlyphInfo[] info = buffer.Info;
            for (int i = 0; i < count; i++)
            {
                if (UnicodeProps.GetModifiedCombiningClass(info[i]) == 0)
                {
                    continue;
                }

                int end;
                for (end = i + 1; end < count; end++)
                {
                    if (UnicodeProps.GetModifiedCombiningClass(info[end]) == 0)
                    {
                        break;
                    }
                }

                // The sort is quadratic: only short runs are reordered.
                if (end - i > MaxCombiningMarks)
                {
                    i = end;
                    continue;
                }

                buffer.Sort(i, end, CompareCombiningClass);
                if (plan.Shaper.HasReorderMarks)
                {
                    plan.Shaper.ReorderMarks(plan, buffer, i, end);
                }

                i = end;
            }
        }

        if ((buffer.ScratchFlags & ScratchFlags.HasCgj) != 0)
        {
            // A CGJ that blocked no reordering becomes skippable.
            int length = buffer.Len;
            GlyphInfo[] info = buffer.Info;
            for (int i = 1; i + 1 < length; i++)
            {
                if (
                    info[i].Codepoint == 0x034F
                    && (
                        UnicodeProps.GetModifiedCombiningClass(info[i + 1]) == 0
                        || UnicodeProps.GetModifiedCombiningClass(info[i - 1])
                            <= UnicodeProps.GetModifiedCombiningClass(info[i + 1])
                    )
                )
                {
                    UnicodeProps.Unhide(ref info[i]);
                }
            }
        }

        // Third round: recompose.
        if (!allSimple && mode is NormalizationMode.ComposedDiacritics or NormalizationMode.ComposedDiacriticsNoShortCircuit)
        {
            // ccc=0 characters are not composed with their previous starter.
            buffer.ClearOutput();
            count = buffer.Len;
            int starter = 0;
            buffer.NextGlyph();
            while (buffer.Idx < count)
            {
                // A non-mark is not composed with its preceding starter: an optimization, and what Hangul wants.
                if (UnicodeProps.IsUnicodeMark(buffer.Cur()))
                {
                    // Anything between the starter and this character must have a smaller class.
                    GlyphInfo[] output = buffer.OutInfo;
                    if (
                        (
                            starter == buffer.OutLen - 1
                            || UnicodeProps.GetModifiedCombiningClass(buffer.Prev())
                                < UnicodeProps.GetModifiedCombiningClass(buffer.Cur())
                        )
                        && c.Compose(output[starter].Codepoint, buffer.Cur().Codepoint, out int composed)
                        && font.TryGetNominalGlyph(composed, out int glyph)
                    )
                    {
                        // Composes.
                        buffer.NextGlyph();
                        buffer.MergeOutClusters(starter, buffer.OutLen);
                        buffer.OutLen--;

                        output = buffer.OutInfo;
                        output[starter].Codepoint = composed;
                        output[starter].GlyphIndex = glyph;
                        UnicodeProps.Set(ref output[starter], buffer);
                        continue;
                    }
                }

                // Blocked, or does not compose.
                buffer.NextGlyph();
                if (UnicodeProps.GetModifiedCombiningClass(buffer.Prev()) == 0)
                {
                    starter = buffer.OutLen - 1;
                }
            }

            buffer.Sync();
        }
    }

    private static int CompareCombiningClass(GlyphInfo a, GlyphInfo b) =>
        UnicodeProps.GetModifiedCombiningClass(a).CompareTo(UnicodeProps.GetModifiedCombiningClass(b));

    private static void SetGlyph(ref GlyphInfo info, ShapingFont font)
    {
        font.TryGetNominalGlyph(info.Codepoint, out int glyph);
        info.GlyphIndex = glyph;
    }

    // output_char: the confusing part is that the current glyph is the template the output copies.
    private static void OutputChar(ShapingBuffer buffer, int unichar, int glyph)
    {
        buffer.Cur().GlyphIndex = glyph;
        buffer.OutputGlyph(unichar);
        UnicodeProps.Set(ref buffer.Prev(), buffer);
    }

    private static void NextChar(ShapingBuffer buffer, int glyph)
    {
        buffer.Cur().GlyphIndex = glyph;
        buffer.NextGlyph();
    }

    // The number of characters a decomposition wrote, or 0.
    private static int Decompose(Context c, bool shortest, int ab)
    {
        ShapingBuffer buffer = c.Buffer;
        ShapingFont font = c.Font;
        int bGlyph = 0;
        if (!c.Decompose(ab, out int a, out int b) || (b != 0 && !font.TryGetNominalGlyph(b, out bGlyph)))
        {
            return 0;
        }

        bool hasA = font.TryGetNominalGlyph(a, out int aGlyph);
        if (shortest && hasA)
        {
            // Output a and b.
            OutputChar(buffer, a, aGlyph);
            if (b != 0)
            {
                OutputChar(buffer, b, bGlyph);
                return 2;
            }

            return 1;
        }

        int written = Decompose(c, shortest, a);
        if (written != 0)
        {
            if (b != 0)
            {
                OutputChar(buffer, b, bGlyph);
                return written + 1;
            }

            return written;
        }

        if (hasA)
        {
            OutputChar(buffer, a, aGlyph);
            if (b != 0)
            {
                OutputChar(buffer, b, bGlyph);
                return 2;
            }

            return 1;
        }

        return 0;
    }

    private static void DecomposeCurrentCharacter(Context c, bool shortest)
    {
        ShapingBuffer buffer = c.Buffer;
        ShapingFont font = c.Font;
        int u = buffer.Cur().Codepoint;
        int glyph = buffer.NotFound;

        if (shortest && font.TryGetNominalGlyph(u, out int found))
        {
            NextChar(buffer, found);
            return;
        }

        if (Decompose(c, shortest, u) != 0)
        {
            buffer.SkipGlyph();
            return;
        }

        if (!shortest && font.TryGetNominalGlyph(u, out found))
        {
            NextChar(buffer, found);
            return;
        }

        if (UnicodeProps.IsUnicodeSpace(buffer.Cur()))
        {
            SpaceType spaceType = UnicodeFunctions.SpaceFallbackType(u);
            if (spaceType != SpaceType.NotSpace)
            {
                int spaceGlyph = font.TryGetNominalGlyph(0x0020, out int space) ? space : buffer.Invisible;
                if (spaceGlyph != 0)
                {
                    UnicodeProps.SetSpaceFallbackType(ref buffer.Cur(), spaceType);
                    NextChar(buffer, spaceGlyph);
                    buffer.ScratchFlags |= ScratchFlags.HasSpaceFallback;
                    return;
                }
            }
        }

        if (u == 0x2011)
        {
            // U+2011 is the one sensible no-break version of another character that is not a space.
            if (font.TryGetNominalGlyph(0x2010, out int hyphen))
            {
                NextChar(buffer, hyphen);
                return;
            }
        }

        NextChar(buffer, glyph);
    }

    // A cluster with a variation selector is not normalized: too hard.
    private static void HandleVariationSelectorCluster(Context c, int end)
    {
        ShapingBuffer buffer = c.Buffer;
        ShapingFont font = c.Font;
        while (buffer.Idx < end - 1)
        {
            if (UnicodeFunctions.IsVariationSelector(buffer.Cur(1).Codepoint))
            {
                if (font.TryGetVariationGlyph(buffer.Cur().Codepoint, buffer.Cur(1).Codepoint, out int variant))
                {
                    buffer.Cur().GlyphIndex = variant;
                    int unicode = buffer.Cur().Codepoint;
                    buffer.ReplaceGlyphs(2, 1, [unicode]);
                }
                else
                {
                    // The two characters separately: GSUB may do its magic.
                    SetGlyph(ref buffer.Cur(), font);
                    buffer.NextGlyph();
                    buffer.ScratchFlags |= ScratchFlags.HasVariationSelectorFallback;
                    UnicodeProps.SetVariationSelector(ref buffer.Cur(), true);
                    SetGlyph(ref buffer.Cur(), font);
                    buffer.NextGlyph();
                }

                // Any further variation selectors.
                while (buffer.Idx < end && UnicodeFunctions.IsVariationSelector(buffer.Cur().Codepoint))
                {
                    SetGlyph(ref buffer.Cur(), font);
                    buffer.NextGlyph();
                }
            }
            else
            {
                SetGlyph(ref buffer.Cur(), font);
                buffer.NextGlyph();
            }
        }

        if (buffer.Idx < end)
        {
            SetGlyph(ref buffer.Cur(), font);
            buffer.NextGlyph();
        }
    }

    private static void DecomposeMultiCharCluster(Context c, int end, bool shortCircuit)
    {
        ShapingBuffer buffer = c.Buffer;
        for (int i = buffer.Idx; i < end; i++)
        {
            if (UnicodeFunctions.IsVariationSelector(buffer.Info[i].Codepoint))
            {
                HandleVariationSelectorCluster(c, end);
                return;
            }
        }

        while (buffer.Idx < end)
        {
            DecomposeCurrentCharacter(c, shortCircuit);
        }
    }
}
