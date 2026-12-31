using Darkraise.Imaging;
using Darkraise.Text.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Text.FontCollections;

/// <summary>
/// Fonts by family. It finds the face of a family that is nearest to a style, a stand-in for a family that is missing, and
/// the further fonts a text needs. The fonts' files are read when they are used. A collection never changes and may be shared
/// between threads.
/// </summary>
public sealed class FontCollection
{
    // Fonts added to a text for the characters its own font lacks.
    private const int MaxFallbacks = 24;

    private const int EmojiPresentation = 0xFE0F;
    private const int FirstPictograph = 0x1F000;

    // Windows' numbers for Japanese, Chinese (simplified and traditional) and Korean, in which families have second names.
    private static readonly int[] Languages = [0x0411, 0x0804, 0x0404, 0x0412];

    private static readonly Lazy<FontCollection> LazySystem = new(() => new FontCollectionBuilder().AddSystemFonts().Build());

    private readonly Dictionary<string, List<CollectionFont>> _families = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<CollectionFont, CharacterRanges> _characters = [];

    // Every family, those of the last resort at the end.
    private readonly string[] _proportionalFirst;
    private readonly string[] _monospacedFirst;

    internal FontCollection(CollectionFont[] fonts, string[] skipped)
    {
        Fonts = fonts;
        SkippedFiles = skipped;
        foreach (CollectionFont font in fonts)
        {
            _families.TryAdd(font.Family, []);
            _families[font.Family].Add(font);
        }

        Families = [.. _families.Keys.Order(StringComparer.OrdinalIgnoreCase)];
        _proportionalFirst = [.. Families.OrderBy(FamilyNames.IsLastResort).ThenBy(IsMonospaced)];
        _monospacedFirst = [.. Families.OrderBy(FamilyNames.IsLastResort).ThenByDescending(IsMonospaced)];
        // A name of one style, such as Arial Black, or of another language finds the font unless a family has it.
        foreach (
            IGrouping<string, CollectionFont> named in fonts
                .SelectMany(font => OtherNames(font.Info.Names).Select(name => (Name: name, Font: font)))
                .Distinct()
                .GroupBy(pair => pair.Name, pair => pair.Font, StringComparer.OrdinalIgnoreCase)
        )
        {
            _families.TryAdd(named.Key, [.. named]);
        }
    }

    /// <summary>The fonts installed when it is first used.</summary>
    public static FontCollection System => LazySystem.Value;

    /// <summary>Every font, in the order they were added.</summary>
    public IReadOnlyList<CollectionFont> Fonts { get; }

    /// <summary>The families, by name.</summary>
    public IReadOnlyList<string> Families { get; }

    /// <summary>The files that could not be read, each with the reason.</summary>
    public IReadOnlyList<string> SkippedFiles { get; }

    /// <summary>Whether a family, or a font of that full or PostScript name, is there. Case does not matter.</summary>
    /// <param name="family">The name.</param>
    /// <returns>True when it is.</returns>
    public bool Contains(string family)
    {
        ArgumentNullException.ThrowIfNull(family);
        return _families.ContainsKey(family.Trim());
    }

    /// <summary>
    /// The font for a style of a family. For a family that is missing it is one of the same widths, else a common font of the
    /// same kind, else any.
    /// </summary>
    /// <param name="family">The family's name, a font's full or PostScript name, or a CSS name such as <c>serif</c>.</param>
    /// <param name="request">The style.</param>
    /// <returns>The font, or null when the collection is empty.</returns>
    public FontMatch? Match(string family, FontRequest request = default)
    {
        ArgumentNullException.ThrowIfNull(family);
        if (request == default)
        {
            request = new FontRequest();
        }

        family = family.Trim();
        if (_families.TryGetValue(family, out List<CollectionFont>? own))
        {
            return new FontMatch(Nearest(own, request), request, isSubstitute: false);
        }

        IEnumerable<string> others = FamilyNames
            .StandIns(family)
            .Concat(FamilyNames.StandIns("sans-serif"))
            .Concat(_proportionalFirst);
        foreach (string other in others)
        {
            if (_families.TryGetValue(other, out List<CollectionFont>? found))
            {
                return new FontMatch(Nearest(found, request), request, isSubstitute: true);
            }
        }

        return null;
    }

