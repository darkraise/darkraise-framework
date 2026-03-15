namespace Darkraise.Games.SpaceRanger.Models;

/// <summary>
/// Represents a Space Rangers mod with its files and metadata.
/// </summary>
public class Mod(string rootPath)
{
    /// <summary>
    /// Gets or sets the root directory path of the mod.
    /// </summary>
    public string RootPath { get; set; } = rootPath;

    /// <summary>
    /// Gets or sets the parsed ModuleInfo.txt metadata.
    /// </summary>
    public ModuleInfo? ModuleInfo { get; set; }

    /// <summary>
    /// Gets or sets the list of files in the mod.
    /// </summary>
    public List<ModFile> Files { get; set; } = [];
}
