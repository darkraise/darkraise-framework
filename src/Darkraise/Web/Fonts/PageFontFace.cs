using System.Text;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Layout.Text;

namespace Darkraise.Web.Fonts;

internal enum FontFaceStatus
{
    Unloaded,
    Loading,
    Loaded,
    Error,
}

/// <summary>What text does whose font is awaited (CSS Fonts 4 §4.9).</summary>
internal enum FontPeriod
{
    /// <summary>It takes its room and is not painted.</summary>
    Block,

    /// <summary>It is shown in the next font, until its own is there.</summary>
    Swap,

    /// <summary>It stays in the next font.</summary>
    Failure,
}

/// <summary>The least and the most of a descriptor.</summary>
internal readonly record struct FontRange(float Least, float Most)
{
    internal bool Includes(float value) => value >= Least && value <= Most;

    internal float Nearest(float value) => Math.Clamp(value, Least, Most);

    internal static FontRange Of(float one, float other) => new(Math.Min(one, other), Math.Max(one, other));
}

/// <summary>A face of a page's own font: an <c>@font-face</c> rule or a script's <c>FontFace</c>, and what became of its file.</summary>
internal sealed class PageFontFace
{
    internal const float ItalicAngle = 14;

    // The numbers of a style's alternates together: each is a feature that text is shaped with.
    private const int MostAlternates = 128;

    // Chrome's: how long text waits, where it waits at all.
    private static readonly TimeSpan ShortWait = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan LongWait = TimeSpan.FromSeconds(3);

    private readonly Dictionary<string, CssValue> _descriptors = new(StringComparer.Ordinal);
    private IReadOnlyList<(int Start, int End)>? _characters;

    private PageFontFace(string family) => Family = family;

    /// <summary>The rule it is from; null for one that a script made.</summary>
    internal CssFontFace? Rule { get; private init; }

    /// <summary>The bytes that a script gave in the place of an address.</summary>
    internal ReadOnlyMemory<byte>? Given { get; init; }

    internal string Family { get; set; }

    internal FontFaceStatus Status { get; set; }

    /// <summary>Loaded, and taken by the layout that is shown or under way.</summary>
    internal bool InUse { get; set; }

    /// <summary>What the text that awaits it does, as the page last looked.</summary>
    internal FontPeriod Period { get; set; } = FontPeriod.Swap;

    /// <summary>The source that is tried next.</summary>
    internal int NextSource { get; set; }

    /// <summary>When text asked for it first; null where only a script did.</summary>
    internal TimeSpan? AskedAt { get; set; }

    /// <summary>The file, once it is read.</summary>
    internal PageFontFile? File { get; set; }

    /// <summary>The installed font that it is, by its own name.</summary>
    internal string? Installed { get; set; }

    /// <summary>It came after its text had settled for another font.</summary>
    internal bool IsLate { get; set; }

    /// <summary>The object that stands for it in scripts.</summary>
    internal object? Shown { get; set; }

    internal bool IsReady => Status == FontFaceStatus.Loaded && !IsLate;

    internal IReadOnlyList<CssValue> Sources =>
        _descriptors.GetValueOrDefault("src") is CssValueList { Separator: CssSeparator.Comma } list ? list.Items : [];

    internal FontRange Weight { get; private set; } = new(400, 400);

    /// <summary>Whether it says its weights; one that does not has all that its font has.</summary>
    internal bool HasWeight => HasOwn("font-weight");

    internal bool HasStretch => HasOwn("font-stretch");

    internal bool HasStyle => HasOwn("font-style");

    private bool HasOwn(string descriptor) =>
        _descriptors.GetValueOrDefault(descriptor) is { } value and not CssKeyword { Name: "auto" };

    internal FontRange Stretch { get; private set; } = new(FontTraits.NormalStretch, FontTraits.NormalStretch);

    /// <summary>How far its letters lean, in degrees.</summary>
    internal FontRange Slope { get; private set; }

    internal bool IsItalic { get; private set; }

    internal float SizeAdjust { get; private set; } = 1;

    internal float? Ascent { get; private set; }

    internal float? Descent { get; private set; }

    internal float? LineGap { get; private set; }

    internal string Features { get; private set; } = "";

    internal string Variations { get; private set; } = "";

    /// <summary>The features of the alternate glyphs that a style names (<see cref="FontTraits.Alternates"/>).</summary>
    internal string FeaturesOf(string alternates)
    {
        if (alternates.Length == 0)
            return "";
        var features = new StringBuilder();
        int count = 0;
        foreach ((string kind, string name) in FontTraits.ReadAlternates(alternates))
        {
            if (kind == "historical-forms")
                features.Append(FontTraits.Setting("hist", 1));
            int[] numbers = Rule?.FeatureValues?.NumbersOf(kind, name) ?? [];
            if (numbers.Length == 0 || (count += numbers.Length) > MostAlternates)
                continue;
            switch (kind)
            {
                case "styleset":
                    foreach (int set in numbers)
                        if (set is >= 1 and <= 20)
                            features.Append(FontTraits.Setting($"ss{set:00}", 1));
                    break;
                case "character-variant":
                    if (numbers is [>= 1 and <= 99, ..] and { Length: <= 2 })
                        features.Append(FontTraits.Setting($"cv{numbers[0]:00}", numbers.Length > 1 ? numbers[1] : 1));
                    break;
                case "stylistic":
                    features.Append(FontTraits.Setting("salt", numbers[0]));
                    break;
                case "swash":
                    features.Append(FontTraits.Setting("swsh", numbers[0])).Append(FontTraits.Setting("cswh", numbers[0]));
                    break;
                case "ornaments":
                    features.Append(FontTraits.Setting("ornm", numbers[0]));
                    break;
                case "annotation":
                    features.Append(FontTraits.Setting("nalt", numbers[0]));
                    break;
            }
        }
        return features.ToString();
    }

