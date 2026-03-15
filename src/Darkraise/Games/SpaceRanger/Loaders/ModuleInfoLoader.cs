using System.Text;
using Darkraise.Extensions;
using Darkraise.Games.SpaceRanger.Helpers;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Loaders;

/// <summary>
/// Loads ModuleInfo metadata from text files.
/// </summary>
public static class ModuleInfoLoader
{
    public static ModuleInfo FromFile(string moduleInfoFile, bool guessEncoding = true)
    {
        if (!File.Exists(moduleInfoFile))
            throw new FileNotFoundException("ModuleInfo file not found.", moduleInfoFile);

        var moduleInfo = new ModuleInfo(moduleInfoFile);
        var fileBytes = File.ReadAllBytes(moduleInfoFile);

        var encoding = guessEncoding
            ? EncodingHelpers.DetectEncoding(fileBytes)
            : Encoding.Unicode;

        var text = encoding.GetString(fileBytes).TrimStart('\uFEFF');
        var lines = text.Split(["\r", "\n", "\r\n"], StringSplitOptions.RemoveEmptyEntries);

        foreach (var line in lines)
        {
            var (name, _, value) = line.Partition("=");
            switch (name)
            {
                case ModuleInfo.KeyName:
                    moduleInfo.Name = value;
                    break;
                case ModuleInfo.KeyAuthor:
                    moduleInfo.Author = value;
                    break;
                case ModuleInfo.KeyConflict:
                    moduleInfo.Conflict = value;
                    break;
                case ModuleInfo.KeyDependence:
                    moduleInfo.Dependence = value;
                    break;
                case ModuleInfo.KeyPriority:
                    moduleInfo.Priority = int.TryParse(value, out var pri) ? pri : -1;
                    break;
                case ModuleInfo.KeySection:
                    moduleInfo.Section = value;
                    break;
                case ModuleInfo.KeySectionEng:
                    moduleInfo.SectionEng = value;
                    break;
                case ModuleInfo.KeyLanguages:
                    moduleInfo.Languages = value;
                    break;
                case ModuleInfo.KeySmallDescription:
                    moduleInfo.SmallDescription = value;
                    break;
                case ModuleInfo.KeySmallDescriptionEng:
                    moduleInfo.SmallDescriptionEng = value;
                    break;
                case ModuleInfo.KeyFullDescription:
                    moduleInfo.FullDescription.Add(value);
                    break;
                case ModuleInfo.KeyFullDescriptionEng:
                    moduleInfo.FullDescriptionEng.Add(value);
                    break;
                case ModuleInfo.KeyNoNormalResources:
                    moduleInfo.NoNormalResources = int.TryParse(value, out var nnr) ? nnr : null;
                    break;
                default:
                    moduleInfo.AdditionalData[name] = value;
                    break;
            }
        }

        return moduleInfo;
    }
}
