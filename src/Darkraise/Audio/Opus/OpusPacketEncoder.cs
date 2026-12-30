using Darkraise.Audio.Encoders;
using Darkraise.Audio.Opus.Celt;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Audio.Opus;

/// <summary>Encodes sound as Opus, in packets of 20 ms; more than two channels are several streams (RFC 7845).</summary>
internal sealed class OpusPacketEncoder : AudioPacketEncoder
{
    private const int Length = CeltEncoder.Length;
    private const int MostChannels = 8;

    // Full scale is 1; what is far beyond it is cut off.
    private const float Loudest = 2;

    private readonly Stream[] _streams;
    private readonly float[] _frame;
    private long _next = -CeltEncoder.Delay;

    internal OpusPacketEncoder(int sampleRate, int channels, int bitRate)
        : base(TrackOf(channels), sampleRate, Length)
    {
        _frame = new float[Length * channels];
        _streams = StreamsOf(channels, bitRate);
    }

    private static MediaTrack TrackOf(int channels)
    {
        if (channels > MostChannels)
            throw new ArgumentOutOfRangeException(nameof(channels), channels, "Opus is encoded with at most eight channels.");
        return new MediaTrack
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.Opus,
            TimeBase = MediaTimeBase.PerSecond(OpusConfig.SampleRate),
            SampleRate = OpusConfig.SampleRate,
            Channels = channels,
            CodecData = OpusConfig.Create(channels, CeltEncoder.Delay, false),
        };
    }

    // Two channels that belong together are one stream, and so is each other one.
    private static Stream[] StreamsOf(int channels, int bitRate)
    {
        const int LeastLow = 12_000,
            LowBandwidth = 0,
            FullBandwidth = 4,
            LowShare = 2,
            Share = 8;
        if (channels <= 2)
            return [new Stream([.. Enumerable.Range(0, channels)], bitRate, FullBandwidth)];
        // The channels of WAVE files are left, right, centre, the one for low tones, and then the others in pairs.
        int[][] places = channels switch
        {
            3 =>
            [
                [0, 1],
                [2],
            ],
            4 =>
            [
                [0, 1],
                [2, 3],
            ],
            5 =>
            [
                [0, 1],
                [3, 4],
                [2],
            ],
            6 =>
            [
                [0, 1],
                [4, 5],
                [2],
                [3],
            ],
            7 =>
            [
                [0, 1],
                [5, 6],
                [2, 4],
                [3],
            ],
            _ =>
            [
                [0, 1],
                [6, 7],
                [4, 5],
                [2],
                [3],
            ],
        };
        bool hasLow = channels >= 6;
        int shares = channels * Share - (hasLow ? Share - LowShare : 0);
        return
        [
            .. places.Select(
                (own, i) =>
                    hasLow && i == places.Length - 1
                        ? new Stream(own, Math.Max(LeastLow, bitRate / shares * LowShare), LowBandwidth)
                        : new Stream(own, bitRate / shares * Share * own.Length, FullBandwidth)
            ),
        ];
    }

    private protected override void Encode(ReadOnlySpan<float> block) => EncodeFrame(block, long.MaxValue);

    private protected override void EncodeLast(ReadOnlySpan<float> block)
    {
        block.CopyTo(_frame);
        _frame.AsSpan(block.Length).Clear();
        // What the encoder still holds back comes out with silence.
        while (Frames > 0 && _next < Frames)
        {
            EncodeFrame(_frame, Frames);
            _frame.AsSpan().Clear();
        }
    }

    private void EncodeFrame(ReadOnlySpan<float> block, long end)
    {
        var packet = new List<byte>(CeltEncoder.MostBytes);
        for (int i = 0; i < _streams.Length; i++)
            _streams[i].Encode(block, Channels, i < _streams.Length - 1, packet);
        Add([.. packet], _next, Math.Min(_next + Length, end) - _next);
        _next += Length;
    }

    /// <summary>One stream of one channel or two.</summary>
    private sealed class Stream
    {
        // 3 Hz, below what is heard.
        private const float Slowness = 6.3f * 3 / OpusConfig.SampleRate;

        private readonly int[] _places;
        private readonly byte _head;
        private readonly CeltEncoder _encoder;
        private readonly float[] _samples;
        private readonly float[] _levels = new float[2];

        internal Stream(int[] places, int bitRate, int bandwidth)
        {
            const int CeltKind = 16,
                WholeFrame = 3;
            _places = places;
            _head = (byte)((CeltKind + (bandwidth == 0 ? 0 : bandwidth - 1) * 4 + WholeFrame) << 3 | (places.Length - 1) << 2);
            _encoder = new CeltEncoder(places.Length, bitRate, OpusStream.GetEnd(bandwidth));
            _samples = new float[Length * places.Length];
        }

        internal void Encode(ReadOnlySpan<float> frame, int channels, bool tellsLength, List<byte> packet)
        {
            for (int c = 0; c < _places.Length; c++)
            {
                float level = _levels[c];
                for (int i = 0; i < Length; i++)
                {
                    float sample = Math.Clamp(frame[i * channels + _places[c]], -Loudest, Loudest);
                    _samples[i * _places.Length + c] = sample - level;
                    level = Slowness * sample + 1e-30f + (1 - Slowness) * level;
                }

                _levels[c] = level;
            }

            ReadOnlySpan<byte> data = _encoder.Encode(_samples);
            packet.Add(_head);
            if (tellsLength)
            {
                int low = data.Length < 252 ? data.Length : 252 + (data.Length & 3);
                packet.Add((byte)low);
                if (low >= 252)
                    packet.Add((byte)((data.Length - low) >> 2));
            }

            packet.AddRange(data);
        }
    }
}
