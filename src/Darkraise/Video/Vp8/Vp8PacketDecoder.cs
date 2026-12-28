using Darkraise.Media;

namespace Darkraise.Video.Vp8;

/// <summary>Decodes the packets of a track of VP8.</summary>
internal sealed class Vp8PacketDecoder(MediaTrack track, VideoDecodeOptions options) : VideoPacketDecoder("VP8", track, options)
{
    private readonly Vp8FrameDecoder _decoder = new();
    private byte[] _data = [];

    private protected override bool TryDecodeNext(in MediaPacket packet)
    {
        ReadOnlySpan<byte> data = packet.Data.Span;
        // An empty packet stands for a picture that was left out.
        if (data.IsEmpty)
            return true;
        if (Vp8Header.IsKeyFrame(data))
        {
            (int width, int height) = Vp8Header.SizeOf(data);
            Options.Limits.Check(width, height);
        }

        if (_data.Length < data.Length)
            _data = new byte[data.Length];
        data.CopyTo(_data);
        if (!_decoder.TryDecode(_data, data.Length))
        {
            _decoder.Forget();
            return false;
        }

        Vp8Header header = _decoder.Header;
        if (header.IsShown)
        {
            Show(
                new VideoFrame(_decoder.Picture!, header.Width, header.Height, 8, ChromaFormat.Yuv420, null)
                {
                    Time = TimeOf(packet.Time),
                    Duration = TimeOf(packet.Duration),
                    IsKey = header.IsKey,
                }
            );
        }

        return true;
    }

    private protected override void Forget() => _decoder.Forget();
}
