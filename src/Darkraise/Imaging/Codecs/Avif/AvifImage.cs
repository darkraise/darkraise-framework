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
// their planes. A track whose samples are not all sync samples is decision 1's still: the primary item, else the
// track's first sample, with warning avif.inter-sequence. Every plane is charged to the call's budget.
internal sealed class AvifImage
{
    public const string FormatId = "avif";
    public const string InterSequence = "avif.inter-sequence";
    private const string ColourUnspecified = "heif.colour-unspecified";

    private static readonly DecodeWarning InterWarning = new(
        InterSequence,
        "The image sequence codes frames as inter frames, which are not decoded: decoded as a still."
    );

    private readonly IByteSource _source;
    private readonly HeifDecodeBudget _budget;
    private readonly bool _applyFilmGrain;
    private readonly IReadOnlyList<DecodeWarning> _warnings;
    private Av1StreamDecoder? _colourStream;
    private Av1StreamDecoder? _alphaStream;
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
        AvifDecodeTrack? alpha,
        bool animated,
        IReadOnlyList<DecodeWarning> warnings
    )
    {
        _source = source;
        _budget = budget;
        _applyFilmGrain = applyFilmGrain;
        Description = description;
        Colour = colour;
        Alpha = alpha;
        Animated = animated;
        _warnings = warnings;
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
    public bool Animated { get; }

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
        bool hasMeta = top.Any(b => b.TypeName == "meta");
        (AvifDecodeTrack Colour, AvifDecodeTrack? Alpha)? tracks =
            moov.TypeName == "moov" ? AvifTrackReader.Choose(AvifTrackReader.Read(reader, moov, budget.Limits)) : null;
        if (major == "avif" || tracks is not { } chosen)
        {
            return Items(source, budget, applyFilmGrain, [], cancellationToken);
        }

        bool sync = AllSync(chosen.Colour) && (chosen.Alpha is null || AllSync(chosen.Alpha));
        if (!sync && hasMeta)
        {
            return Items(source, budget, applyFilmGrain, [InterWarning], cancellationToken);
        }

        if (sync && chosen.Colour.Samples.SampleCount > budget.Limits.MaxFrames)
        {
            throw new ImageLimitExceededException(
                $"The image sequence has {chosen.Colour.Samples.SampleCount} frames; the limit is {budget.Limits.MaxFrames}."
            );
        }

        if (chosen.Alpha is { } alphaTrack && alphaTrack.Samples.SampleCount < (sync ? chosen.Colour.Samples.SampleCount : 1))
        {
            throw new MalformedFileException(
                $"alpha track {alphaTrack.Id} has {alphaTrack.Samples.SampleCount} samples, colour track {chosen.Colour.Id} {chosen.Colour.Samples.SampleCount}."
            );
        }

        return new AvifImage(source, budget, applyFilmGrain, null, chosen.Colour, chosen.Alpha, sync, sync ? [] : [InterWarning]);
    }

    private static AvifImage Items(
        IByteSource source,
        HeifDecodeBudget budget,
        bool applyFilmGrain,
        IReadOnlyList<DecodeWarning> warnings,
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

        return new AvifImage(source, budget, applyFilmGrain, description, null, null, false, warnings);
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

    private static bool AllSync(AvifDecodeTrack track) => track.Samples.AllSync();

    public ImageInfo Identify(CancellationToken cancellationToken)
    {
        if (Composer is not null)
        {
            ImageInfo info = Composer.Identify(cancellationToken);
            return info with { Warnings = [.. info.Warnings, .. _warnings] };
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

            ImageInfo composed = Composer.Compose(request, pixels, cancellationToken);
            return composed with { Warnings = [.. composed.Warnings, .. _warnings] };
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

        _colourStream ??= new Av1StreamDecoder(0, _applyFilmGrain, _budget);
        YuvPlanes colour = DecodeSample(_colourStream, Colour, index, cancellationToken);
        if (Alpha is null)
        {
            return (colour, null);
        }

        _alphaStream ??= new Av1StreamDecoder(0, _applyFilmGrain, _budget);
        return (colour, DecodeSample(_alphaStream, Alpha, index, cancellationToken));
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

        warnings.AddRange(_warnings);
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
            Warnings = warnings,
        };
        return _trackInfo;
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
