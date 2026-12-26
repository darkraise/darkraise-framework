// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-thai.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// _hb_ot_shaper_thai: Thai and Lao. SARA AM decomposes into NIKHAHIT and SARA AA with the NIKHAHIT moved before the
// above-base marks, and Thai without a Thai GSUB script takes the PUA fallback of
// https://linux.thai.net/~thep/th-otf/shaping.html. Uniscribe's ordering of U+0E3A after U+0E38 and U+0E39 is the
// modified combining class of the Unicode data.
internal sealed class ThaiShaper : ComplexShaper
{
    // thai_consonant_type_t.
    private const int Nc = 0;
    private const int Ac = 1;
    private const int Rc = 2;
    private const int Dc = 3;
    private const int NotConsonant = 4;

    // thai_mark_type_t.
    private const int Av = 0;
    private const int Bv = 1;
    private const int T = 2;
    private const int NotMark = 3;

    // thai_action_t.
    private const byte Nop = 0;
    private const byte Sd = 1; // Shift combining-mark down
    private const byte Sl = 2; // Shift combining-mark left
    private const byte Sdl = 3; // Shift combining-mark down-left
    private const byte Rd = 4; // Remove descender from base

    // thai_above_state_t: T0 to T3, what the cluster above looks like; the start states by consonant type.
    private static readonly byte[] AboveStartState = [0, 1, 0, 0, 3];

    // thai_above_state_machine: (action, next state) by state and mark type.
    private static readonly (byte Action, byte Next)[,] AboveStateMachine =
    {
        { (Nop, 3), (Nop, 0), (Sd, 3) },
        { (Sl, 2), (Nop, 1), (Sdl, 2) },
        { (Nop, 3), (Nop, 2), (Sl, 3) },
        { (Nop, 3), (Nop, 3), (Nop, 3) },
    };

    // thai_below_state_t: B0 no descender, B1 removable descender, B2 strict descender; the start states by consonant
    // type.
    private static readonly byte[] BelowStartState = [0, 0, 1, 2, 2];

    private static readonly (byte Action, byte Next)[,] BelowStateMachine =
    {
        { (Nop, 0), (Nop, 2), (Nop, 0) },
        { (Nop, 1), (Rd, 2), (Nop, 1) },
        { (Nop, 2), (Sd, 2), (Nop, 2) },
    };

    // thai_pua_mapping_t lists by action: the character, its Windows PUA code point and its Mac one.
    private static readonly (int U, int WinPua, int MacPua)[] SdMappings =
    [
        (0x0E48, 0xF70A, 0xF88B), // MAI EK
        (0x0E49, 0xF70B, 0xF88E), // MAI THO
        (0x0E4A, 0xF70C, 0xF891), // MAI TRI
        (0x0E4B, 0xF70D, 0xF894), // MAI CHATTAWA
        (0x0E4C, 0xF70E, 0xF897), // THANTHAKHAT
        (0x0E38, 0xF718, 0xF89B), // SARA U
        (0x0E39, 0xF719, 0xF89C), // SARA UU
        (0x0E3A, 0xF71A, 0xF89D), // PHINTHU
    ];

    private static readonly (int U, int WinPua, int MacPua)[] SdlMappings =
    [
        (0x0E48, 0xF705, 0xF88C), // MAI EK
        (0x0E49, 0xF706, 0xF88F), // MAI THO
        (0x0E4A, 0xF707, 0xF892), // MAI TRI
        (0x0E4B, 0xF708, 0xF895), // MAI CHATTAWA
        (0x0E4C, 0xF709, 0xF898), // THANTHAKHAT
    ];

    private static readonly (int U, int WinPua, int MacPua)[] SlMappings =
    [
        (0x0E48, 0xF713, 0xF88A), // MAI EK
        (0x0E49, 0xF714, 0xF88D), // MAI THO
        (0x0E4A, 0xF715, 0xF890), // MAI TRI
        (0x0E4B, 0xF716, 0xF893), // MAI CHATTAWA
        (0x0E4C, 0xF717, 0xF896), // THANTHAKHAT
        (0x0E31, 0xF710, 0xF884), // MAI HAN-AKAT
        (0x0E34, 0xF701, 0xF885), // SARA I
        (0x0E35, 0xF702, 0xF886), // SARA II
        (0x0E36, 0xF703, 0xF887), // SARA UE
        (0x0E37, 0xF704, 0xF888), // SARA UEE
        (0x0E47, 0xF712, 0xF889), // MAITAIKHU
        (0x0E4D, 0xF711, 0xF899), // NIKHAHIT
    ];

    private static readonly (int U, int WinPua, int MacPua)[] RdMappings =
    [
        (0x0E0D, 0xF70F, 0xF89A), // YO YING
        (0x0E10, 0xF700, 0xF89E), // THO THAN
    ];

    public static ThaiShaper Instance { get; } = new();

    private ThaiShaper() { }

    public override string Name => "thai";

    public override bool HasPreprocessText => true;

    public override bool FallbackPosition => false;

    private static int GetConsonantType(int u)
    {
        if (u is 0x0E1B or 0x0E1D or 0x0E1F)
        {
            return Ac;
        }

        if (u is 0x0E0D or 0x0E10)
        {
            return Rc;
        }

        if (u is 0x0E0E or 0x0E0F)
        {
            return Dc;
        }

        return u is >= 0x0E01 and <= 0x0E2E ? Nc : NotConsonant;
    }

