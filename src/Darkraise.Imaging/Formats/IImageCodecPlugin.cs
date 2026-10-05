using System.Collections.Immutable;
using Darkraise.Imaging;

namespace Darkraise.Imaging.Formats;

/// <summary>
/// A decoder the host registers for a format the engine does not decode itself (D-IM12). Decode only
/// for now; encoding and signature probing join this seam when a consumer needs them. One instance
/// serves every open on the runtime, concurrently, so an implementation must be thread-safe.
/// </summary>
public interface IImageCodecPlugin
{
    FileFormat Format { get; }

    ImmutableArray<string> Extensions { get; }

    /// <summary>The registry's CanEncode flag for this format.</summary>
    bool AdvertisesEncode { get; }

    /// <summary>Decodes a whole file into <paramref name="sink"/>; throws
    /// <see cref="MalformedFileException"/> for bytes it cannot read. Any other exception is not
    /// handled as a bad file and fails the open.</summary>
    void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct);
}