    internal static PageFontFace? Of(CssFontFace rule)
    {
        if (rule.Family is not { } family)
            return null;
        var face = new PageFontFace(family) { Rule = rule };
        foreach ((string name, CssValue value) in rule.Descriptors)
            face.Set(name, value);
        return face.Sources.Count == 0 ? null : face;
    }

    internal static PageFontFace OfScript(string family, ReadOnlyMemory<byte>? given) => new(family) { Given = given };

    internal CssValue? Get(string descriptor) => _descriptors.GetValueOrDefault(descriptor);

    internal void Set(string descriptor, CssValue value)
    {
        if (descriptor == "font-width")
            descriptor = "font-stretch";
        _descriptors[descriptor] = value;
        switch (descriptor)
        {
            case "font-weight":
                Weight = RangeOf(value, WeightOf);
                break;
            case "font-stretch":
                Stretch = RangeOf(value, FontTraits.StretchOf);
                break;
            case "font-style":
                IsItalic = value is CssKeyword { Name: "italic" };
                Slope = value switch
                {
                    CssKeyword { Name: "italic" or "oblique" } => new(ItalicAngle, ItalicAngle),
                    CssValueList { Items: [_, CssNumeric from, CssNumeric to] } => FontRange.Of(
                        FontTraits.DegreesOf(from),
                        FontTraits.DegreesOf(to)
                    ),
                    CssValueList { Items: [_, CssNumeric one] } => new(FontTraits.DegreesOf(one), FontTraits.DegreesOf(one)),
                    _ => default,
                };
                break;
            case "unicode-range":
                _characters = (value as CssUnicodeRanges)?.Ranges;
                break;
            case "size-adjust":
                SizeAdjust = Fraction(value) ?? 1;
                break;
            case "ascent-override":
                Ascent = Fraction(value);
                break;
            case "descent-override":
                Descent = Fraction(value);
                break;
            case "line-gap-override":
                LineGap = Fraction(value);
                break;
            case "font-feature-settings":
                Features = FontTraits.Settings(value);
                break;
            case "font-variation-settings":
                Variations = FontTraits.Settings(value);
                break;
        }
    }

    internal int RangeCount => _characters?.Count ?? 0;

    internal bool Covers(int codePoint)
    {
        if (_characters is null)
            return true;
        foreach ((int start, int end) in _characters)
            if (codePoint >= start && codePoint <= end)
                return true;
        return false;
    }

    internal FontPeriod PeriodAt(TimeSpan now)
    {
        if (AskedAt is not { } asked)
            return FontPeriod.Swap;
        TimeSpan waited = now - asked;
        return (_descriptors.GetValueOrDefault("font-display") as CssKeyword)?.Name switch
        {
            "swap" => FontPeriod.Swap,
            "fallback" => waited < ShortWait ? FontPeriod.Block
            : waited < LongWait ? FontPeriod.Swap
            : FontPeriod.Failure,
            "optional" => waited < ShortWait ? FontPeriod.Block : FontPeriod.Failure,
            _ => waited < LongWait ? FontPeriod.Block : FontPeriod.Swap,
        };
    }

    /// <summary>When the next period begins; null in the last one.</summary>
    internal TimeSpan? NextPeriodAfter(TimeSpan now)
    {
        if (AskedAt is not { } asked || Status != FontFaceStatus.Loading)
            return null;
        FontPeriod period = PeriodAt(now);
        foreach (TimeSpan wait in (ReadOnlySpan<TimeSpan>)[ShortWait, LongWait])
            if (asked + wait > now && PeriodAt(asked + wait) != period)
                return asked + wait;
        return null;
    }

    private static FontRange RangeOf(CssValue value, Func<CssValue, float> read) =>
        value is CssValueList { Items: [var from, var to] } ? FontRange.Of(read(from), read(to)) : new(read(value), read(value));

    private static float WeightOf(CssValue value) =>
        value switch
        {
            CssKeyword { Name: "bold" } => 700,
            CssNumeric number when number.IsLiteral(out double weight, out _) => (float)Math.Clamp(weight, 1, 1000),
            _ => 400,
        };

    private static float? Fraction(CssValue value) =>
        value is CssNumeric number && number.IsLiteral(out double percent, out _) && double.IsFinite(percent)
            ? (float)Math.Min(percent / 100, MostAdjust)
            : null;

    // More than a page needs, and a size that stays a number.
    private const double MostAdjust = 100;
}
