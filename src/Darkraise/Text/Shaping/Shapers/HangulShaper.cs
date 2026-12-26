// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-hangul.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.Shapers;

// _hb_ot_shaper_hangul: a syllable is precomposed when the font can show it whole, else fully decomposed with the
// ljmo, vjmo and tjmo features on its jamo; a tone mark after a valid syllable moves before it unless its glyph has no
// width. The jamo feature of each glyph lives in GlyphInfo.ShaperPosition (HarfBuzz's auxiliary byte).
internal sealed class HangulShaper : ComplexShaper
{
    // The indices of Features.
    private const byte Ljmo = 1;
    private const byte Vjmo = 2;
    private const byte Tjmo = 3;

    // hangul_features; the first is no feature.
    private static readonly uint[] Features = [0, ShapePlan.Tag("ljmo"), ShapePlan.Tag("vjmo"), ShapePlan.Tag("tjmo")];

    // The constants of algorithmic Hangul syllable composition and decomposition.
    private const int LBase = 0x1100;
    private const int VBase = 0x1161;
    private const int TBase = 0x11A7;
    private const int LCount = 19;
    private const int VCount = 21;
    private const int TCount = 28;
    private const int SBase = 0xAC00;
    private const int NCount = VCount * TCount;
    private const int SCount = LCount * NCount;

    private const int DottedCircle = 0x25CC;

    public static HangulShaper Instance { get; } = new();

    private HangulShaper() { }

    public override string Name => "hangul";

    public override bool HasCollectFeatures => true;

    public override bool HasPreprocessText => true;

    public override bool HasSetupMasks => true;

    public override NormalizationMode NormalizationPreference => NormalizationMode.None;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.None;

    public override bool FallbackPosition => false;

    // collect_features_hangul.
    public override void CollectFeatures(ShapePlanner planner)
    {
        for (int i = Ljmo; i < Features.Length; i++)
        {
            planner.Map.AddFeature(Features[i]);
        }
    }

    // override_features_hangul: Uniscribe does not apply 'calt' for Hangul, and certain fonts (Noto Sans CJK, Source
    // Sans Han, etc) apply all of jamo lookups in calt, which is not desirable.
    public override void OverrideFeatures(ShapePlanner planner) => planner.Map.DisableFeature(ShapePlan.Tag("calt"));

    // data_create_hangul.
    public override object? CreateData(ShapePlan plan)
    {
        var masks = new uint[Features.Length];
        for (int i = Ljmo; i < Features.Length; i++)
        {
            masks[i] = plan.Map.Get1Mask(Features[i]);
        }

        return masks;
    }

    private static bool IsCombiningL(int u) => u is >= LBase and <= LBase + LCount - 1;

    private static bool IsCombiningV(int u) => u is >= VBase and <= VBase + VCount - 1;

    private static bool IsCombiningT(int u) => u is >= TBase + 1 and <= TBase + TCount - 1;

    private static bool IsCombinedS(int u) => u is >= SBase and <= SBase + SCount - 1;

    private static bool IsL(int u) => u is (>= 0x1100 and <= 0x115F) or (>= 0xA960 and <= 0xA97C);

    private static bool IsV(int u) => u is (>= 0x1160 and <= 0x11A7) or (>= 0xD7B0 and <= 0xD7C6);

    private static bool IsT(int u) => u is (>= 0x11A8 and <= 0x11FF) or (>= 0xD7CB and <= 0xD7FB);

    private static bool IsHangulTone(int u) => u is >= 0x302E and <= 0x302F;

    private static bool HasGlyph(ShapingFont font, int u) => font.TryGetNominalGlyph(u, out _);

    // is_zero_width_char.
    private static bool IsZeroWidthChar(ShapingFont font, ShapingBuffer buffer, int u) =>
        font.TryGetNominalGlyph(u, out int glyph) && buffer.Metrics.GetHorizontalAdvance(glyph) == 0;

