using System.Globalization;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Serving;

/// <summary>
/// Decodes a source once and writes up to 16 resized, upright, colour-converted and re-encoded outputs under a memory
/// budget.
/// </summary>
public static class ImageServer
{
    /// <summary>Serves <paramref name="source"/> as the outputs of <paramref name="request"/>.</summary>
    /// <param name="source">The source image's bytes.</param>
    /// <param name="request">The outputs and the limits of the serve.</param>
    /// <param name="codecs">The codecs to decode and encode with, or null for <see cref="CodecRegistry.CreateDefault"/>.</param>
    /// <param name="cancellationToken">Cancels the serve; no destination is written once it is observed before the write step.</param>
    /// <returns>What was read and written.</returns>
    /// <exception cref="ArgumentException">The request is invalid; the source has not been read.</exception>
    /// <exception cref="ImageLimitExceededException">A header cap, a format's largest side or the memory budget is exceeded.</exception>
    /// <exception cref="UnsupportedFormatException">The source is not a format the registry decodes.</exception>
    /// <exception cref="CodecUnavailableException">The source's format has no codec available here.</exception>
    /// <exception cref="OperationCanceledException">The token was cancelled.</exception>
    public static ServeResult Serve(
        IByteSource source,
        ServeRequest request,
        CodecRegistry? codecs = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        codecs ??= CodecRegistry.CreateDefault();
        DecodedOutputs decoded = DecodeOutputs(source, request, codecs, cancellationToken);
        var streams = new CappedBufferStream?[decoded.Chains.Count];
        try
        {
            var served = new ServedImage[streams.Length];
            var blocks = new ImageMetadata(
                decoded.Source.IccProfile,
                decoded.Source.Exif,
                decoded.Source.Xmp,
                decoded.Source.Iptc
            );
            for (int index = 0; index < streams.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                OutputChain chain = decoded.Chains[index];
                ServeOutput output = request.Outputs[index];
                if (decoded.Animated[index] is { } animated)
                {
                    animated.Finish(cancellationToken);
                    streams[index] = animated.Stream;
                    served[index] = Served(
                        chain,
                        output,
                        animated.Stream,
                        animated.FramesKept,
                        Dropped(decoded, animated),
                        animated.Warnings
                    );
                    continue;
                }

                var stream = new CappedBufferStream(decoded.Reservation.EncodedCap(index), $"{index}");
                streams[index] = stream;
                (ImageMetadata kept, IReadOnlyList<MetadataWarning> warnings) = OutputEncoder.Metadata(
                    blocks,
                    output.Metadata,
                    chain.Plan.Encoder
                );
                EncodeStill(codecs, chain, output, kept, stream, cancellationToken);
                int? dropped = decoded.Source.Animation is null ? 0 : decoded.Source.FrameCount - 1;
                served[index] = Served(chain, output, stream, 1, dropped, warnings);
            }

            cancellationToken.ThrowIfCancellationRequested();
            for (int index = 0; index < streams.Length; index++)
                streams[index]!.WriteTo(request.Outputs[index].Destination);
            return new ServeResult(decoded.Source, decoded.DecodedSize, served);
        }
        finally
        {
            foreach (CappedBufferStream? stream in streams)
                stream?.Dispose();
            foreach (AnimatedOutput? animated in decoded.Animated)
                animated?.Dispose();
            foreach (OutputChain chain in decoded.Chains)
                chain.Dispose();
        }
    }

    // Encodes the chain's frame as a one-frame file into stream, through the registry.
    internal static void EncodeStill(
        CodecRegistry codecs,
        OutputChain chain,
        ServeOutput output,
        ImageMetadata kept,
        Stream stream,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        using PixelBuffer frame = chain.TakeFrame();
        PixelBuffer encoded = OutputEncoder.Prepare(frame, chain.Plan.Encoder, output);
        if (!ReferenceEquals(encoded, frame))
            ServingTestSeams.BufferCreated(encoded);
        try
        {
            chain.Plan.EncodeFormat = encoded.Format;
            codecs.Encode(
                output.FormatId,
                [new EncodeFrame(encoded)],
                stream,
                OutputEncoder.Options(output, kept, loopCount: null),
                cancellationToken
            );
        }
        finally
        {
            if (!ReferenceEquals(encoded, frame))
                encoded.Dispose();
        }
    }

    private static ServedImage Served(
        OutputChain chain,
        ServeOutput output,
        Stream stream,
        int frames,
        int? dropped,
        IReadOnlyList<MetadataWarning> warnings
    ) =>
        new(
            chain.Plan.TargetSize,
            output.FormatId,
            FrameCount: frames,
            BytesWritten: stream.Length,
            DroppedFrames: dropped,
            chain.Outcome,
            chain.IgnoredProfileReason,
            chain.LinearLightApplied,
            warnings
        );

    // The source's frames past the kept ones: none when the decode ran out of frames first, unknown when it was stopped
    // and the source does not say how many it has.
    private static int? Dropped(DecodedOutputs decoded, AnimatedOutput animated)
    {
        if (!decoded.StoppedAtFrameLimit)
            return 0;
        return decoded.Source.FrameCount is { } count ? Math.Max(0, count - animated.FramesKept) : null;
    }

