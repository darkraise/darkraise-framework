using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// A camera raw decoder (D-IM12). <see cref="RawDecoder"/> is the engine's own and reads DNG and the camera makers' formats;
/// a host replaces it through <c>EngineOptions.RawDecoder</c>. Every member throws <see cref="RawDecodeException"/> for a file it cannot read and
/// <see cref="ImageLimitExceededException"/> for one that passes a limit; any other exception is not handled as a bad file and
/// fails the open. One instance serves every open on the runtime, concurrently, so an implementation must be thread-safe.
/// </summary>
public interface IRawDecoder
{
    /// <summary>The camera's colour facts, without decoding pixels.</summary>
    RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file);

    /// <summary>Writes LINEAR CAMERA-SPACE <see cref="Pixels.PixelFormat.Bgra16"/> pixels, matrix and white balance
    /// unapplied, into <paramref name="sink"/>, and returns the camera's colour facts.</summary>
    RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IPixelSink sink, CancellationToken ct);

    /// <summary>
    /// The camera's colour facts, without decoding pixels. An implementation that needs the whole file in memory leaves this
    /// member out: the file is then read, up to <see cref="DecodeLimits.MaxInputBytes"/>, and given to
    /// <see cref="ReadCameraColor(ReadOnlySpan{byte})"/>.
    /// </summary>
    /// <param name="source">The file; it stays open.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="RawDecodeException">The file cannot be read.</exception>
    /// <exception cref="ImageLimitExceededException">The file passes a limit.</exception>
    RawCameraColor ReadCameraColor(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken = default) =>
        ReadCameraColor(RawInput.ReadAll(source, limits, cancellationToken).Span);

    /// <summary>
    /// Writes linear camera-space <see cref="Pixels.PixelFormat.Bgra16"/> pixels, matrix and white balance unapplied, into
    /// <paramref name="sink"/>, and returns the camera's colour facts. An implementation that needs the whole file in memory
    /// leaves this member out: the file is then read, up to <see cref="DecodeLimits.MaxInputBytes"/>, and given to
    /// <see cref="DecodeCameraSpace(ReadOnlySpan{byte}, IPixelSink, CancellationToken)"/>, which knows no other limit.
    /// </summary>
    /// <param name="source">The file; it stays open.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="sink">Receives the pixels; the header states the orientation, which is not applied.</param>
    /// <param name="cancellationToken">Cancels the decode.</param>
    /// <exception cref="RawDecodeException">The file cannot be read.</exception>
    /// <exception cref="ImageLimitExceededException">The file passes a limit.</exception>
    RawCameraColor DecodeCameraSpace(
        IByteSource source,
        DecodeLimits limits,
        IPixelSink sink,
        CancellationToken cancellationToken = default
    ) => DecodeCameraSpace(RawInput.ReadAll(source, limits, cancellationToken).Span, sink, cancellationToken);
}