    // preprocess_text_hangul. Hangul syllables come in two shapes, LV and LVT. LV can be precomposed or decomposed
    // (<LV> and <L,V>); LVT fully precomposed, partially precomposed or fully decomposed (<LVT>, <LV,T> or <L,V,T>).
    // The composition and decomposition are mechanical, but not every <L,V> and <LV,T> sequence composes. So:
    // - <L> needs no work;
    // - <LV> and <LVT> stay as they are if the font supports them, else they fully decompose if the font supports that;
    // - <L,V> and <L,V,T> compose if the whole thing can be composed;
    // - <LV,T> composes if the whole thing can be composed, else decomposes.
    public override void PreprocessText(ShapePlan plan, ShapingBuffer buffer, ShapingFont font)
    {
        buffer.ClearOutput();

        // The extent of the most recently seen syllable; valid only if start < end.
        int start = 0;
        int end = 0;
        int count = buffer.Len;
        Span<int> glyphs = stackalloc int[3];

        for (buffer.Idx = 0; buffer.Idx < count; )
        {
            int u = buffer.Cur().Codepoint;

            if (IsHangulTone(u))
            {
                if (start < end && end == buffer.OutLen)
                {
                    // The tone mark follows a valid syllable; move it in front, unless it's zero width.
                    buffer.UnsafeToBreakFromOutbuffer(start, buffer.Idx);
                    buffer.NextGlyph();
                    if (!IsZeroWidthChar(font, buffer, u))
                    {
                        buffer.MergeOutClusters(start, end + 1);
                        GlyphInfo[] info = buffer.OutInfo;
                        GlyphInfo tone = info[end];
                        buffer.ConsumeOperations(1L + (end - start));
                        Array.Copy(info, start, info, start + 1, end - start);
                        info[start] = tone;
                    }
                }
                else if ((buffer.Flags & ShapingFlags.DoNotInsertDottedCircle) == 0 && HasGlyph(font, DottedCircle))
                {
                    // No valid syllable as base for the tone mark; insert a dotted circle.
                    if (!IsZeroWidthChar(font, buffer, u))
                    {
                        glyphs[0] = u;
                        glyphs[1] = DottedCircle;
                    }
                    else
                    {
                        glyphs[0] = DottedCircle;
                        glyphs[1] = u;
                    }

                    buffer.ReplaceGlyphs(1, 2, glyphs[..2]);
                }
                else
                {
                    // No dotted circle available in the font; just leave the tone mark untouched.
                    buffer.NextGlyph();
                }

                start = end = buffer.OutLen;
                continue;
            }

            // The current position as a potential syllable start; used only if end is set to a later position.
            start = buffer.OutLen;

            if (IsL(u) && buffer.Idx + 1 < count)
            {
                int l = u;
                int v = buffer.Cur(1).Codepoint;
                if (IsV(v))
                {
                    // Have <L,V> or <L,V,T>.
                    int t = 0;
                    int tindex = 0;
                    if (buffer.Idx + 2 < count)
                    {
                        t = buffer.Cur(2).Codepoint;
                        if (IsT(t))
                        {
                            tindex = t - TBase; // Only used if IsCombiningT(t); otherwise invalid.
                        }
                        else
                        {
                            t = 0; // The next character was not a trailing jamo.
                        }
                    }

                    buffer.UnsafeToBreak(buffer.Idx, buffer.Idx + (t != 0 ? 3 : 2));

                    // A syllable <L,V,T?>; see whether it can be composed.
                    if (IsCombiningL(l) && IsCombiningV(v) && (t == 0 || IsCombiningT(t)))
                    {
                        int s = SBase + (l - LBase) * NCount + (v - VBase) * TCount + tindex;
                        if (HasGlyph(font, s))
                        {
                            glyphs[0] = s;
                            buffer.ReplaceGlyphs(t != 0 ? 3 : 2, 1, glyphs[..1]);
                            end = start + 1;
                            continue;
                        }
                    }

                    // Not composed, either because it's an Old Hangul syllable without a precomposed character in
                    // Unicode, or because the font has no glyph for the precomposed character. Set the jamo features
                    // on the individual glyphs, and advance past them.
                    buffer.Cur().ShaperPosition = Ljmo;
                    buffer.NextGlyph();
                    buffer.Cur().ShaperPosition = Vjmo;
                    buffer.NextGlyph();
                    if (t != 0)
                    {
                        buffer.Cur().ShaperPosition = Tjmo;
                        buffer.NextGlyph();
                        end = start + 3;
                    }
                    else
                    {
                        end = start + 2;
                    }

                    buffer.MergeOutClusters(start, end);
                    continue;
                }
            }
            else if (IsCombinedS(u))
            {
                // Have <LV>, <LVT> or <LV,T>.
                int s = u;
                bool hasGlyph = HasGlyph(font, s);
                int lindex = (s - SBase) / NCount;
                int nindex = (s - SBase) % NCount;
                int vindex = nindex / TCount;
                int tindex = nindex % TCount;

                if (tindex == 0 && buffer.Idx + 1 < count && IsCombiningT(buffer.Cur(1).Codepoint))
                {
                    // <LV,T>; try to combine.
                    int newS = s + buffer.Cur(1).Codepoint - TBase;
                    if (HasGlyph(font, newS))
                    {
                        glyphs[0] = newS;
                        buffer.ReplaceGlyphs(2, 1, glyphs[..1]);
                        end = start + 1;
                        continue;
                    }

                    buffer.UnsafeToBreak(buffer.Idx, buffer.Idx + 2); // Unsafe between LV and T.
                }

                // Otherwise decompose if the font doesn't support <LV> or <LVT>, or for a non-combining <LV,T>; a
                // combining <LV,T> was handled above.
                if (!hasGlyph || (tindex == 0 && buffer.Idx + 1 < count && IsT(buffer.Cur(1).Codepoint)))
                {
                    glyphs[0] = LBase + lindex;
                    glyphs[1] = VBase + vindex;
                    glyphs[2] = TBase + tindex;
                    if (HasGlyph(font, glyphs[0]) && HasGlyph(font, glyphs[1]) && (tindex == 0 || HasGlyph(font, glyphs[2])))
                    {
                        int sLength = tindex != 0 ? 3 : 2;
                        buffer.ReplaceGlyphs(1, sLength, glyphs[..sLength]);

                        // An LV decomposed because of a non-combining T after it takes that T into the syllable.
                        if (hasGlyph && tindex == 0)
                        {
                            buffer.NextGlyph();
                            sLength++;
                        }

                        // S was decomposed: the jamo features go on the individual glyphs now in the output.
                        GlyphInfo[] info = buffer.OutInfo;
                        end = start + sLength;

                        int i = start;
                        info[i++].ShaperPosition = Ljmo;
                        info[i++].ShaperPosition = Vjmo;
                        if (i < end)
                        {
                            info[i].ShaperPosition = Tjmo;
                        }

                        buffer.MergeOutClusters(start, end);
                        continue;
                    }

                    if (tindex == 0 && buffer.Idx + 1 < count && IsT(buffer.Cur(1).Codepoint))
                    {
                        buffer.UnsafeToBreak(buffer.Idx, buffer.Idx + 2); // Unsafe between LV and T.
                    }
                }

                if (hasGlyph)
                {
                    // The S was not decomposed: advance past it and fall through.
                    end = start + 1;
                }
            }

            // No recognizable syllable, so end <= start, which prevents tone-mark reordering.
            buffer.NextGlyph();
        }

        buffer.Sync();
    }

    // setup_masks_hangul.
    public override void SetupMasks(ShapePlan plan, ShapingBuffer buffer, ShapingFont font)
    {
        var masks = (uint[])plan.Data!;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].Mask |= masks[info[i].ShaperPosition];
        }
    }
}
