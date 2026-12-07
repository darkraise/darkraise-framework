// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/enc/token_enc.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.WebP;

// VP8TBuffer. libwebp fills each page from its end and VP8EmitTokens reads it back from the end, so tokens come out
// in the order they were recorded; one growing array holds them in that order. A token is bit 15 the bit, bit 14 set
// for a constant probability, and bits 0-13 the probability or its slot in the coefficient probabilities.
internal sealed class Vp8TokenBuffer
{
    private const int MinPageSize = 8192;
    public const int FixedProbaBit = 1 << 14;

    private ushort[] _tokens = new ushort[MinPageSize];

    public int Count { get; private set; }

    public ReadOnlySpan<ushort> Tokens => _tokens.AsSpan(0, Count);

    // VP8TBufferClear.
    public void Clear() => Count = 0;

    public void Add(int token)
    {
        if (Count == _tokens.Length)
            Array.Resize(ref _tokens, checked(_tokens.Length * 2));
        _tokens[Count++] = (ushort)token;
    }
}

// Also ports enc/tree_enc.c's intra mode coding and probability updates (its default probabilities are
// Vp8EncContext's, its tables the decoder's Vp8Tables).
internal static class Vp8EncTokens
{
    // AddToken: records the bit's statistics too.
    private static int AddToken(Vp8TokenBuffer b, int bit, int probaIdx, uint[] stats, int statsIndex)
    {
        b.Add((bit << 15) | probaIdx);
        Vp8EncQuant.RecordStats(bit, stats, statsIndex);
        return bit;
    }

    private static void AddConstantToken(Vp8TokenBuffer b, int bit, int proba) =>
        b.Add((bit << 15) | Vp8TokenBuffer.FixedProbaBit | proba);

    // VP8RecordCoeffTokens. The token slot and the statistics slot are both TOKEN_ID's index into the [type][band][ctx]
    // [proba] arrays, except that category 5's second bit records its statistics in slot 9 and codes with slot 10.
    public static int RecordCoeffTokens(int ctx, ref Vp8Residual res, Vp8TokenBuffer tokens)
    {
        ReadOnlySpan<short> coeffs = res.Coeffs;
        int coeffType = res.CoeffType;
        int last = res.Last;
        int n = res.First;
        uint[] stats = res.Proba.Stats;
        ReadOnlySpan<byte> bands = Vp8Tables.Bands;
        int baseId = Vp8EncProba.ProbaIndex(coeffType, n, ctx);
        if (AddToken(tokens, last >= 0 ? 1 : 0, baseId + 0, stats, baseId + 0) == 0)
        {
            return 0;
        }

        while (n < 16)
        {
            int c = coeffs[n++];
            int sign = c < 0 ? 1 : 0;
            uint v = (uint)(sign != 0 ? -c : c);
            if (AddToken(tokens, v != 0 ? 1 : 0, baseId + 1, stats, baseId + 1) == 0)
            {
                baseId = Vp8EncProba.ProbaIndex(coeffType, bands[n], 0);
                continue;
            }
            if (AddToken(tokens, v > 1 ? 1 : 0, baseId + 2, stats, baseId + 2) == 0)
            {
                baseId = Vp8EncProba.ProbaIndex(coeffType, bands[n], 1);
            }
            else
            {
                if (AddToken(tokens, v > 4 ? 1 : 0, baseId + 3, stats, baseId + 3) == 0)
                {
                    if (AddToken(tokens, v != 2 ? 1 : 0, baseId + 4, stats, baseId + 4) != 0)
                    {
                        AddToken(tokens, v == 4 ? 1 : 0, baseId + 5, stats, baseId + 5);
                    }
                }
                else if (AddToken(tokens, v > 10 ? 1 : 0, baseId + 6, stats, baseId + 6) == 0)
                {
                    if (AddToken(tokens, v > 6 ? 1 : 0, baseId + 7, stats, baseId + 7) == 0)
                    {
                        AddConstantToken(tokens, v == 6 ? 1 : 0, 159);
                    }
                    else
                    {
                        AddConstantToken(tokens, v >= 9 ? 1 : 0, 165);
                        AddConstantToken(tokens, (v & 1) == 0 ? 1 : 0, 145);
                    }
                }
                else
                {
                    uint mask;
                    ReadOnlySpan<byte> tab;
                    uint residue = v - 3;
                    if (residue < (8 << 1))
                    {
                        AddToken(tokens, 0, baseId + 8, stats, baseId + 8);
                        AddToken(tokens, 0, baseId + 9, stats, baseId + 9);
                        residue -= 8 << 0;
                        mask = 1 << 2;
                        tab = Vp8Tables.Cat3;
                    }
                    else if (residue < (8 << 2))
                    {
                        AddToken(tokens, 0, baseId + 8, stats, baseId + 8);
                        AddToken(tokens, 1, baseId + 9, stats, baseId + 9);
                        residue -= 8 << 1;
                        mask = 1 << 3;
                        tab = Vp8Tables.Cat4;
                    }
                    else if (residue < (8 << 3))
                    {
                        AddToken(tokens, 1, baseId + 8, stats, baseId + 8);
                        AddToken(tokens, 0, baseId + 10, stats, baseId + 9);
                        residue -= 8 << 2;
                        mask = 1 << 4;
                        tab = Vp8Tables.Cat5;
                    }
                    else
                    {
                        AddToken(tokens, 1, baseId + 8, stats, baseId + 8);
                        AddToken(tokens, 1, baseId + 10, stats, baseId + 9);
                        residue -= 8 << 3;
                        mask = 1 << 10;
                        tab = Vp8Tables.Cat6;
                    }
                    int t = 0;
                    while (mask != 0)
                    {
                        AddConstantToken(tokens, (residue & mask) != 0 ? 1 : 0, tab[t++]);
                        mask >>= 1;
                    }
                }
                baseId = Vp8EncProba.ProbaIndex(coeffType, bands[n], 2);
            }
            AddConstantToken(tokens, sign, 128);
            if (n == 16 || AddToken(tokens, n <= last ? 1 : 0, baseId + 0, stats, baseId + 0) == 0)
            {
                return 1;
            }
        }
        return 1;
    }

