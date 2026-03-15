using Darkraise.Games.SpaceRanger.Enums;

namespace Darkraise.Games.SpaceRanger.Models;

/// <summary>
/// Represents a parsed Space Rangers DAT file.
/// </summary>
public class DatFile(DatItem root, SupportedFormats format)
{
    /// <summary>
    /// Gets the format version of this DAT file.
    /// </summary>
    public SupportedFormats Format { get; } = format;

    /// <summary>
    /// Gets the root item containing all data.
    /// </summary>
    public DatItem Root { get; } = root;

    public override string ToString() => Root.ToString();
}
