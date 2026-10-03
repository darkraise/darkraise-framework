using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Extensions;
using Darkraise.Games.SpaceRanger.Helpers;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Games.SpaceRanger.Loaders;

/// <summary>
/// Loads ModuleInfo metadata from text files.
/// </summary>
public static class ModuleInfoLoader
{
    // Russian is the unsuffixed slot, so a stray "SectionRus" is left in AdditionalData rather than
    // becoming a second Russian; "Eng" has its own named keys in the switch below.
    private static readonly Regex ExtraLanguageKey = new(
        @"^(Section|SmallDescription|FullDescription)([A-Z][a-z]{2})$",
        RegexOptions.CultureInvariant
    );

    public static ModuleInfo FromFile(string moduleInfoFile, bool guessEncoding = true)
    {
        if (!File.Exists(moduleInfoFile))
            throw new FileNotFoundException("ModuleInfo file not found.", moduleInfoFile);

        var fileBytes = File.ReadAllBytes(moduleInfoFile);
        var encoding = guessEncoding ? EncodingHelpers.DetectEncoding(fileBytes) : Encoding.Unicode;
        return Parse(moduleInfoFile, encoding.GetString(fileBytes));
    }

    /// <summary>Parses ModuleInfo text the caller has already decoded, exactly as <see cref="FromFile"/> parses a
    /// file, so a caller that edits the text can read its edit back.</summary>
    public static ModuleInfo Parse(string moduleInfoFile, string text)
    {
        var moduleInfo = new ModuleInfo(moduleInfoFile);
        var lines = text.TrimStart('\uFEFF').Split(["\r", "\n", "\r\n"], StringSplitOptions.RemoveEmptyEntries);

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
                    if (!TryAddExtraLanguage(moduleInfo, name, value))
                        moduleInfo.AdditionalData[name] = value;
                    break;
            }
        }

        return moduleInfo;
    }

    private static bool TryAddExtraLanguage(ModuleInfo info, string key, string value)
    {
        var match = ExtraLanguageKey.Match(key);
        if (!match.Success)
            return false;
        var code = match.Groups[2].Value;
        if (code is "Eng" or "Rus")
            return false;

        if (!info.ExtraLanguages.TryGetValue(code, out var language))
        {
            language = new ModuleInfoLanguage();
            info.ExtraLanguages.Add(code, language);
        }
        switch (match.Groups[1].Value)
        {
            case ModuleInfo.KeySection:
                language.Section = value;
                break;
            case ModuleInfo.KeySmallDescription:
                language.SmallDescription = value;
                break;
            default:
                language.FullDescription.Add(value);
                break;
        }
        return true;
    }
}
