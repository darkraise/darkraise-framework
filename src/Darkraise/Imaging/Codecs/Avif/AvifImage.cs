// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/read.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Darkraise.Imaging.Codecs.Avif.Container;
using Darkraise.Imaging.Codecs.Heif;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Codecs.Avif;

// What one decode call reads from an AVIF file: the source libavif's AVIF_DECODER_SOURCE_AUTO chooses (major brand
// avis the track, avif the primary item, any other the track when there is an AV1 one, else the item), its frames and
// their planes. Every plane is charged to the call's budget.
internal sealed class AvifImage
{
    public const string FormatId = "avif";
    private const string ColourUnspecified = "heif.colour-unspecified";
    private const string MetadataIgnored = "avif.metadata-ignored";

    private readonly IByteSource _source;
    private readonly HeifDecodeBudget _budget;
    private readonly bool _applyFilmGrain;
    private readonly TrackStream? _colourStream;
    private readonly TrackStream? _alphaStream;
    private long _inputBytes;
    private ImageInfo? _trackInfo;
    private CicpColour? _trackColour;
    private HeifTransforms? _trackTransforms;

    // A track's clean aperture and orientation from its sample entry, once Identify or DecodeFrames has read them.
    internal HeifTransforms? TrackTransforms => _trackTransforms;
    private SizeI _trackSize;

    private AvifImage(
        IByteSource source,
        HeifDecodeBudget budget,
        bool applyFilmGrain,
        HeifImageDescription? description,
        AvifDecodeTrack? colour,
        AvifDecodeTrack? alpha
    )
    {
        _source = source;
        _budget = budget;
        _applyFilmGrain = applyFilmGrain;
        Description = description;
        Colour = colour;
        Alpha = alpha;
        _colourStream = colour is null ? null : new TrackStream(colour);
        _alphaStream = alpha is null ? null : new TrackStream(alpha);
        if (description is not null)
        {
            Composer = new HeifImageComposer(FormatId, description, new Av1ItemDecoder(applyFilmGrain), budget);
        }
    }

    // The item source's description and composer; null for a track.
    public HeifImageDescription? Description { get; }

    public HeifImageComposer? Composer { get; }

    // The track source's colour and alpha tracks; null for an item.
    public AvifDecodeTrack? Colour { get; }

    public AvifDecodeTrack? Alpha { get; }

    // A track delivered as an animation: every sample of the colour and alpha tracks is a sync sample.
    public bool Animated => Colour is not null;

    public int FrameCount => Animated ? (int)Colour!.Samples.SampleCount : 1;

    public static AvifImage Open(
        IByteSource source,
        HeifDecodeBudget budget,
        bool applyFilmGrain,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(budget);
        var reader = IsoBmffReader.Open(source, budget.ContainerLimits, cancellationToken);
        IReadOnlyList<IsoBox> top = reader.TopLevel();
        IsoBox ftyp = top.FirstOrDefault(b => b.TypeName == "ftyp");
        if (ftyp.TypeName != "ftyp")
        {
            throw new MalformedFileException("The file has no box 'ftyp'.");
        }

        byte[] brands = reader.ReadPayload(ftyp);
        if (brands.Length < 4)
        {
            throw new MalformedFileException($"box 'ftyp' at {ftyp.Offset} holds no major brand.");
        }

        string major = IsoBmffReader.TypeNameOf(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(brands));
        IsoBox moov = top.FirstOrDefault(b => b.TypeName == "moov");
        (AvifDecodeTrack Colour, AvifDecodeTrack? Alpha)? tracks =
            moov.TypeName == "moov" ? AvifTrackReader.Choose(AvifTrackReader.Read(reader, moov, budget.Limits)) : null;
        if (major == "avif" || tracks is not { } chosen)
        {
            return Items(source, budget, applyFilmGrain, cancellationToken);
        }

        if (chosen.Colour.Samples.SampleCount > budget.Limits.MaxFrames)
        {
            throw new ImageLimitExceededException(
                $"The image sequence has {chosen.Colour.Samples.SampleCount} frames; the limit is {budget.Limits.MaxFrames}."
            );
        }

        if (chosen.Alpha is { } alphaTrack && alphaTrack.Samples.SampleCount < chosen.Colour.Samples.SampleCount)
        {
            throw new MalformedFileException(
                $"alpha track {alphaTrack.Id} has {alphaTrack.Samples.SampleCount} samples, colour track {chosen.Colour.Id} {chosen.Colour.Samples.SampleCount}."
            );
        }

        return new AvifImage(source, budget, applyFilmGrain, null, chosen.Colour, chosen.Alpha);
    }