    // Validates, identifies, plans, reserves and decodes once through one chain per output; the chains hold the frame.
    internal static DecodedOutputs DecodeOutputs(
        IByteSource source,
        ServeRequest request,
        CodecRegistry codecs,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        ServeValidation.Validate(request, codecs);
        cancellationToken.ThrowIfCancellationRequested();

        // Identify runs before the budget exists, so the metadata it may read is capped at the budget itself.
        DecodeLimits identifyLimits = request.Limits with
        {
            MaxMetadataBytes = Math.Min(request.Limits.MaxMetadataBytes, request.MemoryBudget),
        };
        ImageInfo info = codecs.Identify(source, identifyLimits, request.ExtensionHint, cancellationToken);
        // Some codecs check the declared size only when they decode; refusing here allocates nothing for a bomb.
        request.Limits.CheckImage(info.Width, info.Height);
        ServePlan plan = ServePlanner.Plan(info, request, codecs);
        BudgetReservation reservation = ServeBudget.Reserve(plan, info, source.Length, request);
        cancellationToken.ThrowIfCancellationRequested();

        IImageCodec decoder = codecs.ResolveDecoder(source, identifyLimits, frame: 0, request.ExtensionHint);
        (long share, long limit) = ServingDecoderTable.For(info.FormatId, decoder).Share(reservation.DecoderShare);
        bool lowered = limit < request.Limits.MaxDecompressedBytes;
        var profiles = new SourceProfile(ColorConversionOptions.Default.Limits, cancellationToken);
        var chains = new OutputChain[plan.Outputs.Count];
        for (int index = 0; index < chains.Length; index++)
        {
            OutputPlan output = plan.Outputs[index];
            chains[index] = new OutputChain(output, request.Outputs[index], plan.Orientation, profiles, cancellationToken);
        }

        var animated = new AnimatedOutput?[chains.Length];
        var decode = new DecodeRequest
        {
            TargetSize = plan.TargetSize,
            Limits = lowered ? request.Limits with { MaxDecompressedBytes = limit } : request.Limits,
        };
        try
        {
            var sourceBlocks = new ImageMetadata(info.IccProfile, info.Exif, info.Xmp, info.Iptc);
            for (int index = 0; index < chains.Length; index++)
            {
                if (plan.Outputs[index].Animated)
                {
                    animated[index] = new AnimatedOutput(
                        codecs,
                        chains[index],
                        request.Outputs[index],
                        sourceBlocks,
                        info.Animation!.LoopCount,
                        reservation.EncodedCap(index)
                    );
                }
            }

            FanOutFrameSink? frames = animated.Any(output => output is not null)
                ? new FanOutFrameSink(chains, [.. animated.OfType<AnimatedOutput>()], request.MaxOutputFrames, cancellationToken)
                : null;
            var fanOut = new FanOutSink(chains, cancellationToken);
            ImageInfo decodedInfo;
            try
            {
                decodedInfo = frames is null
                    ? codecs.Decode(source, decode, fanOut, request.ExtensionHint, cancellationToken)
                    : codecs.DecodeFrames(source, decode, frames, request.ExtensionHint, cancellationToken);
            }
            catch (Exception) when ((frames?.Fault ?? fanOut.Fault) is { } fault)
            {
                fault.Throw();
                throw;
            }
            catch (ImageLimitExceededException refusal) when (lowered && NamesLimit(refusal.Message, limit))
            {
                string work = limit == share ? "" : $" ({limit} units of decoding)";
                throw new ImageLimitExceededException(
                    $"The decoder needs more than its share of {share} bytes{work}: the memory budget is {request.MemoryBudget} bytes and Serving reserved {reservation.Total}."
                );
            }

            // A codec that caught what a chain threw and returned has not decoded the image.
            (frames?.Fault ?? fanOut.Fault)?.Throw();
            SizeI decoded =
                (frames is null ? fanOut.DecodedSize : frames.DecodedSize)
                ?? throw new CodecFaultException(
                    info.FormatId,
                    new InvalidOperationException("The codec returned without delivering an image.")
                );
            return new DecodedOutputs(decoded, chains, decodedInfo, reservation)
            {
                Animated = animated,
                StoppedAtFrameLimit = frames?.Stopped ?? false,
            };
        }
        catch
        {
            foreach (AnimatedOutput? output in animated)
                output?.Dispose();
            foreach (OutputChain chain in chains)
                chain.Dispose();
            throw;
        }
    }

    // A codec names the limit it refused against ("…; the limit is N."), so a refusal that names the one a serve
    // set is the lowered MaxDecompressedBytes; any other cap of the caller's keeps the codec's own message.
    private static bool NamesLimit(string message, long limit)
    {
        string number = limit.ToString(CultureInfo.InvariantCulture);
        for (
            int at = message.IndexOf(number, StringComparison.Ordinal);
            at >= 0;
            at = message.IndexOf(number, at + 1, StringComparison.Ordinal)
        )
        {
            bool digitBefore = at > 0 && char.IsAsciiDigit(message[at - 1]);
            int end = at + number.Length;
            bool digitAfter = end < message.Length && char.IsAsciiDigit(message[end]);
            if (!digitBefore && !digitAfter)
                return true;
        }

        return false;
    }
}

internal sealed record DecodedOutputs(
    SizeI DecodedSize,
    IReadOnlyList<OutputChain> Chains,
    ImageInfo Source,
    BudgetReservation Reservation
)
{
    // One entry per output: its encode in progress when it animates, else null.
    public IReadOnlyList<AnimatedOutput?> Animated { get; init; } = new AnimatedOutput?[Chains.Count];

    // Whether the decode was ended at MaxOutputFrames rather than by the source running out of frames.
    public bool StoppedAtFrameLimit { get; init; }
}
