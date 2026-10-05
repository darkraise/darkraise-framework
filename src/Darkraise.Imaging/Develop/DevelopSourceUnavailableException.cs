using Darkraise.Imaging;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Develop has no pristine pixels to work from and refuses rather than guessing or silently
/// rasterising (spec §3.7): the document's bottom layer is not a raster layer, or a saved develop
/// source can no longer be reached.
/// </summary>
public sealed class DevelopSourceUnavailableException(string message)
    : ImagingException(message) { }
