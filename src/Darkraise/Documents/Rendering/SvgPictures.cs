using System.Globalization;
using System.Xml.Linq;

namespace Darkraise.Documents.Rendering;

/// <summary>
/// Gives drawings the pictures of the book they name, which the page runtime does not fetch for them. A drawing that is
/// nothing but one picture, as most covers are, becomes an <c>img</c> element.
/// </summary>
internal static class SvgPictures
{
    private const int MaxPicture = 8 << 20;
    private const int MaxTotal = 32 << 20;

    /// <summary>Changes the drawings of a document.</summary>
    /// <param name="root">The document.</param>
    /// <param name="html">The namespace of its elements.</param>
    /// <param name="read">Gives the bytes of the file that a reference in the document names; null for none.</param>
    internal static void Settle(XElement root, XNamespace html, Func<string, byte[]?> read)
    {
        int total = 0;
        foreach (XElement svg in root.Descendants().Where(element => IsNamed(element, "svg")).ToArray())
        {
            if (svg.Ancestors().Any(above => IsNamed(above, "svg")))
                continue;
            if (AsPicture(svg, html) is { } picture)
            {
                svg.ReplaceWith(picture);
                continue;
            }

            foreach (XElement image in svg.Descendants().Where(element => IsNamed(element, "image")))
            {
                if (
                    ReferenceOf(image) is not { } href
                    || IsPart(href.Value)
                    || read(href.Value) is not { Length: <= MaxPicture } bytes
                )
                    continue;
                if (KindOf(bytes) is not { } kind || (total += bytes.Length) > MaxTotal)
                    continue;
                href.Value = $"data:{kind};base64,{Convert.ToBase64String(bytes)}";
            }
        }
    }

    private static XElement? AsPicture(XElement svg, XNamespace html)
    {
        XElement? image = null;
        // Groups without a look of their own may stand around the picture.
        for (XElement at = svg; image is null; )
        {
            XElement[] children = [.. at.Elements().Where(child => !IsNamed(child, "title") && !IsNamed(child, "desc"))];
            if (children is not [{ } only])
                return null;
            if (IsNamed(only, "image"))
                image = only;
            else if (IsNamed(only, "g") && !only.HasAttributes)
                at = only;
            else
                return null;
        }

        if (ReferenceOf(image) is not { } href || IsPart(href.Value))
            return null;
        if (
            image
                .Attributes()
                .Any(a => a.Name.LocalName is "transform" or "clip-path" or "mask" or "filter" or "opacity" or "style")
        )
            return null;
        (double Width, double Height)? size = SizeOf((string?)svg.Attribute("viewBox"));
        if (!IsWhole(image, "x", 0, isPlace: true) || !IsWhole(image, "y", 0, isPlace: true))
            return null;
        if (!IsWhole(image, "width", size?.Width) || !IsWhole(image, "height", size?.Height))
            return null;

        string fits = (string?)svg.Attribute("preserveAspectRatio") ?? "";
        var css = new List<string>
        {
            "object-fit: "
                + (
                    fits.Contains("none", StringComparison.Ordinal) ? "fill"
                    : fits.Contains("slice", StringComparison.Ordinal) ? "cover"
                    : "contain"
                ),
        };
        if (size is { } ratio)
            css.Add(string.Create(CultureInfo.InvariantCulture, $"aspect-ratio: {ratio.Width} / {ratio.Height}"));
        foreach (string side in (string[])["width", "height"])
            if (LengthOf((string?)svg.Attribute(side)) is { } length)
                css.Add($"{side}: {length}");
        if ((string?)svg.Attribute("style") is { } own)
            css.Add(own);
        var picture = new XElement(
            html + "img",
            new XAttribute("src", href.Value),
            new XAttribute("alt", ((string?)svg.Elements().FirstOrDefault(child => IsNamed(child, "title")) ?? "").Trim()),
            new XAttribute("style", string.Join("; ", css))
        );
        foreach (string name in (string[])["id", "class"])
            if ((string?)svg.Attribute(name) is { } value)
                picture.SetAttributeValue(name, value);
        return picture;
    }

    // Whether the picture lies where the drawing does and is as large.
    private static bool IsWhole(XElement image, string name, double? whole, bool isPlace = false)
    {
        string? text = ((string?)image.Attribute(name))?.Trim();
        if (text is null || (!isPlace && text == "100%"))
            return true;
        if (text.EndsWith("px", StringComparison.OrdinalIgnoreCase))
            text = text[..^2];
        return TryRead(text, out double value) && whole is { } full && Math.Abs(value - full) <= 1;
    }

    private static (double Width, double Height)? SizeOf(string? viewBox)
    {
        string[] parts = (viewBox ?? "").Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
        return
            parts.Length == 4
            && TryRead(parts[0], out double x)
            && TryRead(parts[1], out double y)
            && TryRead(parts[2], out double width)
            && TryRead(parts[3], out double height)
            && x == 0
            && y == 0
            && width > 0
            && height > 0
            ? (width, height)
            : null;
    }

    private static string? LengthOf(string? value)
    {
        value = value?.Trim();
        if (string.IsNullOrEmpty(value))
            return null;
        string number = value.TrimEnd('%');
        string unit = value.Length == number.Length ? "px" : "%";
        if (number.EndsWith("px", StringComparison.OrdinalIgnoreCase))
            number = number[..^2];
        return TryRead(number, out double length) && length >= 0
            ? string.Create(CultureInfo.InvariantCulture, $"{length}{unit}")
            : null;
    }

    private static bool TryRead(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static bool IsNamed(XElement element, string name) =>
        element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase);

    private static XAttribute? ReferenceOf(XElement image) =>
        image.Attributes().FirstOrDefault(a => a.Name.LocalName == "href" && !a.IsNamespaceDeclaration);

    private static bool IsPart(string href) =>
        href.TrimStart() is var start && (start.StartsWith('#') || start.StartsWith("data:", StringComparison.OrdinalIgnoreCase));

    private static string? KindOf(byte[] bytes) =>
        bytes switch
        {
            [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
            [0x89, (byte)'P', (byte)'N', (byte)'G', ..] => "image/png",
            [(byte)'G', (byte)'I', (byte)'F', (byte)'8', ..] => "image/gif",
            [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] =>
                "image/webp",
            _ => null,
        };
}
