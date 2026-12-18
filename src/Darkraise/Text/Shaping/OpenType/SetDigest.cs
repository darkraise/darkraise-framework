// Origin: https://github.com/harfbuzz/harfbuzz/blob/11.4.5/src/hb-set-digest.hh
// Version: HarfBuzz 11.4.5, ported to C#.
// Licence: Old MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Shaping.OpenType;

// hb_set_digest_t: three 64-bit masks of a glyph's bits at shifts 4, 0 and 6. May_have can say yes for a glyph never
// added; HarfBuzz tests mark filtering sets through it, so its false positives are part of the behaviour ported.
internal struct SetDigest
{
    private const int MaskBits = 64;
    private const uint Mb1 = MaskBits - 1;

    private ulong _mask0;
    private ulong _mask1;
    private ulong _mask2;

    public void Add(uint glyph)
    {
        _mask0 |= 1UL << (int)((glyph >> 4) & Mb1);
        _mask1 |= 1UL << (int)(glyph & Mb1);
        _mask2 |= 1UL << (int)((glyph >> 6) & Mb1);
    }

    public bool AddRange(uint a, uint b)
    {
        if (_mask0 == ulong.MaxValue && _mask1 == ulong.MaxValue && _mask2 == ulong.MaxValue)
        {
            return false;
        }

        AddRange(ref _mask0, a, b, 4);
        AddRange(ref _mask1, a, b, 0);
        AddRange(ref _mask2, a, b, 6);
        return true;
    }

    public readonly bool MayHave(uint glyph) =>
        (_mask0 & (1UL << (int)((glyph >> 4) & Mb1))) != 0
        && (_mask1 & (1UL << (int)(glyph & Mb1))) != 0
        && (_mask2 & (1UL << (int)((glyph >> 6) & Mb1))) != 0;

    private static void AddRange(ref ulong mask, uint a, uint b, int shift)
    {
        if (unchecked((b >> shift) - (a >> shift)) >= Mb1)
        {
            mask = ulong.MaxValue;
            return;
        }

        ulong ma = 1UL << (int)((a >> shift) & Mb1);
        ulong mb = 1UL << (int)((b >> shift) & Mb1);
        mask |= unchecked(mb + (mb - ma) - (mb < ma ? 1UL : 0UL));
    }
}
