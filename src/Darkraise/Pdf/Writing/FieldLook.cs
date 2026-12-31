using System.Globalization;
using System.Text;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Fonts;
using Darkraise.Pdf.Forms;
using Darkraise.Pdf.Objects;
using Darkraise.Text.Shaping;

namespace Darkraise.Pdf.Writing;

/// <summary>Draws a form field as it looks with a value (ISO 32000-2, 12.7.4.3).</summary>
internal sealed class FieldLook
{
    private const long ItemBytes = 32;

    private const double SmallestSize = 4,
        UsualSize = 12;

    private readonly PdfWriter _writer;
    private readonly PdfField _field;
    private readonly PdfDictionary _widget;
    private readonly PdfDictionary _marks;
    private readonly PageResources _resources = new("D");
    private readonly SyntaxWriter _content = new();
    private readonly double _width;
    private readonly double _height;
    private readonly double _border;
    private readonly string _borderStyle;
    private readonly int _rotation;
    private string _fontName = "Helv";
    private string _color = "0 g ";
    private double _size;
    private PdfDictionary _fonts = PdfDictionary.Empty;
    private PdfObject? _ownFont;

    private FieldLook(PdfWriter writer, PdfField field, PdfDictionary widget)
    {
        (_writer, _field, _widget) = (writer, field, widget);
        _marks = widget.GetDictionary("MK") ?? PdfDictionary.Empty;
        PdfRectangle area = PdfRectangle.Read(widget.GetArray("Rect")) ?? default;
        _rotation = GetRotation(widget);
        (_width, _height) = _rotation % 180 == 0 ? (area.Width, area.Height) : (area.Height, area.Width);
        PdfDictionary? style = widget.GetDictionary("BS");
        _borderStyle = style?.GetName("S") ?? "S";
        double border = ((style?["W"] ?? widget.GetArray("Border")?[2]) as PdfNumber)?.Value ?? 1;
        _border = double.IsFinite(border) ? Math.Clamp(border, 0, Math.Min(_width, _height) / 2) : 1;
        ReadStyle();
    }

    /// <summary>Draws a field that shows text.</summary>
    internal static (PdfDictionary Dictionary, ReadOnlyMemory<byte> Content) Draw(
        PdfWriter writer,
        PdfField field,
        PdfDictionary widget,
        IReadOnlyList<string> values
    )
    {
        var look = new FieldLook(writer, field, widget);
        look.DrawFrame();
        look.DrawValues(values);
        return look.Finish();
    }

    /// <summary>Draws a button that is on or off.</summary>
    internal static (PdfDictionary Dictionary, ReadOnlyMemory<byte> Content) DrawSwitch(
        PdfWriter writer,
        PdfField field,
        PdfDictionary widget,
        bool isOn
    )
    {
        var look = new FieldLook(writer, field, widget);
        look.DrawFrame();
        if (isOn)
            look.DrawTick();
        return look.Finish();
    }

    /// <summary>How far a field is turned, anticlockwise.</summary>
    internal static int GetRotation(PdfDictionary widget) =>
        (((widget.GetDictionary("MK")?.GetInt32("R") ?? 0) / 90 % 4) + 4) % 4 * 90;

    /// <summary>Turns a look of a size; null when it stays as it is.</summary>
    internal static PdfArray? GetMatrix(int rotation, double width, double height) =>
        rotation switch
        {
            90 => Values.Matrix(new Matrix3x2D(0, -1, 1, 0, height, 0)),
            180 => Values.Matrix(new Matrix3x2D(-1, 0, 0, -1, width, height)),
            270 => Values.Matrix(new Matrix3x2D(0, 1, -1, 0, 0, width)),
            _ => null,
        };

    // The size, font and colour, which are written as a page's operators.
    private void ReadStyle()
    {
        PdfDictionary? form = _field.File.Root.GetDictionary("AcroForm");
        PdfObject written = FormReader.Find(_widget, "DA");
        if (written is not PdfString style && (style = (form?["DA"] as PdfString)!) is null)
            style = new PdfString([], false);
        string[] words = Encoding
            .Latin1.GetString(style.Bytes)
            .Replace("/", " /", StringComparison.Ordinal)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            int count = words[i] switch
            {
                "g" => 1,
                "rg" => 3,
                "k" => 4,
                _ => 0,
            };
            if (words[i] == "Tf" && i >= 2)
                (_fontName, _size) = (words[i - 2].TrimStart('/'), Math.Abs(ReadNumber(words[i - 1])));
            else if (count > 0 && i >= count)
                _color = WriteColor([.. words[(i - count)..i].Select(ReadNumber)], isStroke: false);
        }

