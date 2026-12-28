namespace Darkraise.Audio.Mpeg;

/// <summary>Decodes the frames of MPEG audio, of which each may need those before it.</summary>
internal sealed class MpegFrameDecoder
{
    internal const int MostSamples = 1152;

    /// <summary>
    /// How many frames before one have to be decoded for it to be right: as many as may hold a part of its bits, and two more.
    /// </summary>
    /// <param name="samples">How many samples a frame has. The shorter ones can be as small as 24 bytes.</param>
    internal static int FramesBefore(int samples) => samples < MostSamples ? 26 : 12;

    private readonly MpegLayer12 _lower = new();
    private readonly MpegLayer3 _third = new();
    private readonly MpegSynthesis[] _synthesis = [new(), new()];
    private readonly float[] _samples = new float[2 * MpegLayer3.GranuleLength];

    /// <summary>Forgets the frames before.</summary>
    internal void Reset()
    {
        _third.Reset();
        foreach (MpegSynthesis synthesis in _synthesis)
            synthesis.Reset();
    }

    /// <summary>Decodes a frame.</summary>
    /// <param name="header">Its header.</param>
    /// <param name="frame">The whole frame.</param>
    /// <param name="target">Gets its samples, channel by channel for each.</param>
    /// <returns>False when nothing is heard of it, because it is damaged or what is before it is missing.</returns>
    internal bool TryDecode(in MpegHeader header, ReadOnlySpan<byte> frame, Span<float> target)
    {
        const int ChecksumBits = 16;
        target.Clear();
        if (frame.Length < MpegHeader.Size)
            return false;
        var bits = new MpegBits(frame[MpegHeader.Size..]);
        if (header.HasChecksum)
            bits.Read(ChecksumBits);
        if (header.Layer < 3)
            return DecodeLower(header, ref bits, target);
        bool isWhole = _third.TryBegin(header, ref bits, out MpegBits data);
        if (data.Data.IsEmpty)
            Reset();
        int parts = header.IsFirstVersion ? 2 : 1;
        for (int part = 0; isWhole && part < parts; part++)
        {
            Array.Clear(_samples);
            _third.Decode(header, ref data, part, _samples);
            Join(header, 18, target[(part * MpegLayer3.GranuleLength * header.Channels)..]);
        }

        if (!data.Data.IsEmpty)
            _third.Keep(data);
        return isWhole;
    }

    private bool DecodeLower(in MpegHeader header, ref MpegBits bits, Span<float> target)
    {
        const int PartLength = 12;
        int group = header.Layer == 1 ? 1 : 3,
            at = 0;
        _lower.ReadBands(header, ref bits);
        Array.Clear(_samples);
        for (int part = 0; part < 3; part++)
        {
            _lower.ReadSamples(_samples.AsSpan(at), ref bits, group);
            at += 4 * group;
            if (at == PartLength)
            {
                _lower.Scale(_samples, part);
                Join(header, PartLength, target[(header.Layer == 1 ? 0 : part * PartLength * 32 * header.Channels)..]);
                Array.Clear(_samples);
                at = 0;
            }

            if (bits.IsOver)
            {
                target.Clear();
                Reset();
                return false;
            }
        }

        return true;
    }

    private void Join(in MpegHeader header, int count, Span<float> target)
    {
        for (int i = 0; i < header.Channels; i++)
            _synthesis[i]
                .Run(
                    _samples.AsSpan(i * MpegLayer3.GranuleLength, MpegLayer3.GranuleLength),
                    count,
                    target[i..],
                    header.Channels
                );
    }

    /// <summary>Makes two channels of one, or one of two, for the frames that are not like the first.</summary>
    /// <param name="samples">The samples, with room for two channels.</param>
    /// <param name="from">How many channels they have.</param>
    /// <param name="to">How many they shall have.</param>
    internal static void Mix(Span<float> samples, int from, int to)
    {
        int length = samples.Length / 2;
        if (from < to)
        {
            for (int i = length - 1; i >= 0; i--)
                samples[2 * i] = samples[2 * i + 1] = samples[i];
        }
        else if (from > to)
        {
            for (int i = 0; i < length; i++)
                samples[i] = (samples[2 * i] + samples[2 * i + 1]) / 2;
        }
    }
}
