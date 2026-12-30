using System.Buffers;
using System.Globalization;
using Darkraise.Documents.Office.Packaging;

namespace Darkraise.Documents.Office.Word;

/// <summary>Collects the pictures of a drawing with their sizes.</summary>
internal sealed class WordDrawing
{
    private const double UnitsPerPoint = 12700;

    private static readonly SearchValues<char> s_number = SearchValues.Create("0123456789.");

    private readonly List<WordPicture> _pictures = [];
    private string? _description;
    private double _width;
    private double _height;

    internal string? Link { get; set; }

    internal void Add(OfficeImage? image)
    {
        if (image is not null)
            _pictures.Add(new WordPicture(image) { Description = _description });
    }

    /// <summary>Reads what an element says about the drawing or the picture before it.</summary>
    internal void Describe(PartReader xml)
    {
        switch (xml.Name)
        {
            case "docPr" or "cNvPr":
                if (xml.Get("descr") is { Length: > 0 } description)
                    _description = description;
                break;
            case "extent":
                (_width, _height) = (Units(xml.Get("cx")), Units(xml.Get("cy")));
                break;
            // In a group each picture has its own size.
            case "ext" when _pictures.Count > 0 && xml.Get("cx") is { } width:
                (_pictures[^1].Width, _pictures[^1].Height) = (Units(width), Units(xml.Get("cy")));
                break;
            case "shape" or "rect" when xml.Space is OfficeNamespace.Vml:
                if (xml.Get("alt") is { Length: > 0 } text)
                    _description = text;
                foreach (string part in (xml.Get("style") ?? "").Split(';'))
                {
                    int colon = part.IndexOf(':', StringComparison.Ordinal);
                    string name = colon < 0 ? "" : part[..colon].Trim();
                    if (name == "width")
                        _width = Length(part.AsSpan(colon + 1).Trim());
                    else if (name == "height")
                        _height = Length(part.AsSpan(colon + 1).Trim());
                }

                break;
        }
    }

    internal List<WordPicture> Finish()
    {
        if (_pictures.Count == 1 && _width > 0 && _height > 0)
            (_pictures[0].Width, _pictures[0].Height) = (_width, _height);
        return _pictures;
    }

    private static double Units(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double units) && units is > 0 and < 1e12
            ? units / UnitsPerPoint
            : 0;

    private static double Length(ReadOnlySpan<char> text)
    {
        int end = text.IndexOfAnyExcept(s_number);
        double unit = (end < 0 ? "" : text[end..]) switch
        {
            "pt" => 1,
            "in" => 72,
            "cm" => 72 / 2.54,
            "mm" => 72 / 25.4,
            "pc" => 12,
            _ => 0.75,
        };
        return
            double.TryParse(end < 0 ? text : text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            && value < 1e6
            ? value * unit
            : 0;
    }
}
