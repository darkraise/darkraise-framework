using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>The styles of a document: what they are called, and what they make of a paragraph or a text.</summary>
internal sealed class WordStyles
{
    // Longer chains are damaged ones that lead back to themselves.
    private const int MaxChain = 32;

    private static readonly TextLook s_plain = new();

    private readonly Dictionary<string, Style> _styles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TextLook> _looks = new(StringComparer.Ordinal);

    internal static WordStyles Read(OfficePackage package, string? path)
    {
        var styles = new WordStyles();
        using PartReader? xml = package.OpenXml(path);
        if (xml is null)
            return styles;
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            if (xml.Name != "style" || xml.Get("styleId") is not { } id)
                continue;
            package.Count();
            styles._styles.TryAdd(id, ReadStyle(xml));
        }

        return styles;
    }

    private static Style ReadStyle(PartReader xml)
    {
        var style = new Style();
        int depth = xml.Depth;
        while (xml.NextChild(depth))
        {
            switch (xml.Name)
            {
                case "name":
                    style.Name = xml.Get("val");
                    break;
                case "basedOn":
                    style.Parent = xml.Get("val");
                    break;
                case "pPr":
                    style.Paragraph = ParagraphLook.Read(xml, null);
                    break;
                case "rPr":
                    style.Text = TextLook.Read(xml);
                    break;
            }
        }

        return style;
    }

    /// <summary>The name of a style; its identifier when it is not known.</summary>
    internal string? NameOf(string? id) => id is null ? null : _styles.GetValueOrDefault(id)?.Name ?? id;

    /// <summary>The first thing that a style or one of those it is based on says.</summary>
    internal T? Find<T>(string? id, Func<Style, T?> read)
        where T : struct
    {
        foreach (Style style in Chain(id))
        {
            if (read(style) is { } value)
                return value;
        }

        return null;
    }

    /// <summary>The level of a heading, from 1; 0 when the style is none.</summary>
    internal int HeadingLevel(string? id)
    {
        foreach (Style style in Chain(id))
        {
            if (style.Paragraph.OutlineLevel is { } level)
                return level is >= 0 and < 9 ? level + 1 : 0;
            if (LevelOfName(style.Name) is > 0 and var named)
                return named;
        }

        return 0;
    }

    /// <summary>The level in the name of a heading's style, which is the same in every language of the program.</summary>
    internal static int LevelOfName(string? name) =>
        name is { Length: 9 } && name.StartsWith("heading ", StringComparison.OrdinalIgnoreCase) && name[8] is >= '1' and <= '9'
            ? name[8] - '0'
            : 0;

    /// <summary>The look of a text style with those it is based on.</summary>
    internal TextLook LookOf(string? id)
    {
        if (id is null)
            return s_plain;
        if (_looks.TryGetValue(id, out TextLook? look))
            return look;
        look = s_plain;
        foreach (Style style in Chain(id))
            look = look.Over(style.Text);
        if (_styles.ContainsKey(id))
            _looks[id] = look;
        return look;
    }

    private IEnumerable<Style> Chain(string? id)
    {
        for (int i = 0; i < MaxChain && id is not null && _styles.TryGetValue(id, out Style? style); i++)
        {
            yield return style;
            id = style.Parent;
        }
    }

    internal sealed class Style
    {
        internal string? Name { get; set; }

        internal string? Parent { get; set; }

        internal ParagraphLook Paragraph { get; set; } = new();

        internal TextLook Text { get; set; } = new();
    }
}
