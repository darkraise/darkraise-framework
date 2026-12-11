using Darkraise.Imaging.Codecs;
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
        ServeValidation.Validate(request, codecs);
        cancellationToken.ThrowIfCancellationRequested();
        throw new NotImplementedException();
    }
}