    /// <summary>
    /// The fonts a text needs: that of <see cref="Match"/> first, then one for the characters it lacks, and so on.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="family">The family's name.</param>
    /// <param name="request">The style.</param>
    /// <param name="language">
    /// The text's language as a BCP 47 tag, or null. It decides between the fonts for Chinese, Japanese and Korean.
    /// </param>
    /// <param name="cancellationToken">Stops the search.</param>
    /// <returns>The fonts; empty when the collection is. A character no font has adds none.</returns>
    public IReadOnlyList<FontMatch> MatchText(
        string text,
        string family,
        FontRequest request = default,
        string? language = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        if (Match(family, request) is not { } first)
        {
            return [];
        }

        if (request == default)
        {
            request = new FontRequest();
        }

        string[] order = first.Font.Info.Style.IsMonospaced ? _monospacedFirst : _proportionalFirst;
        List<FontMatch> found = [first];
        CharacterRanges own = Characters(first.Font, cancellationToken);
        var missing = new List<(int CodePoint, bool IsEmoji)>();
        var seen = new HashSet<int>();
        for (int i = 0; i < text.Length; )
        {
            int codePoint = Utf16.Read(text, i, out int width);
            i += width;
            bool isEmoji = i < text.Length && text[i] == EmojiPresentation;
            // An emoji is wanted in colour even where the text's font has it.
            if (
                !UnicodeFunctions.IsDefaultIgnorable(codePoint)
                && codePoint >= ' '
                && (isEmoji || !own.Contains(codePoint))
                && seen.Add(isEmoji ? ~codePoint : codePoint)
            )
            {
                missing.Add((codePoint, isEmoji || codePoint >= FirstPictograph && codePoint < 0x20000));
            }
        }

        var searched = new List<(CharacterRanges Characters, bool IsEmoji)>();
        CharacterRanges? all = null;
        foreach ((int codePoint, bool isEmoji) in missing)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (found.Count > MaxFallbacks)
            {
                break;
            }

            if (searched.Exists(font => font.IsEmoji == isEmoji && font.Characters.Contains(codePoint)))
            {
                continue;
            }

            bool isInOwn = own.Contains(codePoint);
            UnicodeScript script = UnicodeProperties.GetScript(codePoint);
            IEnumerable<string> families = FamilyNames.For(script, isEmoji, language);
            bool isFound = false;
            foreach (
                string name in isInOwn || all?.Contains(codePoint) == false
                    ? families
                    : families.Concat(order).Distinct(StringComparer.OrdinalIgnoreCase)
            )
            {
                if (!_families.TryGetValue(name, out List<CollectionFont>? fonts))
                {
                    continue;
                }

                CollectionFont font = Nearest(fonts, request);
                CharacterRanges ranges = Characters(font, cancellationToken);
                if (ranges.Contains(codePoint))
                {
                    isFound = true;
                    searched.Add((ranges, isEmoji));
                    if (!found.Exists(match => match.Font == font))
                    {
                        found.Add(new FontMatch(font, request, isSubstitute: true));
                    }

                    break;
                }
            }

            // The search has read a font of every family, so what none of them has need not be looked for in each.
            if (!isFound && !isInOwn)
            {
                all ??= CharacterRanges.Union(
                    order.Select(name => Characters(Nearest(_families[name], request), cancellationToken))
                );
            }
        }

        return found;
    }

    // CSS Fonts 4, section 5.2: the width first, then the slant, then the weight.
    private static CollectionFont Nearest(List<CollectionFont> fonts, FontRequest request) =>
        fonts.MinBy(font =>
            (
                WidthDistance(font, request.Width),
                font.IsSlanted == request.IsItalic || (request.IsItalic && CanSlant(font)) ? 0 : 1,
                WeightDistance(font, request.Weight)
            )
        )!;

    private static bool CanSlant(CollectionFont font) =>
        font.Axis("ital") is { Maximum: > 0 } || font.Axis("slnt") is { Minimum: < 0 };

    // A narrower request takes the narrower fonts first, a wider one the wider.
    private static int WidthDistance(CollectionFont font, int width)
    {
        if (font.Axis("wdth") is not null)
        {
            return 0;
        }

        int distance = font.Info.Style.WidthClass - width;
        return width <= 5 == distance <= 0 ? Math.Abs(distance) : 10 + Math.Abs(distance);
    }

    // From 400 to 500 the weights up to 500 come first, then the lighter; below 400 the lighter, above 500 the heavier.
    private static float WeightDistance(CollectionFont font, int weight)
    {
        float own = font.Axis("wght") is { } axis ? Math.Clamp(weight, axis.Minimum, axis.Maximum) : font.Weight;
        float distance = own - weight;
        bool isFirst = weight switch
        {
            < 400 => distance <= 0,
            <= 500 => distance >= 0 && own <= 500,
            _ => distance >= 0,
        };
        bool isSecond = weight is >= 400 and <= 500 && distance < 0;
        return Math.Abs(distance)
            + (
                isFirst ? 0
                : isSecond ? 1000
                : 2000
            );
    }

    private static IEnumerable<string> OtherNames(FontNames names) =>
        new[] { names.Family, names.FullName, names.PostScriptName }
            .Concat(Languages.SelectMany(language => new[] { names.GetName(16, language), names.GetName(1, language) }))
            .OfType<string>()
            .Where(name => name.Length > 0);

    private bool IsMonospaced(string family) => _families[family][0].Info.Style.IsMonospaced;

    private CharacterRanges Characters(CollectionFont font, CancellationToken cancellationToken)
    {
        lock (_characters)
        {
            if (_characters.TryGetValue(font, out CharacterRanges? kept))
            {
                return kept;
            }
        }

        CharacterRanges read;
        try
        {
            read = CharacterRanges.Of(font.Load(cancellationToken), cancellationToken);
        }
        catch (Exception error) when (error is FileFormatException or IOException or UnauthorizedAccessException)
        {
            read = CharacterRanges.None;
        }

        lock (_characters)
        {
            _characters[font] = read;
        }

        return read;
    }
}
