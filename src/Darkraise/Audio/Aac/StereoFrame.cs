using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>What a frame says about the two channels that are made of one (parametric stereo of ISO/IEC 14496-3, 8.6.4).</summary>
internal sealed class StereoFrame
{
    internal const int Bands = 20,
        MostTimes = 5;

    private const int MostBands = 34;

    private readonly int[] _pans = new int[MostBands];
    private readonly int[] _likenesses = new int[MostBands];
    private bool _hasPans;
    private bool _hasLikenesses;
    private bool _hasMore;
    private int _panBands;
    private int _likenessBands;

    /// <summary>Whether anything was read yet.</summary>
    internal bool IsReady { get; private set; }

    /// <summary>How the two channels are to be mixed: one of two ways.</summary>
    internal bool IsOtherMix { get; private set; }

    /// <summary>Whether <see cref="Pans"/> are in fine steps.</summary>
    internal bool IsFine { get; private set; }

    /// <summary>How many times of the frame have values of their own; none when those before hold on.</summary>
    internal int TimeCount { get; private set; }

    /// <summary>The last of the 32 steps of each time.</summary>
    internal int[] Ends { get; } = new int[MostTimes];

    /// <summary>How loud the second channel is against the first, by time and band; 0 for the same.</summary>
    internal int[][] Pans { get; } = [.. Enumerable.Range(0, MostTimes).Select(_ => new int[Bands])];

    /// <summary>How unlike the channels are, by time and band; 0 for the same.</summary>
    internal int[][] Likenesses { get; } = [.. Enumerable.Range(0, MostTimes).Select(_ => new int[Bands])];

    internal bool TryRead(ref MpegBits bits)
    {
        if (bits.Read(1) != 0)
        {
            _hasPans = bits.Read(1) != 0;
            if (_hasPans)
            {
                int mode = bits.Read(3);
                if (mode > 5)
                    return Fail();
                (IsFine, _panBands) = (mode > 2, BandsOf(mode));
            }

            _hasLikenesses = bits.Read(1) != 0;
            if (_hasLikenesses)
            {
                int mode = bits.Read(3);
                if (mode > 5)
                    return Fail();
                (IsOtherMix, _likenessBands) = (mode > 2, BandsOf(mode));
            }

            _hasMore = bits.Read(1) != 0;
            IsReady = true;
        }

        if (!IsReady)
            return false;
        bool isFree = bits.Read(1) != 0;
        int code = bits.Read(2);
        TimeCount = isFree ? code + 1 : (1 << code) / 2;
        for (int i = 0; i < TimeCount; i++)
        {
            Ends[i] = isFree ? bits.Read(5) : (i + 1) * SbrChannel.Steps / TimeCount - 1;
            if (i > 0 && Ends[i] <= Ends[i - 1])
                return Fail();
        }

        int most = IsFine ? 15 : 7;
        for (int i = 0; i < TimeCount; i++)
        {
            if (!_hasPans)
                Array.Clear(_pans);
            else if (!TryReadValues(ref bits, _pans.AsSpan(0, _panBands), PanTree(true), PanTree(false), -most, most))
                return Fail();
            Spread(_pans, _panBands, Pans[i]);
        }

        for (int i = 0; i < TimeCount; i++)
        {
            if (!_hasLikenesses)
                Array.Clear(_likenesses);
            else if (
                !TryReadValues(
                    ref bits,
                    _likenesses.AsSpan(0, _likenessBands),
                    SbrTables.LikenessTime,
                    SbrTables.LikenessFrequency,
                    0,
                    7
                )
            )
                return Fail();
            Spread(_likenesses, _likenessBands, Likenesses[i]);
        }

        // The phases that may follow are not for decoders of this kind.
        return !bits.IsOver || Fail();
    }

    internal void Forget()
    {
        IsReady = false;
        TimeCount = 0;
        Array.Clear(_pans);
        Array.Clear(_likenesses);
    }

    private bool Fail()
    {
        Forget();
        return false;
    }

    private static int BandsOf(int mode) =>
        (mode % 3) switch
        {
            0 => 10,
            1 => 20,
            _ => 34,
        };

    private ReadOnlySpan<sbyte> PanTree(bool isByTime) =>
        (IsFine, isByTime) switch
        {
            (true, true) => SbrTables.FinePanTime,
            (true, false) => SbrTables.FinePanFrequency,
            (false, true) => SbrTables.PanTime,
            _ => SbrTables.PanFrequency,
        };

    private static bool TryReadValues(
        ref MpegBits bits,
        Span<int> values,
        ReadOnlySpan<sbyte> time,
        ReadOnlySpan<sbyte> frequency,
        int least,
        int most
    )
    {
        bool isByTime = bits.Read(1) != 0;
        for (int i = 0; i < values.Length; i++)
        {
            int before =
                isByTime ? values[i]
                : i == 0 ? 0
                : values[i - 1];
            values[i] = before + SbrFrame.ReadCode(ref bits, isByTime ? time : frequency);
            if (values[i] < least || values[i] > most)
                return false;
        }

        return true;
    }

    // Values of 10 or 34 bands as those of 20.
    private static void Spread(ReadOnlySpan<int> from, int count, Span<int> to)
    {
        if (count != MostBands)
        {
            for (int i = 0; i < Bands; i++)
                to[i] = from[count == Bands ? i : i / 2];
            return;
        }

        to[0] = (2 * from[0] + from[1]) / 3;
        to[1] = (from[1] + 2 * from[2]) / 3;
        to[2] = (2 * from[3] + from[4]) / 3;
        to[3] = (from[4] + 2 * from[5]) / 3;
        to[4] = (from[6] + from[7]) / 2;
        to[5] = (from[8] + from[9]) / 2;
        to[6] = from[10];
        to[7] = from[11];
        to[8] = (from[12] + from[13]) / 2;
        to[9] = (from[14] + from[15]) / 2;
        for (int i = 10; i < 14; i++)
            to[i] = from[i + 6];
        for (int i = 14; i < 18; i++)
            to[i] = (from[2 * i - 8] + from[2 * i - 7]) / 2;
        to[18] = (from[28] + from[29] + from[30] + from[31]) / 4;
        to[19] = (from[32] + from[33]) / 2;
    }
}