    // VP8EmitTokens of the final pass. starts, when given, holds the index of each macroblock's first token: the hook
    // hears each macroblock's partition position as its first token is coded.
    public static void EmitTokens(
        Vp8TokenBuffer b,
        BoolEncoder bw,
        byte[] probas,
        IReadOnlyList<int>? starts,
        Action<int, int, long>? hook
    )
    {
        ReadOnlySpan<ushort> tokens = b.Tokens;
        int next = 0;
        for (int n = 0; n < tokens.Length; n++)
        {
            while (hook is not null && starts is not null && next < starts.Count && starts[next] == n)
            {
                hook(0, next++, bw.ByteCountLibWebP);
            }
            int token = tokens[n];
            bool bit = ((token >> 15) & 1) != 0;
            if ((token & Vp8TokenBuffer.FixedProbaBit) != 0)
            {
                bw.WriteBool(bit, token & 0xff);
            }
            else
            {
                bw.WriteBool(bit, probas[token & 0x3fff]);
            }
        }
    }

    //------------------------------------------------------------------------------
    // tree_enc.c

    private const int BDcPred = 0;
    private const int BTmPred = 1;
    private const int BVePred = 2;
    private const int BHePred = 3;
    private const int BRdPred = 4;
    private const int BLdPred = 6;
    private const int BVlPred = 7;
    private const int BHdPred = 8;
    private const int DcPred = BDcPred;
    private const int VPred = BVePred;
    private const int HPred = BHePred;
    private const int TmPred = BTmPred;

    private static bool PutBit(BoolEncoder bw, bool bit, int prob)
    {
        bw.WriteBool(bit, prob);
        return bit;
    }

