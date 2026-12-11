using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Color;

/// <summary>Decodes that convert the image to a colour profile. A plain decode never converts colour.</summary>
public static class CodecRegistryColorExtensions
{
    /// <summary>
    /// Decodes one frame of <paramref name="source"/> through a <see cref="ColorConvertingSink"/> into a new buffer in
    /// <paramref name="target"/>.
    /// </summary>
    /// <param name="registry">The registry that decodes.</param>
    /// <param name="source">The encoded image.</param>
    /// <param name="target">The profile to convert to.</param>
    /// <param name="request">The frame, region, target size and limits; the whole of frame 0 when null.</param>
    /// <param name="options">The intent, target format and profile handling; the defaults when null.</param>
    /// <param name="extensionHint">The file extension with its dot, if known.</param>
    /// <param name="cancellationToken">Cancels the decode and the conversion.</param>
    /// <returns>
    /// The buffer, which the caller owns, in the target format, carrying the image's orientation and the target's
    /// profile (none for sRGB).
    /// </returns>
    /// <exception cref="FileFormatException">
    /// What <see cref="CodecRegistry.Decode"/> throws for the source, or <see cref="ColorConvertingSink.Begin"/> for
    /// its format and profile.
    /// </exception>
    public static PixelBuffer DecodeToProfile(
        this CodecRegistry registry,
        IByteSource source,
        ColorProfile target,
        DecodeRequest? request = null,
        ColorConversionOptions? options = null,
        string? extensionHint = null,
        CancellationToken cancellationToken = default
    ) => registry.DecodeToProfile(source, target, out _, request, options, extensionHint, cancellationToken);

    /// <summary>
    /// Decodes one frame of <paramref name="source"/> through a <see cref="ColorConvertingSink"/> into a new buffer in
    /// <paramref name="target"/>, and reports what was done with the image's profile.
    /// </summary>
    /// <param name="registry">The registry that decodes.</param>
    /// <param name="source">The encoded image.</param>
    /// <param name="target">The profile to convert to.</param>
    /// <param name="outcome">What the conversion did with the image's profile.</param>
    /// <param name="request">The frame, region, target size and limits; the whole of frame 0 when null.</param>
    /// <param name="options">The intent, target format and profile handling; the defaults when null.</param>
    /// <param name="extensionHint">The file extension with its dot, if known.</param>
    /// <param name="cancellationToken">Cancels the decode and the conversion.</param>
    /// <returns>
    /// The buffer, which the caller owns, in the target format, carrying the image's orientation and the target's
    /// profile (none for sRGB).
    /// </returns>
    /// <exception cref="FileFormatException">
    /// What <see cref="CodecRegistry.Decode"/> throws for the source, or <see cref="ColorConvertingSink.Begin"/> for
    /// its format and profile.
    /// </exception>
    public static PixelBuffer DecodeToProfile(
        this CodecRegistry registry,
        IByteSource source,
        ColorProfile target,
        out ColorConversionOutcome outcome,
        DecodeRequest? request = null,
        ColorConversionOptions? options = null,
        string? extensionHint = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        cancellationToken.ThrowIfCancellationRequested();

        using var buffer = new BufferSink();
        var sink = new ColorConvertingSink(buffer, target, options, cancellationToken);
        registry.Decode(source, request ?? new DecodeRequest(), sink, extensionHint, cancellationToken);
        outcome = sink.Outcome;
        return buffer.TakeBuffer();
    }
}
