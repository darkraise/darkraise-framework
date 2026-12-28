using Darkraise.Imaging;
using Darkraise.Media;

namespace Darkraise.Audio.Flac;

/// <summary>Decodes the packets of FLAC, each of which is a frame that stands for itself.</summary>
internal sealed class FlacPacketDecoder : AudioPacketDecoder
{
    private readonly FlacFrameDecoder _decoder = new();
    private readonly FlacStreamInfo _told;
    private float[] _samples = [];

    private FlacPacketDecoder(FlacStreamInfo told, AudioLimits limits)
        : base("FLAC", told.SampleRate, told.Channels, limits) => (_told, BitsPerSample) = (told, told.Bits);

    internal static FlacPacketDecoder Create(MediaTrack track, AudioLimits limits)
    {
        // The four letters and the head of the block stand before it.
        const int BlockStart = 8;
        ReadOnlySpan<byte> data = track.CodecData.Span;
        return data.Length > BlockStart && FlacStreamInfo.Read(data[BlockStart..]) is { } told
            ? new FlacPacketDecoder(told, limits)
            : throw new MalformedFileException("The FLAC sound is damaged: it does not tell what it is.");
    }

    public override bool TryDecode(ReadOnlySpan<byte> packet, out ReadOnlySpan<float> samples)
    {
        samples = [];
        if (FlacFrameHeader.Read(packet) is not { } header || header.Channels != Channels)
            return false;
        int bits = header.Bits > 0 ? header.Bits : _told.Bits;
        if (!_decoder.TryDecode(packet, header, bits, out _, out _))
            return false;
        int count = header.Samples * Channels;
        if (_samples.Length < count)
            _samples = new float[count];
        float scale = 1f / (1L << (bits - 1));
        for (int c = 0; c < Channels; c++)
        {
            ReadOnlySpan<int> own = _decoder.Channels[c].AsSpan(0, header.Samples);
            for (int i = 0; i < own.Length; i++)
                _samples[i * Channels + c] = own[i] * scale;
        }

        samples = _samples.AsSpan(0, count);
        return true;
    }

    public override void Reset() { }
}
