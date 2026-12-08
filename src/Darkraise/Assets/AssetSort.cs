namespace Darkraise.Assets;

/// <summary>What <see cref="AssetCatalog.Query"/> orders its result by.</summary>
public enum AssetSort
{
    /// <summary>The file name, without case.</summary>
    Name,

    /// <summary>The file's size in bytes.</summary>
    Size,

    /// <summary>The file's modification time.</summary>
    Date,

    /// <summary>The number of pixels, width times height; a file without dimensions counts as 0.</summary>
    Dimensions,
}
