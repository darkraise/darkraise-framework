// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-ot-shaper-vowel-constraints.cc
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Text.Unicode;

namespace Darkraise.Text.Shaping.Shapers;

// _hb_preprocess_text_vowel_constraints: a dotted circle before the last code point of each prohibited vowel sequence
// (IndicShapingInvalidCluster.txt), so a sequence that looks like another vowel does not render as one. HarfBuzz
// generates a switch per script from the same list; the table here is that list with each sequence another one starts
// already reduced to the shorter, so matching any sequence at the current position is the switch's behaviour.
internal static class VowelConstraints
{
    private const int DottedCircle = 0x25CC;

    public static void Preprocess(ShapingBuffer buffer)
    {
        if ((buffer.Flags & ShapingFlags.DoNotInsertDottedCircle) != 0)
        {
            return;
        }

        ReadOnlySpan<int> sequences = UnicodeProperties.GetVowelConstraints(buffer.Script);
        buffer.ClearOutput();
        int count = buffer.Len;
        if (!sequences.IsEmpty)
        {
            for (buffer.Idx = 0; buffer.Idx + 1 < count; )
            {
                int length = MatchLength(buffer, sequences);
                // A sequence of three code points consumes its second before the generated code's own next_glyph.
                for (int i = 2; i < length; i++)
                {
                    buffer.NextGlyph();
                }

                buffer.NextGlyph();
                if (length != 0)
                {
                    // _output_with_dotted_circle: the circle takes the next glyph's info, without its continuation.
                    buffer.OutputGlyph(DottedCircle);
                    UnicodeProps.ClearContinuation(ref buffer.Prev());
                    buffer.NextGlyph();
                }
            }
        }

        buffer.Sync();
    }

    // The length of the prohibited sequence at the current position, 0 for none.
    private static int MatchLength(ShapingBuffer buffer, ReadOnlySpan<int> sequences)
    {
        for (int at = 0; at < sequences.Length; at += 1 + sequences[at])
        {
            int length = sequences[at];
            if (buffer.Idx + length > buffer.Len)
            {
                continue;
            }

            int i = 0;
            while (i < length && buffer.Cur(i).Codepoint == sequences[at + 1 + i])
            {
                i++;
            }

            if (i == length)
            {
                return length;
            }
        }

        return 0;
    }
}
