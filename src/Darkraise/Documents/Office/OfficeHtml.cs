using System.Buffers;
using System.Globalization;
using System.Text;
using Darkraise.Text.Html.Sanitizing;

namespace Darkraise.Documents.Office;

/// <summary>Writes HTML that has nothing in it that runs.</summary>
internal sealed class OfficeHtml
{
    // Longer ones are no addresses, and would be written again for each text that leads there.
    private const int MaxAddress = 8192;
    private const int MaxPictures = 128 << 20;

    private static readonly SearchValues<char> s_escaped = SearchValues.Create("&<>\"");
    private static readonly HtmlSanitizer s_plain = new(new HtmlSanitizerOptions { IdPrefix = "" });

    private readonly StringBuilder _html = new();
    private int _pictures;

    internal OfficeHtml Tag(string tag)
    {
        _html.Append(tag);
        return this;
    }

    internal OfficeHtml Text(ReadOnlySpan<char> text)
    {
        while (text.IndexOfAny(s_escaped) is >= 0 and var at)
        {
            _html
                .Append(text[..at])
                .Append(
                    text[at] switch
                    {
                        '&' => "&amp;",
                        '<' => "&lt;",
                        '>' => "&gt;",
                        _ => "&quot;",
                    }
                );
            text = text[(at + 1)..];
        }

        _html.Append(text);
        return this;
    }

    internal OfficeHtml Attribute(string name, ReadOnlySpan<char> value)
    {
        _html.Append(' ').Append(name).Append("=\"");
        Text(value);
        _html.Append('"');
        return this;
    }

    internal OfficeHtml Attribute(string name, int value) => Attribute(name, value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Begins a link, unless its address could run something.</summary>
    /// <returns>Whether it did.</returns>
    internal bool BeginLink(string? address)
    {
        if (address is not { Length: > 0 and <= MaxAddress } || s_plain.CleanAddress(address, false) is not { } clean)
            return false;
        Tag("<a").Attribute("href", clean).Tag(">");
        return true;
    }

    internal void Picture(string? address, string? description, double width, double height)
    {
        if (address is null)
        {
            Text(description);
            return;
        }

        Tag("<img").Attribute("src", address).Attribute("alt", description);
        // A point is 4/3 of the pixels of CSS.
        if (width >= 1 && height >= 1)
            Attribute("width", (int)Math.Round(width / 0.75)).Attribute("height", (int)Math.Round(height / 0.75));
        Tag(">");
    }

    /// <summary>The address that holds a picture itself; null when browsers do not know its kind, or when it is too much.</summary>
    internal string? Embed(OfficeImage image)
    {
        if (
            image.MediaType is not ("image/png" or "image/jpeg" or "image/gif" or "image/bmp" or "image/webp")
            || image.Address is not null
        )
            return null;
        byte[] data = image.Read();
        if (data.Length == 0 || data.Length > MaxPictures - _pictures)
            return null;
        _pictures += data.Length;
        return $"data:{image.MediaType};base64,{Convert.ToBase64String(data)}";
    }

    public override string ToString() => _html.ToString();
}
