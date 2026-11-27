using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs;

/// <summary>
/// A sink that picks the format a codec delivers, before <see cref="IPixelSink.Begin"/>, from the formats the codec
/// can emit directly; a codec that writes the sink's format itself spares the sink a conversion pass.
/// </summary>
public interface IFormatChoosingSink : IPixelSink
{
    /// <summary>Picks one of <paramref name="available"/> for the rows that follow.</summary>
    /// <param name="native">The image's native format, always among <paramref name="available"/>.</param>
    /// <param name="available">The formats the codec can emit.</param>
    PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available);
}