    private static int GetMarkType(int u)
    {
        if (u is 0x0E31 or (>= 0x0E34 and <= 0x0E37) or 0x0E47 or (>= 0x0E4D and <= 0x0E4E))
        {
            return Av;
        }

        if (u is >= 0x0E38 and <= 0x0E3A)
        {
            return Bv;
        }

        return u is >= 0x0E48 and <= 0x0E4C ? T : NotMark;
    }

    // thai_pua_shape: the Windows PUA form the font has, else the Mac one, else the character.
    private static int PuaShape(int u, byte action, ShapingFont font)
    {
        (int U, int WinPua, int MacPua)[] mappings;
        switch (action)
        {
            case Sd:
                mappings = SdMappings;
                break;
            case Sdl:
                mappings = SdlMappings;
                break;
            case Sl:
                mappings = SlMappings;
                break;
            case Rd:
                mappings = RdMappings;
                break;
            default:
                return u;
        }

        foreach ((int character, int winPua, int macPua) in mappings)
        {
            if (character == u)
            {
                if (font.TryGetNominalGlyph(winPua, out _))
                {
                    return winPua;
                }

                if (font.TryGetNominalGlyph(macPua, out _))
                {
                    return macPua;
                }

                break;
            }
        }

        return u;
    }

    // do_thai_pua_shaping.
    private static void PuaShaping(ShapingBuffer buffer, ShapingFont font)
    {
        int aboveState = AboveStartState[NotConsonant];
        int belowState = BelowStartState[NotConsonant];
        int baseIndex = 0;

        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            int mt = GetMarkType(info[i].Codepoint);
            if (mt == NotMark)
            {
                int ct = GetConsonantType(info[i].Codepoint);
                aboveState = AboveStartState[ct];
                belowState = BelowStartState[ct];
                baseIndex = i;
                continue;
            }

            (byte aboveAction, byte aboveNext) = AboveStateMachine[aboveState, mt];
            (byte belowAction, byte belowNext) = BelowStateMachine[belowState, mt];
            aboveState = aboveNext;
            belowState = belowNext;

            // At least one of the above and below actions is Nop.
            byte action = aboveAction != Nop ? aboveAction : belowAction;

            buffer.UnsafeToBreak(baseIndex, i);
            if (action == Rd)
            {
                info[baseIndex].Codepoint = PuaShape(info[baseIndex].Codepoint, action, font);
            }
            else
            {
                info[i].Codepoint = PuaShape(info[i].Codepoint, action, font);
            }
        }
    }

    // preprocess_text_thai. The first rule of https://linux.thai.net/~thep/th-otf/shaping.html is needed even if the
    // font has Thai OpenType tables; the rest is fallback positioning through PUA code points, done only when the font
    // has no Thai GSUB.
    //
    // Not in the MS OT Thai spec, but what Uniscribe and other engines do (Eric Muller): a SARA AM decomposes into
    // NIKHAHIT + SARA AA, and the NIKHAHIT moves backwards over any above-base marks: <0E14, 0E4B, 0E33> becomes
    // <0E14, 0E4D, 0E4B, 0E32>. That is legit only when the NIKHAHIT comes from a SARA AM. Same for Lao, whose
    // characters are the Thai ones + 0x80.
    public override void PreprocessText(ShapePlan plan, ShapingBuffer buffer, ShapingFont font)
    {
        buffer.ClearOutput();
        int count = buffer.Len;
        for (buffer.Idx = 0; buffer.Idx < count; )
        {
            int u = buffer.Cur().Codepoint;
            if (!IsSaraAm(u))
            {
                buffer.NextGlyph();
                continue;
            }

            // Is SARA AM. Decompose and reorder.
            buffer.OutputGlyph(u - 0x0E33 + 0x0E4D);
            UnicodeProps.SetContinuation(ref buffer.Prev());
            buffer.ReplaceGlyph(u - 1);

            // Make Nikhahit be recognized as a ccc=0 mark when zeroing widths.
            int end = buffer.OutLen;
            GlyphInfo[] output = buffer.OutInfo;
            UnicodeProps.SetGeneralCategory(ref output[end - 2], GeneralCategory.Mn);

            int start = end - 2;
            while (start > 0 && IsAboveBaseMark(output[start - 1].Codepoint))
            {
                start--;
            }

            if (start + 2 < end)
            {
                // Move Nikhahit (end - 2) to the beginning.
                buffer.MergeOutClusters(start, end);
                output = buffer.OutInfo;
                GlyphInfo t = output[end - 2];
                buffer.ConsumeOperations(1L + (end - start - 2));
                Array.Copy(output, start, output, start + 1, end - start - 2);
                output[start] = t;
            }
            else if (start != 0)
            {
                // Since we decomposed, and NIKHAHIT is combining, merge clusters with the previous cluster.
                buffer.MergeOutClusters(start - 1, end);
            }
        }

        buffer.Sync();

        // If the font has Thai GSUB, we are done.
        if (plan.Script == UnicodeScript.Thai && !plan.Map.FoundScript[0])
        {
            PuaShaping(buffer, font);
        }
    }

    private static bool IsSaraAm(int u) => (u & ~0x0080) == 0x0E33;

    private static bool IsAboveBaseMark(int u) =>
        (u & ~0x0080) is (>= 0x0E34 and <= 0x0E37) or (>= 0x0E47 and <= 0x0E4E) or 0x0E31 or 0x0E3B;
}
