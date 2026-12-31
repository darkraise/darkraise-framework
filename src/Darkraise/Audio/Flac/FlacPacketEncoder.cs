using System.Buffers.Binary;
using System.Security.Cryptography;
using Darkraise.Audio.Encoders;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Audio.Flac;

/// <summary>Encodes sound as FLAC, in frames of one length but for the last.</summary>
internal sealed class FlacPacketEncoder : AudioPacketEncoder
{
    private const int BlockFrames = 4096,
        MostRate = (1 << 20) - 1,
        MostChannels = 8;

    private readonly int _bits;
    private readonly FlacChannelEncoder[] _channels;
    private readonly FlacBitWriter _writer = new();
    private readonly byte[] _raw;

    // FLAC names this sum for finding errors; nothing is kept safe by it.
#pragma warning disable CA5351
    private readonly IncrementalHash _sum = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
#pragma warning restore CA5351
    private long _frames;
    private int _number;
    private int _leastBytes = int.MaxValue;
    private int _mostBytes;

    internal FlacPacketEncoder(int sampleRate, int channels, int bits)
        : base(TrackOf(sampleRate, channels, bits), sampleRate, BlockFrames)
    {
        _bits = bits;
        // Two channels may also be written as their middle and their difference.
        _channels = new FlacChannelEncoder[channels == 2 ? 4 : channels];
        for (int i = 0; i < _channels.Length; i++)
            _channels[i] = new FlacChannelEncoder(BlockFrames);
        _raw = new byte[BlockFrames * channels * ((bits + 7) / 8)];
    }