    private static int PutI4Mode(BoolEncoder bw, int mode, ReadOnlySpan<byte> prob)
    {
        if (PutBit(bw, mode != BDcPred, prob[0]))
        {
            if (PutBit(bw, mode != BTmPred, prob[1]))
            {
                if (PutBit(bw, mode != BVePred, prob[2]))
                {
                    if (!PutBit(bw, mode >= BLdPred, prob[3]))
                    {
                        if (PutBit(bw, mode != BHePred, prob[4]))
                        {
                            PutBit(bw, mode != BRdPred, prob[5]);
                        }
                    }
                    else
                    {
                        if (PutBit(bw, mode != BLdPred, prob[6]))
                        {
                            if (PutBit(bw, mode != BVlPred, prob[7]))
                            {
                                PutBit(bw, mode != BHdPred, prob[8]);
                            }
                        }
                    }
                }
            }
        }
        return mode;
    }

    private static void PutI16Mode(BoolEncoder bw, int mode)
    {
        if (PutBit(bw, mode == TmPred || mode == HPred, 156))
        {
            PutBit(bw, mode == TmPred, 128);
        }
        else
        {
            PutBit(bw, mode == VPred, 163);
        }
    }

    private static void PutUVMode(BoolEncoder bw, int uvMode)
    {
        if (PutBit(bw, uvMode != DcPred, 142))
        {
            if (PutBit(bw, uvMode != VPred, 114))
            {
                PutBit(bw, uvMode != HPred, 183);
            }
        }
    }

    private static void PutSegment(BoolEncoder bw, int s, byte[] p)
    {
        int at = 0;
        if (PutBit(bw, s >= 2, p[0]))
            at = 1;
        PutBit(bw, (s & 1) != 0, p[at + 1]);
    }

    // VP8CodeIntraModes: every macroblock in raster order, as VP8IteratorNext visits them.
    public static void CodeIntraModes(Vp8EncContext enc, BoolEncoder bw)
    {
        ArgumentNullException.ThrowIfNull(enc);
        ArgumentNullException.ThrowIfNull(bw);
        ReadOnlySpan<byte> bModesProba = Vp8Tables.BModeProbabilities;
        int predsW = enc.PredsW;
        for (int y = 0; y < enc.MbH; ++y)
        {
            for (int x = 0; x < enc.MbW; ++x)
            {
                Vp8MbInfo mb = enc.MbInfo[y * enc.MbW + x];
                int preds = enc.PredsOffset + y * 4 * predsW + 4 * x;
                if (enc.SegmentHdr.UpdateMap)
                {
                    PutSegment(bw, mb.Segment, enc.Proba.Segments);
                }
                if (enc.Proba.UseSkipProba)
                {
                    bw.WriteBool(mb.Skip, enc.Proba.SkipProba);
                }
                if (PutBit(bw, mb.Type != 0, 145))
                {
                    PutI16Mode(bw, enc.Preds[preds]);
                }
                else
                {
                    int topPred = preds - predsW;
                    for (int row = 0; row < 4; ++row)
                    {
                        int left = enc.Preds[preds - 1];
                        for (int col = 0; col < 4; ++col)
                        {
                            ReadOnlySpan<byte> probas = bModesProba.Slice(
                                (enc.Preds[topPred + col] * Vp8Tables.NumBModes + left) * (Vp8Tables.NumBModes - 1),
                                Vp8Tables.NumBModes - 1
                            );
                            left = PutI4Mode(bw, enc.Preds[preds + col], probas);
                        }
                        topPred = preds;
                        preds += predsW;
                    }
                }
                PutUVMode(bw, mb.UvMode);
            }
        }
    }

    // VP8WriteProbas.
    public static void WriteProbas(BoolEncoder bw, Vp8EncProba probas)
    {
        ArgumentNullException.ThrowIfNull(bw);
        ArgumentNullException.ThrowIfNull(probas);
        ReadOnlySpan<byte> defaults = Vp8Tables.CoefficientProbabilities;
        ReadOnlySpan<byte> updates = Vp8Tables.CoefficientUpdateProbabilities;
        for (int i = 0; i < probas.Coeffs.Length; ++i)
        {
            byte p0 = probas.Coeffs[i];
            if (PutBit(bw, p0 != defaults[i], updates[i]))
            {
                bw.WriteLiteral(p0, 8);
            }
        }
        if (PutBit(bw, probas.UseSkipProba, 128))
        {
            bw.WriteLiteral(probas.SkipProba, 8);
        }
    }
}
