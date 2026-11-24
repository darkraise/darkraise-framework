using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// A camera raw decoder (D-IM12). The engine has none of its own: the host supplies one through
/// <c>EngineOptions.RawDecoder</c>. Both members throw <see cref="RawDecodeException"/> for a file
/// they cannot read; any other exception is not handled as a bad file and fails the open. One instance
/// serves every open on the runtime, concurrently, so an implementation must be thread-safe.
/// </summary>
public interface IRawDecoder
{
    /// <summary>The camera's colour facts, without decoding pixels.</summary>
    RawCameraColor ReadCameraColor(ReadOnlySpan<byte> file);

    /// <summary>Writes LINEAR CAMERA-SPACE <see cref="Pixels.PixelFormat.Bgra16"/> pixels, matrix and white balance
    /// unapplied, into <paramref name="sink"/>, and returns the camera's colour facts.</summary>
    RawCameraColor DecodeCameraSpace(ReadOnlySpan<byte> file, IPixelSink sink, CancellationToken ct);
}
