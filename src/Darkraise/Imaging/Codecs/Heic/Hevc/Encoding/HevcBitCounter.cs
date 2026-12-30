// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/rdo.c, src/cabac.h
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// Counts bins against context states. Bits are held in 1/32768, the unit of HevcEntropyBits; Kvazaar's floating point
// table is that table divided by 32768 without rounding, so Bits / 32768.0 equals its sum whatever the order.
internal ref struct HevcBitCounter : IHevcBinSink
{
    internal const int FractionBits = 15;

    // The state a terminating bin has in HM's estimate: pStateIdx 63, whose more probable symbol is 0.
    private const int TerminateState = 126;

    private readonly Span<byte> _contexts;
    private readonly bool _isAdapting;

    // contexts holds HevcContexts.Count states and is updated in place when isAdapting; otherwise it is only read.
    internal HevcBitCounter(Span<byte> contexts, bool isAdapting)
    {
        _contexts = contexts;
        _isAdapting = isAdapting;
    }

    internal long Bits { get; private set; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Bin(int context, int value)
    {
        ref byte state = ref _contexts[context];
        int now = state;
        Bits += HevcEntropyBits.Table[now ^ value];
        if (_isAdapting)
            state = (now & 1) == value ? HevcCabacDecoder.NextStateMps[now] : HevcCabacDecoder.NextStateLps[now];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Bypass(uint value, int count) => Bits += (long)count << FractionBits;

    public void Terminate(int value) => Bits += HevcEntropyBits.Table[TerminateState ^ value];
}