        _fonts =
            FormReader.Find(_widget, "DR") is PdfDictionary own && own.GetDictionary("Font") is { } fonts
                ? fonts
                : form?.GetDictionary("DR")?.GetDictionary("Font") ?? PdfDictionary.Empty;
        if (!(_size is > 0 and < 1000))
            _size = 0;
    }

    private static double ReadNumber(string word) =>
        double.TryParse(word, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)
            ? value
            : 0;

    private FieldFont GetFont(string text)
    {
        PdfDictionary dictionary = _fonts.GetDictionary(_fontName) ?? FontCache.Default;
        // The codes of other fonts do not say which character they are for.
        if (dictionary.GetName("Subtype") is not ("Type0" or "Type3"))
        {
            PdfFont? font = _field.File.Fonts.Get(dictionary, _field.File.Structure, _writer.CancellationToken);
            if (font is not null && new CodedFieldFont(font, _fontName) is var coded && coded.Has(text))
            {
                _ownFont = _fonts.GetWritten(_fontName) ?? dictionary;
                return coded;
            }
        }

        ShapingFont other =
            _writer.FieldFont
            ?? throw new InvalidOperationException(
                $"The font of the field '{_field.Name}' has not all characters of its text, and no {nameof(PdfWriter.FieldFont)} is set."
            );
        return new ShapedFieldFont(_writer, other, _resources);
    }

    private (PdfDictionary, ReadOnlyMemory<byte>) Finish()
    {
        PdfDictionary resources = _resources.ToDictionary(PdfDictionary.Empty);
        if (_ownFont is not null)
            resources = resources.With(
                ("Font", (resources.GetDictionary("Font") ?? PdfDictionary.Empty).With((_fontName, _ownFont)))
            );
        PdfDictionary form = Values.Dictionary(
            ("Type", Values.Name("XObject")),
            ("Subtype", Values.Name("Form")),
            ("BBox", Values.Numbers(0, 0, _width, _height)),
            ("Matrix", GetMatrix(_rotation, _width, _height)),
            ("Resources", resources)
        );
        return (form, _content.Written);
    }

    private void DrawFrame()
    {
        if (GetColor("BG", isStroke: false) is { } background)
            _content.Raw(background).Raw("0 0 ").Number(_width).Number(_height).Operator("re f");
        if (_border <= 0)
            return;
        double half = _border / 2;
        if (_borderStyle is "B" or "I")
        {
            DrawBevel(_borderStyle == "B" ? "1 g " : "0.5 g ", isUpper: true);
            DrawBevel(_borderStyle == "B" ? "0.5 g " : "0.75 g ", isUpper: false);
        }

        if (GetColor("BC", isStroke: true) is not { } color)
            return;
        _content.Raw(color).Number(_border).Raw("w ");
        if (_borderStyle == "D")
        {
            PdfArray? dashes = _widget.GetDictionary("BS")?.GetArray("D");
            double dash = Math.Max((dashes?[0] as PdfNumber)?.Value ?? 3, 0.1);
            _content.Raw("[").Number(dash).Number(Math.Max((dashes?[1] as PdfNumber)?.Value ?? dash, 0.1)).Raw("] 0 d ");
        }

        if (_borderStyle == "U")
            _content.Raw("0 ").Number(half).Raw("m ").Number(_width).Number(half).Operator("l S");
        else
            _content.Number(half).Number(half).Number(_width - _border).Number(_height - _border).Operator("re S");
    }

    // The two edges that light falls on, or that lie in the shadow.
    private void DrawBevel(string color, bool isUpper)
    {
        double near = _border,
            far = 2 * _border;
        (double X, double Y)[] corners = isUpper
            ?
            [
                (near, near),
                (near, _height - near),
                (_width - near, _height - near),
                (_width - far, _height - far),
                (far, _height - far),
                (far, far),
            ]
            :
            [
                (_width - near, _height - near),
                (_width - near, near),
                (near, near),
                (far, far),
                (_width - far, far),
                (_width - far, _height - far),
            ];
        _content.Raw(color);
        for (int i = 0; i < corners.Length; i++)
            _content.Number(corners[i].X).Number(corners[i].Y).Raw(i == 0 ? "m " : "l ");
        _content.Operator("f");
    }

    private double Inset => _border * (_borderStyle is "B" or "I" ? 2 : 1);

    private void DrawValues(IReadOnlyList<string> values)
    {
        string text = values.Count > 0 ? GetLabel(values[0]) : "";
        if (_field.Kind == PdfFieldKind.ListBox)
        {
            _field.File.Structure.Charge(ItemBytes * (_field.Options.Count + (long)values.Count));
            // Many entries may have one long text.
            Charge(_field.Options.Sum(option => option.Label.Length + 1L));
            text = string.Join('\n', _field.Options.Select(option => option.Label));
        }
        else if (_field.Kind == PdfFieldKind.PushButton)
            text = _marks["CA"] is PdfString caption ? TextString.Read(caption.Bytes, _field.File.Structure) : "";
        else if (_field.IsPassword)
            text = new string('*', new StringInfo(text).LengthInTextElements);
        double inside = _height - (2 * Inset),
            across = _width - (2 * Inset);
        _content.Raw("/Tx BMC q ");
        if (text.Length > 0 && inside > 0 && across > 0)
        {
            FieldFont font = GetFont(text);
            _content.Number(Inset).Number(Inset).Number(across).Number(inside).Raw("re W n 1 0 0 -1 0 ").Number(_height);
            _content.Raw("cm ").Raw(_color);
            if (_field.Kind == PdfFieldKind.ListBox)
                DrawList(font, values);
            else if (_field.IsComb)
                DrawCells(font, text);
            else if (_field.IsMultiline)
                DrawParagraphs(font, text);
            else
                DrawLine(font, text.ReplaceLineEndings(" "));
        }

        _content.Operator("Q EMC");
    }

    private string GetLabel(string value)
    {
        _field.File.Structure.Charge(ItemBytes * _field.Options.Count);
        foreach (PdfFieldOption option in _field.Options)
        {
            if (option.Value == value)
                return option.Label;
        }

        return value;
    }

    private double Padding => Math.Max(Inset, 1) * 2;

    private void DrawLine(FieldFont font, string text)
    {
        Charge(text);
        double size = _size,
            across = Math.Max(_width - (2 * Padding), 1);
        if (size == 0)
        {
            size = (_height - (2 * Inset)) / font.Height;
            double wide = font.GetLines(text, size, double.MaxValue)[0].Width;
            size = Math.Max(wide > across ? size * across / wide : size, SmallestSize);
        }

        Draw(font.GetLines(text, size, double.MaxValue)[0], Middle(font, size), across);
    }

    // A few long texts may be drawn in many places. Each is measured several times.
    private void Charge(string text) => Charge(text.Length);

    private void Charge(long length) => _field.File.Structure.Charge(64 * (length + 4));

    private double Middle(FieldFont font, double size) => (_height / 2) + ((font.Ascent - font.Descent) * size / 2);

    private void Draw(FieldLine line, double baseline, double across)
    {
        int alignment = _field.Kind == PdfFieldKind.PushButton ? 1 : GetAlignment();
        double left = alignment switch
        {
            1 => Padding + ((across - line.Width) / 2),
            2 => Padding + across - line.Width,
            _ => Padding,
        };
        line.Draw(_content, new PointD(left, baseline));
    }

    private int GetAlignment() =>
        (
            (FormReader.Find(_widget, "Q") as PdfNumber) ?? (_field.File.Root.GetDictionary("AcroForm")?["Q"] as PdfNumber)
        )?.ToInt32() ?? 0;

    private void DrawParagraphs(FieldFont font, string text)
    {
        const double Step = 0.5;
        Charge(text);
        double across = Math.Max(_width - (2 * Padding), 1),
            down = _height - (2 * Padding),
            size = _size > 0 ? _size : UsualSize;
        IReadOnlyList<FieldLine> lines = font.GetLines(text, size, across);
        while (_size == 0 && size > SmallestSize && lines.Count * font.Height * size > down)
        {
            size -= Step;
            lines = font.GetLines(text, size, across);
        }

        double baseline = Padding + (font.Ascent * size);
        foreach (FieldLine line in lines)
        {
            // What lies below is not seen.
            if (baseline - (font.Ascent * size) > _height)
                break;
            Draw(line, baseline, across);
            baseline += font.Height * size;
        }
    }

    private void DrawCells(FieldFont font, string text)
    {
        Charge(text);
        int count = _field.MaxLength!.Value;
        double cell = _width / count,
            size = _size > 0 ? _size : Math.Max(Math.Min((_height - (2 * Inset)) / font.Height, cell / 0.6), SmallestSize),
            left = 0;
        TextElementEnumerator characters = StringInfo.GetTextElementEnumerator(text);
        while (characters.MoveNext() && left < _width)
        {
            FieldLine one = font.GetLines(characters.GetTextElement(), size, double.MaxValue)[0];
            one.Draw(_content, new PointD(left + ((cell - one.Width) / 2), Middle(font, size)));
            left += cell;
        }
    }

    private void DrawList(FieldFont font, IReadOnlyList<string> values)
    {
        double size = _size > 0 ? _size : UsualSize,
            top = Inset,
            across = Math.Max(_width - (2 * Padding), 1);
        var chosen = new HashSet<string>(values, StringComparer.Ordinal);
        int first = Math.Clamp((FormReader.Find(_widget, "TI") as PdfNumber)?.ToInt32() ?? 0, 0, _field.Options.Count);
        foreach (PdfFieldOption option in _field.Options.Skip(first))
        {
            if (top >= _height - Inset)
                break;
            if (chosen.Contains(option.Value))
            {
                _content.Raw("q 0.6 0.75686 0.8549 rg ").Number(Inset).Number(top).Number(_width - (2 * Inset));
                _content.Number(font.Height * size).Operator("re f Q");
            }

            Charge(option.Label);
            if (option.Label.Length > 0)
                Draw(
                    font.GetLines(option.Label.ReplaceLineEndings(" "), size, double.MaxValue)[0],
                    top + (font.Ascent * size),
                    across
                );
            top += font.Height * size;
        }
    }

    // The sign of a button that is on is a character of Zapf Dingbats, which every program has.
    private void DrawTick()
    {
        const string Font = "ZaDb",
            Circle = "l",
            Check = "4";
        string sign =
            _marks["CA"] is PdfString { Bytes: [> (byte)' ' and < 127 and var one] } ? ((char)one).ToString()
            : _field.Kind == PdfFieldKind.RadioButtons ? Circle
            : Check;
        var dictionary = Values.Dictionary(
            ("Type", Values.Name("Font")),
            ("Subtype", Values.Name("Type1")),
            ("BaseFont", Values.Name("ZapfDingbats"))
        );
        PdfFont? font = _field.File.Fonts.Get(dictionary, _field.File.Structure, _writer.CancellationToken);
        GlyphBox box = font?.GetBox(sign[0]) ?? default;
        double inside = Math.Min(_width, _height) - (2 * Inset);
        if (inside <= 0)
            return;
        double size = _size > 0 ? _size : inside * 0.9,
            x = (_width / 2) - ((box.Left + box.Right) * size / 2000),
            y = (_height / 2) - ((box.Bottom + box.Top) * size / 2000);
        _fontName = Font;
        _ownFont = dictionary;
        _content.Raw("q ").Raw(_color).Raw("BT ").Name(Font).Number(size).Raw("Tf ").Number(x).Number(y).Raw("Td ");
        _content.Hex([(byte)sign[0]]).Operator("Tj ET Q");
    }

    private string? GetColor(string key, bool isStroke) =>
        _marks.GetArray(key) is { Count: 1 or 3 or 4 } color
            ? WriteColor([.. Enumerable.Range(0, color.Count).Select(i => (color[i] as PdfNumber)?.Value ?? 0)], isStroke)
            : null;

    private static string WriteColor(double[] values, bool isStroke)
    {
        string name = values.Length switch
        {
            1 => "g",
            3 => "rg",
            _ => "k",
        };
        var written = new SyntaxWriter();
        foreach (double value in values)
            written.Number(Math.Clamp(value, 0, 1), "0.####");
        return Encoding.Latin1.GetString(written.Raw(isStroke ? name.ToUpperInvariant() : name).Raw(" ").Written.Span);
    }
}
