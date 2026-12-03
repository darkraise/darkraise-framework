using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Darkraise.Tests.Aot;

internal static partial class AotProjectGuard
{
    private static readonly string[] Switches =
    [
        "SuppressTrimAnalysisWarnings",
        "EnableTrimAnalyzer",
        "EnableAotAnalyzer",
        "IlcTreatWarningsAsErrors",
        "ILLinkTreatWarningsAsErrors",
    ];

    public static IReadOnlyList<string> SettingProblems(string name, XDocument project)
    {
        List<string> problems = [];
        foreach (XElement element in project.Descendants())
        {
            string local = element.Name.LocalName;
            if (local is "NoWarn" or "WarningsNotAsErrors")
            {
                foreach (Match code in TrimOrAotCode().Matches(element.Value))
                    problems.Add($"{name}: {local} names {code.Value}");
            }
            else if (Switches.Contains(local, StringComparer.Ordinal))
            {
                problems.Add($"{name}: sets {local}");
            }
        }

        return problems;
    }

    public static IReadOnlyList<string> SourceProblems(string name, string source) =>
        AssemblyWideSuppression().IsMatch(source) ? [$"{name}: suppresses a warning for the whole assembly or module"] : [];

    [GeneratedRegex(@"\bIL[23]\d{3}\b")]
    private static partial Regex TrimOrAotCode();

    [GeneratedRegex(@"\[\s*(assembly|module)\s*:[^\]]*UnconditionalSuppressMessage")]
    private static partial Regex AssemblyWideSuppression();
}
