using System.Globalization;
using System.Text.RegularExpressions;
using Darkraise.Games.SpaceRanger.Quests.Formula;
using Darkraise.Games.SpaceRanger.Quests.Model;

namespace Darkraise.Games.SpaceRanger.Quests.Player;

/// <summary>Formula calls made while playing. Any failure, a parse error or a parameter outside the quest's slots, is the
/// quest's fault, so it becomes a <see cref="QuestPlayException"/> naming where it happened.</summary>
internal static class PlayFormula
{
    public static double Calc(string formula, IReadOnlyList<double> values, IQuestRandom random, string where)
    {
        var parameters = new double?[values.Count];
        for (int i = 0; i < values.Count; i++)
            parameters[i] = values[i];
        try
        {
            return QuestFormula.Calculate(formula, parameters, random);
        }
        catch (Exception ex) when (ex is not QuestPlayException)
        {
            throw new QuestPlayException($"{where}: the formula \"{formula}\" failed: {ex.Message}", ex);
        }
    }
}

/// <summary>Port of upstream <c>src/lib/substitution.ts</c>. Its quirks are kept on purpose: the [d…] scan resumes at the
/// old string's index after a replacement, a nested range text inherits the outer diamond index, and an unclosed
/// <c>[dN:</c> formula is evaluated empty.</summary>
public static class QuestSubstitution
{
    public const string Clr = "<clr>";
    public const string ClrEnd = "<clrEnd>";

    /// <summary>Range texts that reference each other overflow the stack in TGE; .NET cannot catch that, so nesting stops
    /// here.</summary>
    public const int MaxDepth = 32;

    public static readonly string[] PlayerKeys =
    [
        "Ranger",
        "Player",
        "FromPlanet",
        "FromStar",
        "ToPlanet",
        "ToStar",
        "Money",
        "Date",
        "Day",
        "CurDate",
    ];

    private static readonly Regex CurlyInside = new(@"\s*\{(.*)\}\s*", RegexOptions.CultureInvariant);
    private static readonly Regex CurlySpan = new(@"\{[^}]*\}", RegexOptions.CultureInvariant);

    public static string Substitute(
        string str,
        IReadOnlyDictionary<string, string> player,
        IReadOnlyList<double> paramValues,
        IReadOnlyList<QuestParameter> parameters,
        IQuestRandom random,
        int? diamondIndex
    ) => Substitute(str, player, paramValues, parameters, random, diamondIndex, 0);

    private static string Substitute(
        string str,
        IReadOnlyDictionary<string, string> player,
        IReadOnlyList<double> paramValues,
        IReadOnlyList<QuestParameter> parameters,
        IQuestRandom random,
        int? diamondIndex,
        int depth
    )
    {
        if (depth > MaxDepth)
            throw new QuestPlayException($"A [d…] reference nests more than {MaxDepth} levels deep.");
        if (diamondIndex is { } diamond)
            str = str.Replace("<>", $"[p{(diamond + 1).ToString(CultureInfo.InvariantCulture)}]", StringComparison.Ordinal);

        int searchPosition = 0;
        while (true)
        {
            int dIndex = str.IndexOf("[d", Math.Min(searchPosition, str.Length), StringComparison.Ordinal);
            if (dIndex == -1)
                break;
            int scanIndex = dIndex + 2;
            while (scanIndex < str.Length && char.IsAsciiDigit(str[scanIndex]))
                scanIndex++;
            string indexText = str[(dIndex + 2)..scanIndex];
            if (indexText.Length == 0)
            {
                searchPosition = scanIndex;
                continue;
            }
            long parsed = long.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out long n)
                ? n
                : long.MaxValue;
            if (parsed < 1 || parsed > paramValues.Count)
            {
                scanIndex++;
                str = string.Concat(
                    str.AsSpan(0, dIndex),
                    Clr + "UNKNOWN_PARAM" + ClrEnd,
                    scanIndex < str.Length ? str.AsSpan(scanIndex) : default
                );
                continue;
            }
            int paramIndex = (int)parsed - 1;
            double paramValue = paramValues[paramIndex];

            char at = scanIndex < str.Length ? str[scanIndex] : '\0';
            if (at == ']')
                scanIndex++;
            else if (at == ':')
            {
                scanIndex++;
                int formulaStart = scanIndex;
                int formulaEnd = formulaStart;
                while (scanIndex < str.Length && str[scanIndex] == ' ')
                    scanIndex++;
                int brackets = 0;
                while (true)
                {
                    char c = scanIndex < str.Length ? str[scanIndex] : '\0';
                    if (c == '[')
                        brackets++;
                    else if (c == ']')
                    {
                        if (brackets == 0)
                        {
                            formulaEnd = scanIndex;
                            scanIndex++;
                            break;
                        }
                        brackets--;
                    }
                    scanIndex++;
                    if (scanIndex > str.Length)
                        break;
                }
                string formula = str[formulaStart..formulaEnd];
                var curly = CurlyInside.Match(formula);
                if (curly.Success)
                    formula = curly.Groups[1].Value;
                paramValue = PlayFormula.Calc(formula, paramValues, random, "text");
            }
            else
                break;

            if (paramIndex < parameters.Count)
                foreach (var range in parameters[paramIndex].Ranges)
                {
                    if (paramValue < range.From || paramValue > range.To)
                        continue;
                    string inner = Substitute(range.Text ?? "", player, paramValues, parameters, random, diamondIndex, depth + 1);
                    str = string.Concat(
                        str.AsSpan(0, dIndex),
                        Clr + inner + ClrEnd,
                        scanIndex < str.Length ? str.AsSpan(scanIndex) : default
                    );
                    break;
                }
            searchPosition = scanIndex;
        }

        while (CurlySpan.Match(str) is { Success: true } m)
        {
            double result = PlayFormula.Calc(m.Value[1..^1], paramValues, random, "text");
            str = string.Concat(str.AsSpan(0, m.Index), Clr + JsNumber.Format(result) + ClrEnd, str.AsSpan(m.Index + m.Length));
        }
        foreach (string key in PlayerKeys)
            str = str.Replace($"<{key}>", Clr + player[key] + ClrEnd, StringComparison.Ordinal);
        for (int i = 0; i < paramValues.Count; i++)
            str = str.Replace(
                $"[p{(i + 1).ToString(CultureInfo.InvariantCulture)}]",
                Clr + JsNumber.Format(paramValues[i]) + ClrEnd,
                StringComparison.Ordinal
            );
        return str;
    }
}