    private static AvifImage Items(
        IByteSource source,
        HeifDecodeBudget budget,
        bool applyFilmGrain,
        CancellationToken cancellationToken
    )
    {
        RefuseForeignPrimary(source, budget, cancellationToken);
        HeifImageDescription description = HeifImageReader.Read(
            source,
            budget,
            AvifReader.UnderstoodProperties,
            cancellationToken
        );
        AvifReader.Validate(description.Primary);
        if (description.Alpha is { } alpha)
        {
            AvifReader.Validate(alpha.Image);
        }

        return new AvifImage(source, budget, applyFilmGrain, description, null, null);
    }

    // D9: a primary item of another codec (hvc1 in a file that also names avif) is unsupported, which the layer would
    // otherwise report as malformed when the item lacks its own configuration property.
    private static void RefuseForeignPrimary(IByteSource source, HeifDecodeBudget budget, CancellationToken cancellationToken)
    {
        var reader = IsoBmffReader.Open(source, budget.ContainerLimits, cancellationToken);
        IsoBox meta = reader.TopLevel().FirstOrDefault(b => b.TypeName == "meta");
        if (meta.TypeName != "meta")
        {
            return;
        }

        HeifMeta model = HeifMeta.Read(reader, meta);
        if (model.Find(model.PrimaryItemId) is { Type: not ("av01" or "grid" or "iden") } primary)
        {
            throw new UnsupportedFormatException(
                $"primary item {primary.Id} is of type '{primary.Type}'; the AVIF codec decodes 'av01', 'grid' and 'iden' items."
            );
        }
    }

    public ImageInfo Identify(CancellationToken cancellationToken)
    {
        if (Composer is not null)
        {
            return Composer.Identify(cancellationToken);
        }

        return TrackInfo(cancellationToken);
    }

