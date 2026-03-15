using Darkraise.Games.SpaceRanger.Enums;

namespace Darkraise.Games.SpaceRanger;

/// <summary>
/// Options for collecting and comparing mods.
/// </summary>
public class CollectModsOptions
{
    public string NewModsDirectory { get; set; } = string.Empty;
    public string OldModsDirectory { get; set; } = string.Empty;

    public List<ModFileType> FileTypes { get; set; } =
        [ModFileType.ModuleInfo, ModFileType.RusLangDat, ModFileType.Robots];

    public bool CollectChangedModsOnly { get; set; }

    /// <summary>
    /// Replicate Rus files to Eng files.
    /// </summary>
    public bool CreateEngFilesFromRusFiles { get; set; }

    public bool DecryptDestinationRusFiles { get; set; }
    public bool DecryptDestinationEngFiles { get; set; }
}
