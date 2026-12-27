using System.Globalization;
using System.Xml.Linq;
using Darkraise.Documents.FictionBook;

namespace Darkraise.Documents.Comics;

/// <summary>What the <c>ComicInfo.xml</c> of a comic says, which most programs for comics write and read.</summary>
public sealed class ComicInfo
{
    private const int MaxPages = 100_000;

    // The relator codes know a colourist and who drew the cover; all other artists are illustrators.
    private static readonly (string Name, string Role)[] s_roles =
    [
        ("Writer", BookContributor.Author),
        ("Penciller", "ill"),
        ("Inker", "ill"),
        ("Colorist", "clr"),
        ("Letterer", "ill"),
        ("CoverArtist", "cov"),
        ("Editor", "edt"),
        ("Translator", "trl"),
    ];

    private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, ComicPageInfo> _pages = [];

    private ComicInfo(XElement root)
    {
        foreach (XElement element in root.Elements())
        {
            if (element.HasElements)
                continue;
            if (element.Value.Trim() is { Length: > 0 } value)
                _values.TryAdd(element.Name.LocalName, value);
        }

        foreach (XElement page in root.Elements().Where(one => one.Name.LocalName == "Pages").Elements().Take(MaxPages))
        {
            if (NumberOf((string?)page.Attribute("Image")) is not { } image)
                continue;
            _pages[image] = new ComicPageInfo(
                (string?)page.Attribute("Type") ?? "Story",
                bool.TryParse((string?)page.Attribute("DoublePage"), out bool isDouble) && isDouble,
                (string?)page.Attribute("Bookmark") is { Length: > 0 } bookmark ? bookmark : null
            );
        }
    }

    /// <summary>All that is told of the whole comic, by the names of the format, such as <c>StoryArc</c>.</summary>
    public IReadOnlyDictionary<string, string> Values => _values;

    /// <summary>What is told of single pages, by their place from 0 on.</summary>
    public IReadOnlyDictionary<int, ComicPageInfo> Pages => _pages;

    /// <summary>The series.</summary>
    public string? Series => _values.GetValueOrDefault("Series");

    /// <summary>The number of the issue in the series as it is written, which need not be a number.</summary>
    public string? Number => _values.GetValueOrDefault("Number");

    /// <summary>Whether the pages go from right to left, as those of a manga do.</summary>
    public bool IsRightToLeft => _values.GetValueOrDefault("Manga") == "YesAndRightToLeft";

    internal static ComicInfo? Read(byte[] file)
    {
        XElement? root = LooseXml.Read(
            FictionBookText.Decode(file),
            XNamespace.None,
            isHtml: false,
            out _,
            CancellationToken.None
        );
        return root?.Name.LocalName == "ComicInfo" ? new ComicInfo(root) : null;
    }

    internal BookMetadata ToMetadata(string? fallbackTitle)
    {
        string? title =
            _values.GetValueOrDefault("Title")
            ?? (
                Series is null ? fallbackTitle
                : Number is null ? Series
                : $"{Series} #{Number}"
            );
        return new BookMetadata
        {
            Title = title,
            Contributors =
            [
                .. s_roles.SelectMany(role => ListOf(role.Name).Select(name => new BookContributor(name, role.Role))).Distinct(),
            ],
            Languages = _values.GetValueOrDefault("LanguageISO") is { } language ? [language] : [],
            Identifiers = _values.GetValueOrDefault("GTIN") is { } number ? [new BookIdentifier(number, "GTIN")] : [],
            Subjects = [.. ListOf("Genre").Concat(ListOf("Tags")).Distinct(StringComparer.OrdinalIgnoreCase)],
            Description = _values.GetValueOrDefault("Summary"),
            Publisher = _values.GetValueOrDefault("Publisher"),
            Published = DateOf(),
            Series = Series is null
                ? null
                : new BookSeries(
                    Series,
                    double.TryParse(Number, NumberStyles.Float, CultureInfo.InvariantCulture, out double position)
                    && double.IsFinite(position)
                        ? position
                        : null
                ),
        };
    }

    private string[] ListOf(string name) =>
        (_values.GetValueOrDefault(name) ?? "").Split(
            ',',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
        );

    private string? DateOf()
    {
        if (NumberOf(_values.GetValueOrDefault("Year")) is not (> 0 and < 10000 and int year))
            return null;
        string text = year.ToString("0000", CultureInfo.InvariantCulture);
        if (NumberOf(_values.GetValueOrDefault("Month")) is not (>= 1 and <= 12 and int month))
            return text;
        text += month.ToString("'-'00", CultureInfo.InvariantCulture);
        return NumberOf(_values.GetValueOrDefault("Day")) is { } day && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            ? text + day.ToString("'-'00", CultureInfo.InvariantCulture)
            : text;
    }

    private static int? NumberOf(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : null;
}

/// <summary>What is told of a page of a comic.</summary>
/// <param name="Type">What it shows, by the names of the format: <c>Story</c>, <c>FrontCover</c>, <c>Advertisement</c>.</param>
/// <param name="IsDoublePage">Whether it is two pages in one picture.</param>
/// <param name="Bookmark">What a table of contents calls it; null when it is not in one.</param>
public sealed record ComicPageInfo(string Type, bool IsDoublePage, string? Bookmark);
