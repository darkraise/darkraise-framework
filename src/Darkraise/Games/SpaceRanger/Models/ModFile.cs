using Darkraise.Games.SpaceRanger.Enums;

namespace Darkraise.Games.SpaceRanger.Models;

/// <summary>
/// Represents a file within a Space Rangers mod.
/// </summary>
public class ModFile(ModFileType fileType, Mod mod, string relativePath)
{
    /// <summary>
    /// Gets or sets the parent mod.
    /// </summary>
    public Mod Mod { get; set; } = mod;

    /// <summary>
    /// Gets or sets the relative path within the mod.
    /// </summary>
    public string RelativePath { get; set; } = relativePath;

    /// <summary>
    /// Gets or sets the file type.
    /// </summary>
    public ModFileType FileType { get; set; } = fileType;

    /// <summary>
    /// Gets the full absolute path to the file.
    /// </summary>
    public string FullPath => Path.Combine(Mod.RootPath, RelativePath);
}
