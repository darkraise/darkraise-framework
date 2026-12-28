using System.Buffers.Binary;
using Darkraise.Audio.Opus.Celt;
using Darkraise.Imaging;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Audio.Opus;

/// <summary>Decodes the packets of Opus, in which more than two channels are several streams (RFC 7845).</summary>
internal sealed class OpusPacketDecoder : AudioPacketDecoder
{
    private const int MapStart = 21;
    private const byte Quiet = 255;

    private readonly OpusStream[] _streams;
    private readonly int _pairs;
    private readonly byte[] _map;
    private readonly float _gain;
    private readonly float[] _decoded = new float[2 * OpusPacket.MostLength];
    private readonly (int Start, int Length)[] _frames = new (int, int)[OpusPacket.MostFrames];
    private float[] _samples = [];
    private byte[] _packet = [];

    internal OpusPacketDecoder(MediaTrack track, AudioLimits limits)
        : base("Opus", OpusConfig.SampleRate, ChannelsOf(track), limits)
    {
        // RFC 7845 asks for 80 ms, after which the loudness may still be a little off.
        const int Lead = 24_000;
        const float GainStep = 6.48814081e-4f;
        LeadFrames = Lead;
        ReadOnlySpan<byte> head = track.CodecData.Span;
        int streams = 1;
        if (OpusConfig.IsHead(head))
        {
            if (head[8] >> 4 != 0)
                throw new UnsupportedFormatException("The Opus sound is of a version that is not known.");
            Delay = OpusConfig.PreSkipOf(head);
            _gain = BinaryPrimitives.ReadInt16LittleEndian(head[16..]) * GainStep;
        }

        int family = OpusConfig.IsHead(head) ? head[18] : 0;
        if (family == 0)
        {
            if (Channels > 2)
                throw new MalformedFileException("The Opus sound is damaged: it does not tell where its channels are.");
            _pairs = Channels - 1;
            _map = [0, 1];
        }
        else
        {
            // Only the families whose streams are the channels: those of Vorbis, ambisonics, and without any order.
            if (family is not (1 or 2 or 255))
                throw new UnsupportedFormatException(
                    $"The Opus sound has channels of the family {family}, which is not supported."
                );
            if (head.Length < MapStart + Channels)
                throw new MalformedFileException("The Opus sound is damaged: it does not tell where its channels are.");
            (streams, _pairs) = (head[19], head[20]);
            byte[] stored = head.Slice(MapStart, Channels).ToArray();
            _map = family != 1 ? stored : [.. ChannelOrder.FromVorbis(Channels).Select(place => stored[place])];
            if (streams == 0 || _pairs > streams || streams + _pairs > Channels)
                throw new MalformedFileException("The Opus sound is damaged: its streams do not go with its channels.");
            foreach (byte place in _map)
            {
                if (place != Quiet && place >= streams + _pairs)
                    throw new MalformedFileException("The Opus sound is damaged: a channel is of no stream.");
            }
        }

        _streams = new OpusStream[streams];
        for (int i = 0; i < streams; i++)
            _streams[i] = new OpusStream(i < _pairs ? 2 : 1);
    }

    public override bool TryDecode(ReadOnlySpan<byte> packet, out ReadOnlySpan<float> samples)
    {
        samples = [];
        if (!IsWhole(packet, out int length))
            return false;
        if (_packet.Length < packet.Length)
            _packet = new byte[packet.Length];
        packet.CopyTo(_packet);
        if (_samples.Length < length * Channels)
            _samples = new float[length * Channels];
        Span<float> target = _samples.AsSpan(0, length * Channels);
        if (_map.Contains(Quiet))
            target.Clear();
        int at = 0;
        for (int i = 0; i < _streams.Length; i++)
        {
            OpusPacket.TryRead(packet[at..], i < _streams.Length - 1, _frames, out int count, out int end);
            for (int k = 0; k < count; k++)
                _frames[k].Start += at;
            int channels = i < _pairs ? 2 : 1;
            Span<float> own = _decoded.AsSpan(0, length * channels);
            _streams[i].Decode(_packet, OpusPacket.ReadFormat(packet[at]), _frames.AsSpan(0, count), own);
            int first = i < _pairs ? 2 * i : _pairs + i;
            for (int c = 0; c < Channels; c++)
            {
                int place = _map[c] - first;
                if ((uint)place >= (uint)channels)
                    continue;
                for (int k = 0; k < length; k++)
                    target[k * Channels + c] = own[k * channels + place];
            }

            at += end;
        }

        if (_gain != 0)
        {
            float gain = CeltMath.PowerOfTwo(_gain);
            foreach (ref float sample in target)
                sample *= gain;
        }

        samples = target;
        return true;
    }

    public override void Reset()
    {
        foreach (OpusStream stream in _streams)
            stream.Reset();
    }

    // All streams of a packet have to be as long.
    private bool IsWhole(ReadOnlySpan<byte> packet, out int length)
    {
        length = 0;
        for (int i = 0; i < _streams.Length; i++)
        {
            if (!OpusPacket.TryRead(packet, i < _streams.Length - 1, _frames, out int count, out int end))
                return false;
            int own = count * OpusPacket.ReadFormat(packet[0]).FrameLength;
            if (own > OpusPacket.MostLength || i > 0 && own != length)
                return false;
            length = own;
            packet = packet[end..];
        }

        return true;
    }

    private static int ChannelsOf(MediaTrack track) =>
        OpusConfig.IsHead(track.CodecData.Span) ? OpusConfig.ChannelsOf(track.CodecData.Span) : track.Channels;
}
