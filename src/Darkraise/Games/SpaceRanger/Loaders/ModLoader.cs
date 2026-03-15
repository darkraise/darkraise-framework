using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Helpers;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Loaders;

/// <summary>
/// Loads Mod objects from file system directories.
/// </summary>
public static class ModLoader
{
    /// <summary>
    /// Creates a Mod from a directory containing ModuleInfo.txt.
    /// </summary>
    public static Mod FromFolder(string modRoot, bool scanModFiles = false, params ModFileType[] acceptableFileTypes)
    {
        var moduleInfoFile = Path.Combine(modRoot, "ModuleInfo.txt");
        var moduleInfo = ModuleInfoLoader.FromFile(moduleInfoFile);
        var mod = new Mod(modRoot) { ModuleInfo = moduleInfo };

        if (scanModFiles)
            mod.Files = ScanModFiles(mod, acceptableFileTypes);

        return mod;
    }

    /// <summary>
    /// Scans a mod directory for files of specified types.
    /// </summary>
    public static List<ModFile> ScanModFiles(Mod mod, params ModFileType[] acceptableFileTypes)
    {
        return Directory
            .GetFiles(mod.RootPath, "*.*", SearchOption.AllDirectories)
            .Select(filePath =>
            {
                var relativePath = Path.GetRelativePath(mod.RootPath, filePath);
                var fileType = ModFileTypeHelpers.GetFileType(relativePath);
                return new ModFile(fileType, mod, relativePath);
            })
            .Where(modFile => acceptableFileTypes.Length == 0 || acceptableFileTypes.Contains(modFile.FileType))
            .ToList();
    }
}