    // The frames from request.Frame on, each into the sink's pixel sink for it.
    public ImageInfo DecodeFrames(DecodeRequest request, IFrameSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sink);
        if (request.Frame < 0 || request.Frame >= FrameCount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Frame,
                $"The AVIF image has {FrameCount} frame(s); frame {request.Frame} does not exist."
            );
        }

        if (Composer is not null)
        {
            AvifCheckpoints.Check(AvifCheckpoint.Frame, 0, cancellationToken);
            IPixelSink? pixels = sink.BeginFrame(0, TimeSpan.Zero);
            if (pixels is null)
            {
                return Identify(cancellationToken);
            }

            return Composer.Compose(request, pixels, cancellationToken);
        }

        ImageInfo info = TrackInfo(cancellationToken);
        for (int index = request.Frame; index < FrameCount; index++)
        {
            AvifCheckpoints.Check(AvifCheckpoint.Frame, index, cancellationToken);
            IPixelSink? pixels = sink.BeginFrame(index, info.Animation?.FrameDelays[index] ?? TimeSpan.Zero);
            if (pixels is null)
            {
                break;
            }

            (YuvPlanes colour, YuvPlanes? alpha) = TrackPlanes(index, cancellationToken);
            try
            {
                if (
                    colour.Width != _trackSize.Width
                    || colour.Height != _trackSize.Height
                    || YuvToRgb.OutputFormat(colour.Layout, colour.LumaDepth, alpha is not null) != info.PixelFormat
                )
                {
                    throw new MalformedFileException(
                        $"frame {index} is {colour.Width}x{colour.Height} {colour.Layout} {colour.LumaDepth}-bit, unlike frame 0."
                    );
                }

                YuvToRgb.Convert(
                    colour,
                    alpha,
                    Colour!.PremultipliedById != 0 && Colour.PremultipliedById == Alpha?.Id,
                    _trackColour!,
                    _trackTransforms!,
                    request.Region,
                    Colour.IccProfile,
                    pixels,
                    cancellationToken
                );
            }
            finally
            {
                Release(colour);
                if (alpha is not null)
                {
                    Release(alpha);
                }
            }
        }

        return info;
    }

    // A track frame's colour and alpha planes, charged to the budget: the caller releases them.
    public (YuvPlanes Colour, YuvPlanes? Alpha) TrackPlanes(int index, CancellationToken cancellationToken)
    {
        if (Colour is null)
        {
            throw new InvalidOperationException("The image's source is an item.");
        }

        YuvPlanes colour = DecodeFrame(_colourStream!, index, cancellationToken);
        return (colour, _alphaStream is null ? null : DecodeFrame(_alphaStream, index, cancellationToken));
    }

    // A frame may need those before it, up to a sync sample.
    private YuvPlanes DecodeFrame(TrackStream stream, int index, CancellationToken cancellationToken)
    {
        if (stream.Next != index)
        {
            int first = index;
            while (first > 0 && !stream.Track.Samples.Sample(first).IsSync)
                first--;
            if (stream.Next < first || stream.Next > index)
            {
                stream.Decoder?.Finish();
                (stream.Decoder, stream.Next) = (null, first);
            }
        }

        stream.Decoder ??= new Av1StreamDecoder(0, _applyFilmGrain, _budget);
        while (true)
        {
            YuvPlanes planes = DecodeSample(stream.Decoder, stream.Track, stream.Next++, cancellationToken);
            if (stream.Next > index)
                return planes;
            Release(planes);
        }
    }

    // A track being decoded, and the sample its decoder is ready for.
    private sealed class TrackStream(AvifDecodeTrack track)
    {
        public AvifDecodeTrack Track { get; } = track;

        public Av1StreamDecoder? Decoder { get; set; }

        public int Next { get; set; }
    }

    public void Release(YuvPlanes planes)
    {
        ArgumentNullException.ThrowIfNull(planes);
        _budget.Release(planes.Y);
        if (planes.U is not null)
        {
            _budget.Release(planes.U);
        }

        if (planes.V is not null)
        {
            _budget.Release(planes.V);
        }
    }

    private ImageInfo TrackInfo(CancellationToken cancellationToken)
    {
        if (_trackInfo is not null)
        {
            return _trackInfo;
        }

        AvifDecodeTrack colourTrack = Colour!;
        YuvHeader header = SampleHeader(colourTrack, cancellationToken);
        YuvHeader? alpha = Alpha is { } alphaTrack ? SampleHeader(alphaTrack, cancellationToken) : null;
        if (alpha is not null && alpha.LumaDepth != header.LumaDepth)
        {
            throw new UnsupportedFormatException(
                $"alpha track {Alpha!.Id} is {alpha.LumaDepth}-bit, colour track {colourTrack.Id} {header.LumaDepth}-bit; alpha of another depth is not supported."
            );
        }

        var warnings = new List<DecodeWarning>();
        if (colourTrack.Nclx is { } nclx)
        {
            _trackColour = nclx;
        }
        else if (header.BitstreamColour is { } bitstream)
        {
            _trackColour = bitstream with { FullRange = header.FullRange };
        }
        else
        {
            _trackColour = new CicpColour(2, 2, 6, header.FullRange);
            warnings.Add(
                new DecodeWarning(
                    ColourUnspecified,
                    "Neither a colr box nor the coded image describes the colour: decoded with matrix BT.601, primaries and transfer unspecified."
                )
            );
        }

        (byte[]? exif, byte[]? xmp) = TrackMetadata(colourTrack.IccProfile?.LongLength ?? 0, warnings, cancellationToken);
        AnimationInfo? animation = null;
        if (Animated)
        {
            var delays = new TimeSpan[FrameCount];
            for (int i = 0; i < delays.Length; i++)
            {
                delays[i] = Delay(colourTrack.Samples.Sample(i).Duration, colourTrack.Samples.Timescale);
            }

            animation = new AnimationInfo { LoopCount = LoopCount(colourTrack.RepetitionCount), FrameDelays = delays };
        }

        _trackSize = new SizeI(header.Width, header.Height);
        _trackTransforms = new HeifTransforms(
            colourTrack.Clap is { } clap ? HeifTransformReader.CleanAperture(colourTrack.Id, clap, _trackSize) : null,
            HeifTransformReader.Orientation(colourTrack.IrotQuarterTurns, colourTrack.ImirAxis)
        );
        RectI crop = _trackTransforms.CleanAperture ?? new RectI(0, 0, header.Width, header.Height);
        _trackInfo = new ImageInfo
        {
            FormatId = FormatId,
            Width = crop.Width,
            Height = crop.Height,
            Orientation = _trackTransforms.Orientation,
            PixelFormat = YuvToRgb.OutputFormat(header.Layout, header.LumaDepth, alpha is not null),
            BitsPerSample = header.LumaDepth,
            FrameCount = FrameCount,
            Animation = animation,
            Cicp = _trackColour,
            IccProfile = colourTrack.IccProfile,
            Exif = exif,
            Xmp = xmp,
            Warnings = warnings,
        };
        return _trackInfo;
    }

    // The meta box beside the tracks, whose primary item stands for the sequence, holds its EXIF and XMP. The frames
    // decode without it, so one that is damaged, or uses what the reader does not support, costs the metadata alone.
    private (byte[]? Exif, byte[]? Xmp) TrackMetadata(
        long profileBytes,
        List<DecodeWarning> warnings,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return HeifImageReader.ReadExifAndXmp(_source, _budget, profileBytes, cancellationToken);
        }
        catch (FileFormatException damage) when (damage is MalformedFileException or UnsupportedFormatException)
        {
            warnings.Add(new DecodeWarning(MetadataIgnored, $"The EXIF and XMP of the sequence were left out: {damage.Message}"));
            return default;
        }
    }

    // libavif's repetition count as AnimationInfo's plays: infinite is 0 (forever), unknown (no edts) plays once.
    internal static int LoopCount(int repetitionCount) =>
        repetitionCount switch
        {
            AvifRepetition.Infinite => 0,
            AvifRepetition.Unknown => 1,
            int.MaxValue => 0,
            _ => repetitionCount + 1,
        };

    // A sample duration in the media timescale as a delay, rounded to the nearest tick; zero without a timescale.
    internal static TimeSpan Delay(long duration, uint timescale) =>
        timescale == 0
            ? TimeSpan.Zero
            : TimeSpan.FromTicks((long)((((Int128)duration * TimeSpan.TicksPerSecond) + (timescale / 2)) / timescale));

    private YuvHeader SampleHeader(AvifDecodeTrack track, CancellationToken cancellationToken)
    {
        AvifReader.ReadAv1C(track.Configuration);
        (byte[] buffer, int length) = ReadSample(track, 0, cancellationToken);
        try
        {
            var decoder = new Av1Decoder(0) { Limits = _budget.Limits };
            return Av1StreamDecoder.Header(decoder, buffer.AsSpan(0, length), _budget.Limits);
        }
        finally
        {
            CodecBuffers.Return(buffer);
        }
    }

    private YuvPlanes DecodeSample(Av1StreamDecoder stream, AvifDecodeTrack track, int index, CancellationToken cancellationToken)
    {
        (byte[] buffer, int length) = ReadSample(track, index, cancellationToken);
        try
        {
            return stream.DecodeUnit(buffer.AsMemory(0, length), cancellationToken);
        }
        finally
        {
            CodecBuffers.Return(buffer);
        }
    }

    // A sample's bytes in a rented buffer: one sample under MaxItemBytes, all read in the call under MaxInputBytes.
    private (byte[] Buffer, int Length) ReadSample(AvifDecodeTrack track, int index, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsoSample sample = track.Samples.Sample(index);
        DecodeLimits limits = _budget.Limits;
        if (sample.Size > limits.MaxItemBytes)
        {
            throw new ImageLimitExceededException(
                $"track {track.Id}'s sample {index} declares {sample.Size} bytes, over the MaxItemBytes cap of {limits.MaxItemBytes}."
            );
        }

        if (sample.Size > limits.MaxInputBytes - _inputBytes)
        {
            throw new ImageLimitExceededException(
                $"track {track.Id}'s sample {index} brings the bytes read to {_inputBytes + sample.Size}, over the MaxInputBytes cap of {limits.MaxInputBytes}."
            );
        }

        if (sample.Offset < 0 || sample.Size > _source.Length - sample.Offset)
        {
            throw new MalformedFileException(
                $"track {track.Id}'s sample {index} at {sample.Offset} declares {sample.Size} bytes, past the end of the file."
            );
        }

        _inputBytes += sample.Size;
        int length = (int)sample.Size;
        byte[] buffer = CodecBuffers.Rent(Math.Max(1, length));
        if (_source.ReadAt(sample.Offset, buffer.AsSpan(0, length)) != length)
        {
            CodecBuffers.Return(buffer);
            throw new MalformedFileException($"track {track.Id}'s sample {index} at {sample.Offset} is cut short.");
        }

        return (buffer, length);
    }
}
