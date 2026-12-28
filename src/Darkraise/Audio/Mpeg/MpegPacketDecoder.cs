using Darkraise.Media;

namespace Darkraise.Audio.Mpeg;

/// <summary>Decodes the packets of MPEG audio, each of which is a frame.</summary>
internal sealed class MpegPacketDecoder : AudioPacketDecoder
{
    private readonly MpegFrameDecoder _decoder = new();
    private readonly float[] _samples = new float[2 * MpegFrameDecoder.MostSamples];

    internal MpegPacketDecoder(MediaTrack track, AudioLimits limits)
        : base("MPEG audio", track.SampleRate, Math.Min(track.Channels, 2), limits) =>
        LeadFrames = MpegFrameDecoder.FramesBefore(MpegFrameDecoder.MostSamples) * MpegFrameDecoder.MostSamples;

    public override bool TryDecode(ReadOnlySpan<byte> packet, out ReadOnlySpan<float> samples)
    {
        samples = [];
        if (MpegHeader.Read(packet) is not { } header || header.SampleRate != SampleRate)
            return false;
        int length = header.Length > 0 ? header.Length : MpegFrameWalker.MostLength;
        if (header.Length == 0 && packet.Length > length)
            return false;
        packet = packet[..Math.Min(packet.Length, length)];
        // What cannot be decoded yet is as long, and silent.
        _decoder.TryDecode(header, packet, _samples.AsSpan(0, header.Samples * header.Channels));
        // MP4 files say two channels of sound with one.
        MpegFrameDecoder.Mix(_samples.AsSpan(0, 2 * header.Samples), header.Channels, Channels);
        samples = _samples.AsSpan(0, header.Samples * Channels);
        return true;
    }

    public override void Reset() => _decoder.Reset();
}
