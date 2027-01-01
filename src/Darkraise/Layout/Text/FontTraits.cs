using System.Globalization;
using System.Text;
using Darkraise.Css;
using Darkraise.Css.Values;

namespace Darkraise.Layout.Text;

/// <summary>What a style says of its font besides family, size, weight and slant.</summary>
/// <param name="Stretch">The width, in per cent of the normal one.</param>
/// <param name="Angle">The angle of <c>oblique</c>, in degrees; null where the style names none.</param>
/// <param name="Features">The OpenType features (<see cref="Setting"/>).</param>
/// <param name="Variations">The places on the font's axes (<see cref="Setting"/>).</param>
/// <param name="IsSizedOptically">Whether a font that is drawn for sizes takes the text's.</param>
/// <param name="Alternates">The alternate glyphs by the names a family's rules have for them (<see cref="ReadAlternates"/>).</param>
internal sealed record FontTraits(
    float Stretch,
    float? Angle,
    string Features,
    string Variations,
    bool IsSizedOptically = true,
    string Alternates = ""
)
{
    internal const float NormalStretch = 100;

    // Of the features, and of the axes, that a style or a face sets, those that are kept: the last ones.
    private const int MostSettings = 256;

    private const char Named = '\u0001';
    private const char Ended = '\u0002';

    private static readonly CssProperty FontStretch = CssProperties.Find("font-stretch")!;
    private static readonly CssProperty FeatureSettings = CssProperties.Find("font-feature-settings")!;
    private static readonly CssProperty VariationSettings = CssProperties.Find("font-variation-settings")!;
    private static readonly CssProperty OpticalSizing = CssProperties.Find("font-optical-sizing")!;
    private static readonly CssProperty Ligatures = CssProperties.Find("font-variant-ligatures")!;
    private static readonly CssProperty Numeric = CssProperties.Find("font-variant-numeric")!;
    private static readonly CssProperty VariantAlternates = CssProperties.Find("font-variant-alternates")!;

    private static readonly Dictionary<string, string> FeaturesOfKeywords = new(StringComparer.Ordinal)
    {
        ["common-ligatures"] = "liga1;clig1;",
        ["no-common-ligatures"] = "liga0;clig0;",
        ["discretionary-ligatures"] = "dlig1;",
        ["no-discretionary-ligatures"] = "dlig0;",
        ["historical-ligatures"] = "hlig1;",
        ["no-historical-ligatures"] = "hlig0;",
        ["contextual"] = "calt1;",
        ["no-contextual"] = "calt0;",
        ["none"] = "liga0;clig0;dlig0;hlig0;calt0;",
        ["lining-nums"] = "lnum1;",
        ["oldstyle-nums"] = "onum1;",
        ["proportional-nums"] = "pnum1;",
        ["tabular-nums"] = "tnum1;",
        ["diagonal-fractions"] = "frac1;",
        ["stacked-fractions"] = "afrc1;",
        ["ordinal"] = "ordn1;",
        ["slashed-zero"] = "zero1;",
    };

    internal static FontTraits? Of(ComputedStyle style)
    {
        float stretch = StretchOf(style.Get(FontStretch));
        float? angle = AngleOf(style.Get(BoxStyles.FontStyle));
        string spacing = style.Length(BoxStyles.LetterSpacing, (float)style.FontSize) != 0 ? "liga0;clig0;" : "";
        string features =
            spacing + Words(style.Get(Ligatures)) + Words(style.Get(Numeric)) + Settings(style.Get(FeatureSettings));
        string variations = Settings(style.Get(VariationSettings));
        bool isSizedOptically = style.Keyword(OpticalSizing) != "none";
        string alternates = AlternatesOf(style.Get(VariantAlternates));
        return
            stretch == NormalStretch
            && angle is null
            && features.Length == 0
            && variations.Length == 0
            && isSizedOptically
            && alternates.Length == 0
            ? null
            : new FontTraits(stretch, angle, features, variations, isSizedOptically, alternates);
    }

    // Of a font that is only measured.
    internal static FontTraits? Of(CssValue stretch, CssValue style) =>
        (StretchOf(stretch), AngleOf(style)) is var (width, angle) && (width != NormalStretch || angle is not null)
            ? new FontTraits(width, angle, "", "")
            : null;

    private static float? AngleOf(CssValue style) =>
        style is CssValueList { Items: [_, CssNumeric turned, ..] } ? DegreesOf(turned) : null;

    private static string AlternatesOf(CssValue value)
    {
        if (value is CssKeyword { Name: "normal" })
            return "";
        var names = new StringBuilder();
        foreach (CssValue item in value is CssValueList list ? list.Items : [value])
            if (item is CssFunctionValue function)
                foreach (CssValue name in function.Arguments)
                    names.Append(function.Name).Append(Named).Append(name).Append(Ended);
            else
                names.Append(item).Append(Named).Append(Ended);
        return names.ToString();
    }

    internal static IEnumerable<(string Kind, string Name)> ReadAlternates(string alternates)
    {
        foreach (string item in alternates.Split(Ended, StringSplitOptions.RemoveEmptyEntries))
            if (item.Split(Named) is [var kind, var name])
                yield return (kind, name);
    }

    /// <summary>A tag's four characters with its value, and a semicolon: the settings of a font are some of these in a row.</summary>
    internal static string Setting(string tag, double value) => string.Create(CultureInfo.InvariantCulture, $"{tag}{value:R};");

    internal static string Settings(CssValue value)
    {
        if (value is not CssValueList list)
            return "";
        var settings = new StringBuilder();
        foreach (CssValue item in list.Items.Skip(list.Items.Count - MostSettings))
            if (item is CssValueList { Items: [CssString tag, CssNumeric number] } && number.IsLiteral(out double set, out _))
                settings.Append(Setting(tag.Text, set));
        return settings.ToString();
    }

    internal static IEnumerable<(string Tag, double Value)> Read(string settings)
    {
        for (int at = 0; at < settings.Length; )
        {
            int end = settings.IndexOf(';', at + 4);
            yield return (
                settings[at..(at + 4)],
                double.Parse(settings.AsSpan(at + 4, end - at - 4), CultureInfo.InvariantCulture)
            );
            at = end + 1;
        }
    }

    internal static float StretchOf(CssValue value) =>
        value switch
        {
            CssKeyword { Name: var name } => name switch
            {
                "ultra-condensed" => 50,
                "extra-condensed" => 62.5f,
                "condensed" => 75,
                "semi-condensed" => 87.5f,
                "semi-expanded" => 112.5f,
                "expanded" => 125,
                "extra-expanded" => 150,
                "ultra-expanded" => 200,
                _ => NormalStretch,
            },
            CssNumeric number when number.IsLiteral(out double percent, out _) => (float)percent,
            _ => NormalStretch,
        };

    internal static float DegreesOf(CssNumeric angle) =>
        !angle.IsLiteral(out double value, out CssUnit unit)
            ? 0
            : (float)(
                unit switch
                {
                    CssUnit.Rad => value * 180 / Math.PI,
                    CssUnit.Grad => value * 0.9,
                    CssUnit.Turn => value * 360,
                    _ => value,
                }
            );

    private static string Words(CssValue value) =>
        value switch
        {
            CssKeyword keyword => FeaturesOfKeywords.GetValueOrDefault(keyword.Name, ""),
            CssValueList list => string.Concat(list.Items.Select(Words)),
            _ => "",
        };
}
