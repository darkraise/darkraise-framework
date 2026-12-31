using System.Globalization;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Values;
using Darkraise.Layout;
using Darkraise.Text.Html.Core;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>The file an image shows, and the pixels of it that are one CSS pixel; no source for an image that names none.</summary>
internal readonly record struct ImageChoice(string? Source, float Density = 1)
{
    /// <summary>Gets what the source starts from: the page's base when it was chosen (<see cref="PageIdentity.BaseSource"/>).</summary>
    public string? From { get; init; }

    /// <summary>Gets whose cookies go along when the server has to let the page read it; null when it is not asked.</summary>
    public NetworkCredentials? Cors { get; init; }
}

/// <summary>
/// Chooses among the files that an image's <c>srcset</c> and <c>sizes</c>, and the <c>source</c> elements of a
/// <c>picture</c> around it, name for a screen (HTML §4.8.4.3), as Chrome does.
/// </summary>
internal static class ImageCandidates
{
    // More than any page writes; each is looked at again whenever the image is.
    private const int MaxCandidates = 256;

    // Below this an image is larger than any layout is; it counts as no density, which changes no size.
    private const double MinDensity = 1e-4;

    private readonly record struct Candidate(string Address, double? Width, double Density);

    public static ImageChoice Choose(HtmlElement image, CssMedia media)
    {
        if (SourceOf(image, media) is var (_, choice))
            return choice;
        string? src = image.GetAttributeValue(ReplacedLayout.SourceAttribute(image));
        return image.LocalName == "img" ? Pick(image, src, media) : new ImageChoice(src);
    }

    // The source element of a picture that its image shows, and the file of it.
    private static (HtmlElement Source, ImageChoice Choice)? SourceOf(HtmlElement image, CssMedia media)
    {
        if (image.LocalName == "img" && image.ParentNode is HtmlElement { LocalName: "picture" } picture)
            foreach (HtmlElement source in picture.ChildNodes.OfType<HtmlElement>())
            {
                if (ReferenceEquals(source, image))
                    break;
                if (
                    source.LocalName == "source"
                    && Fits(source, media)
                    && Pick(source, null, media) is { Source: not null } found
                )
                    return (source, found);
            }
        return null;
    }

    /// <summary>The source element whose width and height an image has: the one it shows, where it names a side.</summary>
    public static HtmlElement? SidesOf(HtmlElement image, CssMedia media) =>
        SourceOf(image, media) is var (source, _) && (source.HasAttribute("width") || source.HasAttribute("height"))
            ? source
            : null;

    private static bool Fits(HtmlElement source, CssMedia media)
    {
        if (
            source.GetAttributeValue("type")?.Split(';')[0].Trim().ToLowerInvariant() is { Length: > 0 } type
            && !MediaTypes.IsShownImage(type)
        )
            return false;
        return source.GetAttributeValue("media") is not { Length: > 0 } query
            || MediaQueryList.Parse(CssDeclarationParser.Components(query)).Matches(media);
    }

    private static ImageChoice Pick(HtmlElement element, string? src, CssMedia media)
    {
        if (element.GetAttributeValue("srcset") is not { } set || Read(set) is not { Count: > 0 } candidates)
            return new ImageChoice(src);
        if (candidates.Exists(candidate => candidate.Width is not null))
        {
            double size = Math.Max(SizeOf(element.GetAttributeValue("sizes"), media), 1);
            for (int i = 0; i < candidates.Count; i++)
                if (candidates[i].Width is { } width)
                    candidates[i] = candidates[i] with { Density = width / size };
        }
        else if (!string.IsNullOrEmpty(src))
            candidates.Add(new Candidate(src, null, 1));
        // The first of those that are as dense stands.
        List<Candidate> sorted =
        [
            .. candidates.DistinctBy(candidate => candidate.Density).OrderBy(candidate => candidate.Density),
        ];
        double ratio = media.DevicePixelRatio;
        int at = 0;
        for (; at < sorted.Count - 1; at++)
        {
            double next = sorted[at + 1].Density;
            if (next < ratio)
                continue;
            double current = sorted[at].Density;
            if (ratio <= 1 && ratio > current || ratio >= Math.Sqrt(current * next))
                at++;
            break;
        }
        return new ImageChoice(sorted[at].Address, sorted[at].Density < MinDensity ? 0 : (float)sorted[at].Density);
    }

    // HTML §4.8.4.3.8: "a.png 1x, b.png 2x" or "a.png 480w, b.png 960w".
    private static List<Candidate> Read(string set)
    {
        var candidates = new List<Candidate>();
        ReadOnlySpan<char> rest = set;
        while (candidates.Count < MaxCandidates)
        {
            rest = rest.TrimStart(" \t\n\f\r,");
            if (rest.IsEmpty)
                break;
            int end = rest.IndexOfAny(" \t\n\f\r");
            ReadOnlySpan<char> address = end < 0 ? rest : rest[..end];
            rest = rest[address.Length..];
            ReadOnlySpan<char> descriptors = "";
            if (address.EndsWith(","))
                address = address.TrimEnd(',');
            else
            {
                int comma = CommaIn(rest);
                descriptors = rest[..comma];
                rest = rest[comma..];
            }
            if (Described(address.ToString(), descriptors.Trim(" \t\n\f\r")) is { } candidate)
                candidates.Add(candidate);
        }
        return candidates;
    }

    // Where the comma after a candidate's descriptors stands: none in brackets counts.
    private static int CommaIn(ReadOnlySpan<char> text)
    {
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
            switch (text[i])
            {
                case '(':
                    depth++;
                    break;
                case ')' when depth > 0:
                    depth--;
                    break;
                case ',' when depth == 0:
                    return i;
            }
        return text.Length;
    }

    // One of a width, a density or, which nothing uses, a height beside a width; null for any other.
    private static Candidate? Described(string address, ReadOnlySpan<char> descriptors)
    {
        double? width = null;
        double? density = null;
        foreach (Range part in descriptors.SplitAny(" \t\n\f\r"))
        {
            ReadOnlySpan<char> descriptor = descriptors[part];
            if (descriptor.IsEmpty)
                continue;
            if (!double.TryParse(descriptor[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                return null;
            if (!double.IsFinite(value) || value < 0)
                return null;
            switch (descriptor[^1])
            {
                case 'w' when width is null && density is null && value > 0:
                    width = value;
                    break;
                case 'x' when width is null && density is null:
                    density = value;
                    break;
                case 'h' when density is null && value > 0:
                    break;
                default:
                    return null;
            }
        }
        return new Candidate(address, width, density ?? 1);
    }

    // The width in CSS pixels that an image is expected to have: of the first size whose condition holds, else the window's.
    private static double SizeOf(string? sizes, CssMedia media)
    {
        if (string.IsNullOrWhiteSpace(sizes))
            return media.ViewportWidth;
        // Relative units use the initial font size, as in a media query.
        var context = new CssLengthContext(16, 16, 8, 8, media.ViewportWidth, media.ViewportHeight);
        foreach (List<CssComponentValue> size in ConditionReader.SplitCommas(CssDeclarationParser.Components(sizes)))
        {
            int last = size.FindLastIndex(value => value is not CssToken { Kind: CssTokenKind.Whitespace });
            if (last < 0)
                continue;
            if (CssGrammar.Length(new CssValueReader([size[last]]), nonNegative: true) is not { } length)
                continue;
            if (last > 0 && !MediaQueryList.Parse(size[..last]).Matches(media))
                continue;
            return length.Resolve(context, 0);
        }
        return media.ViewportWidth;
    }
}
