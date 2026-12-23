using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// Reads one maker's format. Stateless: one instance serves every decode, from several threads. Every member fails a bad
/// file with a <see cref="FileFormatException"/>, and reads only what it needs from the source.
/// </summary>
internal interface IRawFormatReader
{
    /// <summary>The formats this reader takes; <see cref="RawSniffer"/> has matched one of them before a call.</summary>
    IReadOnlyList<RawFileKind> Kinds { get; }

    /// <summary>The camera's colour facts and nothing of the picture; the same value <see cref="ReadFrame"/> gives.</summary>
    RawCameraColor ReadColor(IByteSource source, RawDecodeContext context);

    /// <summary>
    /// The size a viewer shows, before orientation: the size of <see cref="RawFrameFacts.Crop"/>. Reads headers only, checks
    /// it against the limits, and leaves out what a trimming correction takes away.
    /// </summary>
    SizeI ReadSize(IByteSource source, RawDecodeContext context);

    /// <summary>The stored samples. The caller disposes the frame.</summary>
    RawFrame ReadFrame(IByteSource source, RawDecodeContext context);

    /// <summary>
    /// The embedded previews, in no order; empty when there is none. A damaged one, and one stored in a way
    /// <see cref="RawPreviewKind"/> does not name, is left out.
    /// </summary>
    IReadOnlyList<RawPreview> ReadPreviews(IByteSource source, RawDecodeContext context);
}
