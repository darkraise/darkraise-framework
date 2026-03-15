using System.Text;

namespace Darkraise.Games.SpaceRanger.Models;

/// <summary>
/// Represents the ModuleInfo.txt metadata for a Space Rangers mod.
/// </summary>
public class ModuleInfo(string filePath)
{
    public const string KeyName = "Name";
    public const string KeyAuthor = "Author";
    public const string KeyConflict = "Conflict";
    public const string KeyDependence = "Dependence";
    public const string KeyPriority = "Priority";
    public const string KeySection = "Section";
    public const string KeySectionEng = "SectionEng";
    public const string KeyLanguages = "Languages";
    public const string KeySmallDescription = "SmallDescription";
    public const string KeySmallDescriptionEng = "SmallDescriptionEng";
    public const string KeyFullDescription = "FullDescription";
    public const string KeyFullDescriptionEng = "FullDescriptionEng";
    public const string KeyNoNormalResources = "NoNormalResources";

    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Conflict { get; set; } = string.Empty;
    public string Dependence { get; set; } = string.Empty;
    public int Priority { get; set; }
    public string Section { get; set; } = string.Empty;
    public string SectionEng { get; set; } = string.Empty;
    public string Languages { get; set; } = string.Empty;
    public string SmallDescription { get; set; } = string.Empty;
    public string SmallDescriptionEng { get; set; } = string.Empty;
    public List<string> FullDescription { get; set; } = [];
    public List<string> FullDescriptionEng { get; set; } = [];
    public string FilePath { get; } = filePath;
    public int? NoNormalResources { get; set; }
    public Dictionary<string, string> AdditionalData { get; set; } = [];

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"{KeyName}={Name}");
        sb.AppendLine($"{KeyAuthor}={Author}");
        sb.AppendLine($"{KeyConflict}={Conflict}");
        sb.AppendLine($"{KeyDependence}={Dependence}");
        sb.AppendLine($"{KeyPriority}={(Priority == -1 ? "" : Priority)}");
        sb.AppendLine($"{KeySection}={Section}");

        if (!string.IsNullOrWhiteSpace(SectionEng))
            sb.AppendLine($"{KeySectionEng}={SectionEng}");

        sb.AppendLine($"{KeyLanguages}={Languages}");

        if (NoNormalResources.HasValue)
            sb.AppendLine($"{KeyNoNormalResources}={NoNormalResources}");

        foreach (var (key, value) in AdditionalData)
            sb.AppendLine($"{key}={value}");

        sb.AppendLine();
        sb.AppendLine($"{KeySmallDescription}={SmallDescription}");

        foreach (var desc in FullDescription)
            sb.AppendLine($"{KeyFullDescription}={desc}");

        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(SmallDescriptionEng))
            sb.AppendLine($"{KeySmallDescriptionEng}={SmallDescriptionEng}");

        foreach (var desc in FullDescriptionEng)
            sb.AppendLine($"{KeyFullDescriptionEng}={desc}");

        return sb.ToString();
    }
}
