using System.Globalization;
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

    /// <summary>Languages other than Russian and English, keyed by their three-letter code. Ordered so
    /// they are written back in the order they were read or added.</summary>
    public OrderedDictionary<string, ModuleInfoLanguage> ExtraLanguages { get; set; } = new(StringComparer.Ordinal);

    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyName}={Name}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyAuthor}={Author}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyConflict}={Conflict}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyDependence}={Dependence}");
        sb.AppendLine(
            CultureInfo.InvariantCulture,
            $"{KeyPriority}={(Priority == -1 ? "" : Priority.ToString(CultureInfo.InvariantCulture))}"
        );
        sb.AppendLine(CultureInfo.InvariantCulture, $"{KeySection}={Section}");

        if (!string.IsNullOrWhiteSpace(SectionEng))
            sb.AppendLine(CultureInfo.InvariantCulture, $"{KeySectionEng}={SectionEng}");

        sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyLanguages}={Languages}");

        if (NoNormalResources.HasValue)
            sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyNoNormalResources}={NoNormalResources}");

        foreach (var (key, value) in AdditionalData)
            sb.AppendLine(CultureInfo.InvariantCulture, $"{key}={value}");

        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"{KeySmallDescription}={SmallDescription}");

        foreach (var desc in FullDescription)
            sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyFullDescription}={desc}");

        sb.AppendLine();

        if (!string.IsNullOrWhiteSpace(SmallDescriptionEng))
            sb.AppendLine(CultureInfo.InvariantCulture, $"{KeySmallDescriptionEng}={SmallDescriptionEng}");

        foreach (var desc in FullDescriptionEng)
            sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyFullDescriptionEng}={desc}");

        foreach (var (code, language) in ExtraLanguages)
        {
            if (language.IsEmpty)
                continue;

            // IsNullOrEmpty, matching IsEmpty: a value of one space is kept, as the loader read it.
            sb.AppendLine();
            if (!string.IsNullOrEmpty(language.Section))
                sb.AppendLine(CultureInfo.InvariantCulture, $"{KeySection}{code}={language.Section}");
            if (!string.IsNullOrEmpty(language.SmallDescription))
                sb.AppendLine(CultureInfo.InvariantCulture, $"{KeySmallDescription}{code}={language.SmallDescription}");
            foreach (var desc in language.FullDescription)
                sb.AppendLine(CultureInfo.InvariantCulture, $"{KeyFullDescription}{code}={desc}");
        }

        return sb.ToString();
    }
}
