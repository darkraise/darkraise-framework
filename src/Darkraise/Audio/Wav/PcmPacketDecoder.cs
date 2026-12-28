using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Media;

namespace Darkraise.Audio.Wav;

/// <summary>Turns the samples of uncompressed sound into floating-point numbers.</summary>
internal sealed class PcmPacketDecoder : AudioPacketDecoder
{
    private readonly bool _isFloat;
    private readonly bool _isBigEndian;
    private readonly int _size;
    private float[] _samples = [];

    private PcmPacketDecoder(MediaTrack track, AudioLimits limits)
        : base("PCM", track.SampleRate, track.Channels, limits)
    {
        _isFloat = track.Codec == MediaCodecs.PcmFloat;
        _isBigEndian = track.Codec == MediaCodecs.PcmBigEndian;
        _size = track.BitsPerSample / 8;
        BitsPerSample = track.BitsPerSample;
    }

    internal static PcmPacketDecoder Create(MediaTrack track, AudioLimits limits)
    {
        bool isKnown =
            track.Codec == MediaCodecs.PcmFloat ? track.BitsPerSample is 32 or 64 : track.BitsPerSample is 8 or 16 or 24 or 32;
        return isKnown
            ? new PcmPacketDecoder(track, limits)
            : throw new UnsupportedFormatException(
                $"Uncompressed sound with samples of {track.BitsPerSample} bits is not supported."
            );
    }

    public override bool TryDecode(ReadOnlySpan<byte> packet, out ReadOnlySpan<float> samples)
    {
        int count = packet.Length / (_size * Channels) * Channels;
        if (_samples.Length < count)
            _samples = new float[count];
        for (int i = 0; i < count; i++)
            _samples[i] = Read(packet.Slice(i * _size, _size));
        samples = _samples.AsSpan(0, count);
        return true;
    }

    public override void Reset() { }

    private float Read(ReadOnlySpan<byte> sample) =>
        (_size, _isFloat, _isBigEndian) switch
        {
            (4, true, _) => BinaryPrimitives.ReadSingleLittleEndian(sample),
            (_, true, _) => (float)BinaryPrimitives.ReadDoubleLittleEndian(sample),
            (1, _, false) => (sample[0] - 128) / 128f,
            (1, _, true) => (sbyte)sample[0] / 128f,
            (2, _, false) => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32_768f,
            (2, _, true) => BinaryPrimitives.ReadInt16BigEndian(sample) / 32_768f,
            (3, _, false) => (sample[0] << 8 | sample[1] << 16 | sample[2] << 24) / 2_147_483_648f,
            (3, _, true) => (sample[2] << 8 | sample[1] << 16 | sample[0] << 24) / 2_147_483_648f,
            (_, _, false) => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2_147_483_648f,
            (_, _, true) => BinaryPrimitives.ReadInt32BigEndian(sample) / 2_147_483_648f,
        };
}