    private static MediaTrack TrackOf(int sampleRate, int channels, int bits)
    {
        if (channels > MostChannels)
            throw new ArgumentOutOfRangeException(nameof(channels), channels, "FLAC has at most eight channels.");
        if (sampleRate > MostRate)
            throw new ArgumentOutOfRangeException(
                nameof(sampleRate),
                sampleRate,
                $"FLAC has at most {MostRate} samples a second."
            );
        var track = new MediaTrack
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.Flac,
            TimeBase = MediaTimeBase.PerSecond(sampleRate),
            SampleRate = sampleRate,
            Channels = channels,
            BitsPerSample = bits,
        };
        return track with { CodecData = DataOf(track, 0, 0, 0, new byte[MD5.HashSizeInBytes]) };
    }

    // What is told of the stream; zeros where it is not known yet.
    private static byte[] DataOf(MediaTrack track, int leastBytes, int mostBytes, long frames, ReadOnlySpan<byte> sum)
    {
        const int FramesBits = 36;
        Span<byte> info = stackalloc byte[FlacConfig.StreamInfoLength];
        BinaryPrimitives.WriteUInt16BigEndian(info, BlockFrames);
        BinaryPrimitives.WriteUInt32BigEndian(info[6..], (uint)mostBytes);
        BinaryPrimitives.WriteUInt32BigEndian(info[3..], (uint)leastBytes);
        BinaryPrimitives.WriteUInt16BigEndian(info[2..], BlockFrames);
        info[4] = (byte)(leastBytes >> 16);
        ulong packed = (ulong)track.SampleRate << 44 | (ulong)(track.Channels - 1) << 41 | (ulong)(track.BitsPerSample - 1) << 36;
        BinaryPrimitives.WriteUInt64BigEndian(info[10..], packed | (frames < 1L << FramesBits ? (ulong)frames : 0));
        sum.CopyTo(info[18..]);
        return FlacConfig.FromStreamInfo(info);
    }

    private protected override void Encode(ReadOnlySpan<float> block)
    {
        int channels = Channels,
            count = block.Length / channels,
            size = (_bits + 7) / 8;
        float scale = 1 << (_bits - 1);
        int most = (1 << (_bits - 1)) - 1;
        for (int c = 0; c < channels; c++)
        {
            Span<int> samples = _channels[c].Samples;
            for (int i = 0; i < count; i++)
            {
                int sample = (int)Math.Clamp(MathF.Round(block[i * channels + c] * scale), -most - 1, most);
                samples[i] = sample;
                for (int b = 0; b < size; b++)
                    _raw[(i * channels + c) * size + b] = (byte)(sample >> 8 * b);
            }
        }

        _sum.AppendData(_raw, 0, count * channels * size);
        FlacStereo stereo = Plan(count);
        ReadOnlySpan<byte> frame = Write(count, stereo);
        _leastBytes = Math.Min(_leastBytes, frame.Length);
        _mostBytes = Math.Max(_mostBytes, frame.Length);
        Add(frame.ToArray(), _frames, count);
        _frames += count;
        _number++;
    }

    private protected override void EncodeLast(ReadOnlySpan<float> block)
    {
        if (!block.IsEmpty)
            Encode(block);
        Track = Track with
        {
            CodecData = DataOf(Track, _number == 0 ? 0 : _leastBytes, _mostBytes, _frames, _sum.GetHashAndReset()),
            Duration = _frames,
        };
        _sum.Dispose();
    }

    private FlacStereo Plan(int count)
    {
        if (Channels != 2)
        {
            foreach (FlacChannelEncoder channel in _channels)
                channel.Plan(count, _bits);
            return FlacStereo.None;
        }

        ReadOnlySpan<int> left = _channels[0].Samples,
            right = _channels[1].Samples;
        Span<int> middle = _channels[2].Samples,
            side = _channels[3].Samples;
        for (int i = 0; i < count; i++)
        {
            middle[i] = (left[i] + right[i]) >> 1;
            side[i] = left[i] - right[i];
        }

        long leftBits = _channels[0].Plan(count, _bits),
            rightBits = _channels[1].Plan(count, _bits),
            middleBits = _channels[2].Plan(count, _bits),
            sideBits = _channels[3].Plan(count, _bits + 1);
        (FlacStereo Stereo, long Bits) best = (FlacStereo.None, leftBits + rightBits);
        foreach (
            (FlacStereo Stereo, long Bits) tried in (ReadOnlySpan<(FlacStereo, long)>)
                [
                    (FlacStereo.LeftSide, leftBits + sideBits),
                    (FlacStereo.SideRight, sideBits + rightBits),
                    (FlacStereo.MiddleSide, middleBits + sideBits),
                ]
        )
        {
            if (tried.Bits < best.Bits)
                best = tried;
        }

        return best.Stereo;
    }

    private ReadOnlySpan<byte> Write(int count, FlacStereo stereo)
    {
        FlacBitWriter writer = _writer;
        writer.Clear();
        writer.Write(0xFFF8, 16);
        (int rateCode, int rateBits, int rate) = SampleRate switch
        {
            88_200 => (1, 0, 0),
            176_400 => (2, 0, 0),
            192_000 => (3, 0, 0),
            8000 => (4, 0, 0),
            16_000 => (5, 0, 0),
            22_050 => (6, 0, 0),
            24_000 => (7, 0, 0),
            32_000 => (8, 0, 0),
            44_100 => (9, 0, 0),
            48_000 => (10, 0, 0),
            96_000 => (11, 0, 0),
            var other when other % 1000 == 0 && other / 1000 <= byte.MaxValue => (12, 8, other / 1000),
            <= ushort.MaxValue and var other => (13, 16, other),
            var other when other % 10 == 0 && other / 10 <= ushort.MaxValue => (14, 16, other / 10),
            _ => (0, 0, 0),
        };
        bool isWhole = count == BlockFrames;
        writer.Write(isWhole ? 12u : 7, 4);
        writer.Write((uint)rateCode, 4);
        writer.Write((uint)(stereo == FlacStereo.None ? Channels - 1 : 7 + (int)stereo), 4);
        writer.Write(
            _bits switch
            {
                8 => 1u,
                12 => 2,
                16 => 4,
                20 => 5,
                24 => 6,
                _ => 0,
            },
            3
        );
        writer.Write(0, 1);
        writer.WriteLikeText((ulong)_number);
        if (!isWhole)
            writer.Write((uint)count - 1, 16);
        writer.Write((uint)rate, rateBits);
        writer.Write(FlacFrameHeader.Crc8(writer.Finish()), 8);
        (int first, int second) = stereo switch
        {
            FlacStereo.LeftSide => (0, 3),
            FlacStereo.SideRight => (3, 1),
            FlacStereo.MiddleSide => (2, 3),
            _ => (0, 1),
        };
        _channels[first].Write(writer);
        if (Channels > 1)
            _channels[second].Write(writer);
        for (int c = 2; c < Channels; c++)
            _channels[c].Write(writer);
        ushort check = FlacFrameDecoder.Crc16(writer.Finish());
        writer.Write(check, 16);
        return writer.Finish();
    }
}
