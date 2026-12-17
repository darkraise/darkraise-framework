using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Serving;

/// <summary>What a serve read and wrote.</summary>
/// <param name="Source">The decode's description of the source, with its warnings.</param>
/// <param name="DecodedSize">The size the codec decoded at, which a scaling codec may have reduced.</param>
/// <param name="Outputs">One entry per output, in the request's order.</param>
public sealed record ServeResult(ImageInfo Source, SizeI DecodedSize, IReadOnlyList<ServedImage> Outputs);
