using System.Collections.Immutable;
using Darkraise.Imaging;

namespace Darkraise.Imaging.Formats;

/// <summary>
/// A decoder the host registers for a format the engine does not decode itself (D-IM12). Decoding and,
/// for a format of its own, signature probing; encoding stays off this seam (modder-adoption spec D-MA5).
/// One instance serves every open on the runtime, concurrently, so an implementation must be thread-safe.
/// </summary>
public interface IImageCodecPlugin
{
    FileFormat Format { get; }

    /// <summary>
    /// Tells plug-ins apart when <see cref="Format"/> is <see cref="FileFormat.Plugin"/>: a short lower-case
    /// id such as <c>"gi"</c>, never the name of a format the engine knows. A plug-in for a named format
    /// keeps the default, that format's name in lower case.
    /// </summary>
    string FormatId => Format.ToString().ToLowerInvariant();

    ImmutableArray<string> Extensions { get; }

    /// <summary>The registry's CanEncode flag for this format.</summary>
    bool AdvertisesEncode { get; }

    /// <summary>
    /// Whether a file is this plug-in's format: <paramref name="header"/> is its leading bytes (at most
    /// 16, fewer for a shorter file) and <paramref name="extension"/> the path's extension in lower case
    /// with its dot (empty when it has none). Asked only for a plug-in whose <see cref="Format"/> is
    /// <see cref="FileFormat.Plugin"/>, in registration order, and only after every built-in signature
    /// has missed, so a weak signature can lean on the extension. Return false for bytes it cannot judge,
    /// including a header shorter than it needs: it should not throw: a throw fails the open with a
    /// <see cref="FileFormatException"/> naming this plug-in, and skips every plug-in registered after it.
    /// </summary>
    bool Probe(ReadOnlySpan<byte> header, string extension) => false;

    /// <summary>Decodes a whole file into <paramref name="sink"/>; throws
    /// <see cref="MalformedFileException"/> for bytes it cannot read. Any other exception fails the open too,
    /// reaching the caller as a <see cref="FileFormatException"/> naming this plug-in, with the original as
    /// its inner exception; cancellation stays an <see cref="OperationCanceledException"/>.</summary>
    void Decode(ReadOnlySpan<byte> file, IRasterSink sink, CancellationToken ct);
}
