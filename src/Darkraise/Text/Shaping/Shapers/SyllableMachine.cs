// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-indic-machine.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.Shapers;

// The execution loop Ragel 6.10 writes for a longest-match scanner over flat tables (find_syllables_indic and its
// Khmer and Myanmar twins), driven by one machine's tables. The machine reads each glyph's ShaperCategory and gives
// every glyph of a syllable the byte (serial << 4) | type, the serial running 1 to 15.
internal sealed class SyllableMachine(
    int start,
    byte[] transKeys,
    byte[] keySpans,
    short[] indexOffsets,
    byte[] indicies,
    byte[] transTargs,
    byte[] transActions,
    byte[] toStateActions,
    byte[] fromStateActions,
    short[] eofTrans,
    byte[] actionKinds,
    byte[] actionArguments,
    byte[] actTypes,
    byte brokenType
)
{
    // The forms of the generated action switch.
    private const byte SetTe = 1; // te = p + 1
    private const byte FoundIncluding = 2; // te = p + 1, the syllable [ts, te)
    private const byte FoundExcluding = 3; // te = p, p--, the syllable [ts, te)
    private const byte FoundAtTe = 4; // p = te - 1, the syllable [ts, te)
    private const byte ByAct = 5; // FoundAtTe of the type the last SetAct chose
    private const byte SetAct = 6; // te = p + 1, act = n

    private const byte NoAct = 255;

    // Returns whether a broken syllable was found, for HB_BUFFER_SCRATCH_FLAG_HAS_BROKEN_SYLLABLE.
    public bool FindSyllables(GlyphInfo[] info, int length) => Run(info, null, length);

    // find_syllables_use: the machine reads only the glyphs whose indexes map lists in ascending order, map[count]
    // being the buffer's length. A syllable [ts, te) of the list covers the glyphs map[ts] to map[te] - 1, so a glyph
    // left out belongs to the syllable before it, and one before the first listed glyph to none.
    public bool FindSyllables(GlyphInfo[] info, int[] map, int count) => Run(info, map, count);

    private bool Run(GlyphInfo[] info, int[]? map, int length)
    {
        int cs = start;
        int ts = 0;
        int te = 0;
        int act = 0;
        int p = 0;
        int pe = length;
        int eof = length;
        int serial = 1;
        bool broken = false;
        int trans;

        if (p == pe)
        {
            goto TestEof;
        }

        Resume:
        if (fromStateActions[cs] != 0)
        {
            ts = p;
        }

        int keys = cs << 1;
        int inds = indexOffsets[cs];
        int slen = keySpans[cs];
        byte key = info[map is null ? p : map[p]].ShaperCategory;
        trans = indicies[
            inds + (slen > 0 && transKeys[keys] <= key && key <= transKeys[keys + 1] ? key - transKeys[keys] : slen)
        ];

        EofTrans:
        cs = transTargs[trans];

        int action = transActions[trans];
        if (action != 0)
        {
            byte argument = actionArguments[action];
            switch (actionKinds[action])
            {
                case SetTe:
                    te = p + 1;
                    break;
                case FoundIncluding:
                    te = p + 1;
                    Found(argument);
                    break;
                case FoundExcluding:
                    te = p;
                    p--;
                    Found(argument);
                    break;
                case FoundAtTe:
                    p = te - 1;
                    Found(argument);
                    break;
                case ByAct:
                    if (act < actTypes.Length && actTypes[act] != NoAct)
                    {
                        p = te - 1;
                        Found(actTypes[act]);
                    }

                    break;
                case SetAct:
                    te = p + 1;
                    act = argument;
                    break;
            }
        }

        if (toStateActions[cs] != 0)
        {
            ts = 0;
        }

        if (++p != pe)
        {
            goto Resume;
        }

        TestEof:
        if (p == eof && eofTrans[cs] > 0)
        {
            trans = eofTrans[cs] - 1;
            goto EofTrans;
        }

        return broken;

        void Found(byte type)
        {
            int end = map is null ? te : map[te];
            for (int i = map is null ? ts : map[ts]; i < end; i++)
            {
                info[i].Syllable = (byte)((serial << 4) | type);
            }

            serial++;
            if (serial == 16)
            {
                serial = 1;
            }

            broken |= type == brokenType;
        }
    }
}
