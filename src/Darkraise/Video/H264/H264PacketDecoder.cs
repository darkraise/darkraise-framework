using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Video.H264;

/// <summary>Decodes the packets of a track of H.264.</summary>
internal sealed class H264PacketDecoder : VideoPacketDecoder
{
    private readonly H264Decoder _decoder;

    // How many bytes the length before a unit has; 0 when units stand behind start codes.
    private readonly int _lengthSize;
    private bool _hasShown;

    internal H264PacketDecoder(MediaTrack track, VideoDecodeOptions options)
        : base("H.264", track, options)
    {
        _decoder = new H264Decoder(options.Limits, options.ThreadCount, Show);
        ReadOnlySpan<byte> config = track.CodecData.Span;
        _lengthSize = config.Length > 0 && config[0] == 1 ? H264Config.LengthSizeOf(config) : 0;
        if (_lengthSize == 0)
            return;
        foreach (byte[] set in H264Config.SetsOf(config))
            _decoder.Decode(set);
    }

    private protected override bool TryDecodeNext(in MediaPacket packet)
    {
        ReadOnlySpan<byte> data = packet.Data.Span;
        _decoder.BeginPacket(TimeOf(packet.Time), TimeOf(packet.Duration));
        try
        {
            List<Range> units =
                (_lengthSize == 0 ? NalUnits.Find(data) : NalUnits.Split(data, _lengthSize))
                ?? throw new MalformedFileException("The units of a packet of H.264 do not fit into it.");
            foreach (Range unit in units)
                _decoder.Decode(data[unit]);
            _decoder.EndPicture();
            return !_decoder.NeedsOthers;
        }
        catch (FileFormatException error)
            when (error is MalformedFileException || (error is UnsupportedFormatException && _hasShown))
        {
            // What was supported before and is not now is damaged.
            _decoder.BeginAnew();
            return false;
        }
    }

    private protected override void FinishLast()
    {
        try
        {
            _decoder.Finish();
        }
        catch (MalformedFileException)
        {
            _decoder.BeginAnew();
        }
    }

    private protected override void Forget() => _decoder.Forget();

    private void Show(H264Frame frame, H264Sequence sequence)
    {
        _hasShown = true;
        Show(MakeFrame(frame, sequence));
    }

    internal static VideoFrame MakeFrame(H264Frame frame, H264Sequence sequence) =>
        new(
            frame.Samples!,
            sequence.Width,
            sequence.Height,
            sequence.Depth,
            sequence.Chroma switch
            {
                0 => ChromaFormat.Monochrome,
                1 => ChromaFormat.Yuv420,
                2 => ChromaFormat.Yuv422,
                _ => ChromaFormat.Yuv444,
            },
            sequence.Color
        )
        {
            CropLeft = sequence.CropLeft,
            CropTop = sequence.CropTop,
            Time = frame.Time,
            Duration = frame.Duration,
            IsKey = frame.IsKey,
        };
}
