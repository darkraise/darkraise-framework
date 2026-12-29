using Darkraise.Imaging;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Audio.Vorbis;

/// <summary>Decodes the packets of Vorbis, each of which is heard when the next is there.</summary>
internal sealed class VorbisPacketDecoder : AudioPacketDecoder
{
    private readonly VorbisCodec _codec;
    private readonly VorbisBits _bits = new();
    private readonly float[] _samples;
    private readonly int[] _order;
    private byte[] _packet = [];

    private VorbisPacketDecoder(VorbisIdentification head, VorbisCodec codec, AudioLimits limits)
        : base("Vorbis", head.SampleRate, head.Channels, limits)
    {
        _codec = codec;
        _samples = new float[codec.MaxFramesPerPacket * codec.Channels];
        _order = ChannelOrder.FromVorbis(codec.Channels);
        HasEqualPackets = false;
        BlendsPackets = true;
        LeadFrames = 2 * codec.MaxFramesPerPacket;
    }

    internal static VorbisPacketDecoder Create(MediaTrack track, AudioLimits limits)
    {
        if (PacketLacing.Split(track.CodecData) is not { Length: 3 } headers)
            throw new MalformedFileException("The Vorbis sound is damaged: its headers are missing.");
        byte[] first = headers[0].ToArray(),
            setup = headers[2].ToArray();
        VorbisIdentification head = VorbisCodec.ReadIdentification(first, first.Length, limits);
        return new VorbisPacketDecoder(
            head,
            VorbisCodec.ReadSetup(head, setup, setup.Length, limits, CancellationToken.None),
            limits
        );
    }

    public override bool TryDecode(ReadOnlySpan<byte> packet, out ReadOnlySpan<float> samples)
    {
        samples = [];
        if (_packet.Length < packet.Length)
            _packet = new byte[packet.Length];
        packet.CopyTo(_packet);
        _bits.Start(_packet, packet.Length);
        int frames = _codec.Decode(_bits, _samples);
        if (frames < 0)
            return false;
        Span<float> own = _samples.AsSpan(0, frames * Channels);
        ChannelOrder.Turn(own, _order);
        samples = own;
        return true;
    }

    public override void Reset() => _codec.Reset();
}
