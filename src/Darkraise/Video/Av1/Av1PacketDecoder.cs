using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Media;

namespace Darkraise.Video.Av1;

/// <summary>Decodes the packets of a track of AV1 with the decoder of AVIF pictures.</summary>
internal sealed class Av1PacketDecoder : VideoPacketDecoder
{
    // The bytes before the headers in the data of a track (av1C).
    private const int ConfigurationLength = 4;

    // Every plane is one array, also when its sides are rounded up.
    private const long MostPixels = 2_000_000_000;

    private readonly MediaTrack _track;
    private Av1Decoder? _decoder;
    private bool _hasShown;

    internal Av1PacketDecoder(MediaTrack track, VideoDecodeOptions options)
        : base("AV1", track, options)
    {
        _track = track;
    }

    private protected override bool TryDecodeNext(in MediaPacket packet)
    {
        if (!MemoryMarshal.TryGetArray(packet.Data, out ArraySegment<byte> bytes))
            bytes = packet.Data.ToArray();
        _decoder ??= Begin();
        IReadOnlyList<Av1DecodedFrame> shown;
        try
        {
            shown = _decoder.Decode(bytes.Array!, bytes.Offset, bytes.Count, CancellationToken.None);
        }
        catch (FileFormatException error)
            when (error is MalformedFileException || (error is UnsupportedFormatException && _hasShown))
        {
            // What was supported before and is not now is damaged.
            Forget();
            return false;
        }

        foreach (Av1DecodedFrame frame in shown)
            Show(frame, packet);
        _hasShown |= shown.Count > 0;
        return true;
    }

    private protected override void Forget() => _decoder = null;

    // A track may tell what holds for all its packets only once.
    private Av1Decoder Begin()
    {
        var decoder = new Av1Decoder
        {
            Limits = new DecodeLimits { MaxPixels = Math.Min(Options.Limits.MaxPixels, MostPixels) },
            IsVideo = true,
            Threads = Options.ThreadCount,
        };
        if (_track.CodecData.Length > ConfigurationLength)
        {
            try
            {
                decoder.ReadSequence(_track.CodecData.Span[ConfigurationLength..]);
            }
            catch (FileFormatException)
            {
                // The packets tell it too, or none of them can be decoded.
            }
        }

        return decoder;
    }

    private void Show(Av1DecodedFrame shown, in MediaPacket packet)
    {
        Av1Picture picture = shown.WithFilmGrain(CancellationToken.None);
        SequenceHeader sequence = shown.Sequence;
        Av1Plane[] planes = picture is { U: { } u, V: { } v } ? [picture.Y, u, v] : [picture.Y];
        var samples = new Picture<ushort>([.. planes.Select(p => (p.Width, p.Height))], [.. planes.Select(p => p.Samples)]);
        Show(
            new VideoFrame(
                samples,
                picture.Y.Width,
                picture.Y.Height,
                sequence.BitDepth,
                ChromaOf(picture.Layout),
                ColorOf(sequence)
            )
            {
                Time = TimeOf(packet.Time),
                Duration = TimeOf(packet.Duration),
                IsKey = shown.Header.FrameType == FrameType.Key,
            }
        );
    }

    private static CicpColour? ColorOf(SequenceHeader sequence) =>
        sequence.ColorDescriptionPresent
            ? new CicpColour(
                sequence.ColorPrimaries,
                sequence.TransferCharacteristics,
                sequence.MatrixCoefficients,
                sequence.ColorRange
            )
        : sequence.ColorRange ? new CicpColour(2, 2, 2, true)
        : null;

    private static ChromaFormat ChromaOf(Av1ChromaLayout layout) =>
        layout switch
        {
            Av1ChromaLayout.Mono => ChromaFormat.Monochrome,
            Av1ChromaLayout.Y420 => ChromaFormat.Yuv420,
            Av1ChromaLayout.Y422 => ChromaFormat.Yuv422,
            _ => ChromaFormat.Yuv444,
        };
}
