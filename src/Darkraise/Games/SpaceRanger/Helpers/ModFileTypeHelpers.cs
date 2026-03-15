using Darkraise.Games.SpaceRanger.Enums;

namespace Darkraise.Games.SpaceRanger.Helpers;

/// <summary>
/// Helpers for determining mod file types from paths.
/// </summary>
public static class ModFileTypeHelpers
{
    /// <summary>
    /// Determines the file type based on relative path.
    /// </summary>
    public static ModFileType GetFileType(string relativePath)
    {
        var fileName = Path.GetFileName(relativePath).ToLowerInvariant();
        var parentDirectory = Path.GetFileName(Path.GetDirectoryName(relativePath))?.ToLowerInvariant();
        var fileExtension = Path.GetExtension(fileName).ToLowerInvariant();

        if (fileName == "moduleinfo.txt")
            return ModFileType.ModuleInfo;

        if (fileName == "lang.dat")
        {
            if (parentDirectory == "eng")
                return ModFileType.EngLangDat;
            if (parentDirectory == "rus")
                return ModFileType.RusLangDat;
        }

        if (parentDirectory == "robots")
            return ModFileType.Robots;

        if (parentDirectory == "matrix")
            return ModFileType.Matrix;

        if (fileName is "main.dat" or "main.txt")
            return ModFileType.MainDat;

        if (fileName is "cachedata.dat" or "cachedata.txt")
            return ModFileType.CacheDataDat;

        if (fileExtension is ".scr" or ".svr")
            return ModFileType.Scripts;

        if (fileExtension is ".gai" or ".gi" or ".png" or ".jpg" or ".bmp")
            return ModFileType.Assets;

        return ModFileType.Misc;
    }
}
