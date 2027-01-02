using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Darkraise.Documents.Rendering;

/// <summary>
/// Gives drawings the pictures of the book they name, which the page runtime does not fetch for them. A drawing that is
/// nothing but one picture, as most covers are, becomes an <c>img</c> element.
/// </summary>
internal static class SvgPictures
{
    // For all that is read for the drawings of a document and written into them.
    private const int MaxTotal = 32 << 20;

    /// <summary>Gives a drawing that is a file of its own as the address of a picture that has all its parts.</summary>
    /// <returns>The address; null when the file can be used as it is.</returns>
    internal static string? AddressOf(
        string svg,
        XNamespace html,
        Func<string, byte[]?> read,
        CancellationToken cancellationToken
    )
    {
        if (LooseXml.Read(svg, "http://www.w3.org/2000/svg", isHtml: false, out _, cancellationToken) is not { } root)
            return null;
        var around = new XElement(html + "body", root);
        string before = around.ToString(SaveOptions.DisableFormatting);
        Settle(around, html, read, cancellationToken);
        if (around.Elements().FirstOrDefault() is not { } settled)
            return null;
        if (settled.Name == html + "img")
            return (string?)settled.Attribute("src");
        string after = around.ToString(SaveOptions.DisableFormatting);
        return after == before
            ? null
            : "data:image/svg+xml;base64,"
                + Convert.ToBase64String(Encoding.UTF8.GetBytes(settled.ToString(SaveOptions.DisableFormatting)));
    }

    /// <summary>Changes the drawings of a document.</summary>
    /// <param name="root">The document.</param>
    /// <param name="html">The namespace of its elements.</param>
    /// <param name="read">Gives the bytes of the file that a reference in the document names; null for none.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal static void Settle(XElement root, XNamespace html, Func<string, byte[]?> read, CancellationToken cancellationToken)
    {
        int left = MaxTotal;
        var known = new Dictionary<string, string?>(StringComparer.Ordinal);
        var pictures = new Dictionary<XElement, XNode[]>();
        foreach (XElement svg in root.Descendants().Where(element => IsNamed(element, "svg")).ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (svg.Ancestors().Any(above => IsNamed(above, "svg")))
                continue;
            if (AsPicture(svg, html) is { } picture)
            {
                pictures.Add(svg, [picture]);
                continue;
            }

            foreach (XElement image in svg.Descendants().Where(element => IsNamed(element, "image")))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (ReferenceOf(image) is not { } href || IsPart(href.Value))
                    continue;
                if (!known.TryGetValue(href.Value, out string? data))
                {
                    if (left == 0)
                        continue;
                    byte[]? bytes = read(href.Value);
                    left -= Math.Min(left, bytes?.Length ?? 0);
                    if (left > 0 && bytes is not null && KindOf(bytes) is { } kind)
                        data = $"data:{kind};base64,{Convert.ToBase64String(bytes)}";
                    known.Add(href.Value, data);
                }

                if (data is null || data.Length > left)
                    continue;
                left -= data.Length;
                href.Value = data;
            }
        }

        TreeChanges.Apply(pictures);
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
