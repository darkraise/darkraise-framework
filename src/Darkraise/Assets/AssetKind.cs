namespace Darkraise.Assets;

/// <summary>What a catalogued file is, as far as the catalogue can tell.</summary>
public enum AssetKind
{
    /// <summary>A file the catalogue has no kind for.</summary>
    Other,

    /// <summary>An image: raster, or vector such as SVG.</summary>
    Image,

    /// <summary>A 3D model.</summary>
    Model,

    /// <summary>A sound.</summary>
    Audio,
}
