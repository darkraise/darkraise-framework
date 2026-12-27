using System.Globalization;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Fonts;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Pdf.Writing;

/// <summary>A line of a field's text.</summary>
/// <param name="Width">How wide it is.</param>
/// <param name="Draw">Writes it, from the left end of its baseline.</param>
internal readonly record struct FieldLine(double Width, Action<SyntaxWriter, PointD> Draw);

/// <summary>A font that writes the text of form fields, in coordinates that go downwards.</summary>
internal abstract class FieldFont
{
    /// <summary>How far letters go up, for a size of 1.</summary>
    internal abstract double Ascent { get; }

    /// <summary>How far letters go down, for a size of 1.</summary>
    internal abstract double Descent { get; }

    internal double Height => Ascent + Descent;

    /// <summary>Breaks a paragraph into lines.</summary>
    internal abstract IEnumerable<FieldLine> Break(string text, double size, double width);

    /// <summary>Breaks a text into lines, of which each paragraph has one at least.</summary>
    internal IReadOnlyList<FieldLine> GetLines(string text, double size, double width) =>
        [
            .. text.ReplaceLineEndings("\n")
                .Split('\n')
                .SelectMany(part => part.Length == 0 ? [new FieldLine(0, (_, _) => { })] : Break(part, size, width)),
        ];
}

/// <summary>A font of the file, whose codes are bytes.</summary>
internal sealed class CodedFieldFont : FieldFont
{
    private readonly PdfFont _font;
    private readonly string _name;
    private readonly Dictionary<char, byte> _codes = [];

    internal CodedFieldFont(PdfFont font, string name)
    {
        (_font, _name) = (font, name);
        for (int code = ' '; code <= byte.MaxValue; code++)
        {
            // A subset has codes without glyphs.
            if (font.GetText((uint)code) is [var one] && (char.IsWhiteSpace(one) || font.GetGlyph((uint)code) > 0))
                _codes.TryAdd(one, (byte)code);
        }

        if (_codes.TryGetValue(' ', out byte blank))
            _codes.TryAdd('\u00A0', blank);
    }

    internal override double Ascent => _font.Ascent is > 0 and < 2000 and var ascent ? ascent / 1000.0 : 0.75;

    internal override double Descent => _font.Descent is < 0 and > -2000 and var descent ? -descent / 1000.0 : 0.25;

    /// <summary>Whether it has every character of a text.</summary>
    internal bool Has(string text) => text.All(one => one is '\r' or '\n' || _codes.ContainsKey(one));

    internal override IEnumerable<FieldLine> Break(string text, double size, double width)
    {
        int start = 0,
            fitting = 0;
        double done = 0,
            atFitting = 0;
        var ends = new HashSet<int>();
        foreach (LineBreakOpportunity end in LineBreaks.Enumerate(text))
            ends.Add(end.Index);
        for (int i = 0; i < text.Length; i++)
        {
            double advance = GetWidth(text[i], size);
            // Blanks at the end of a line may lie outside.
            if (done + advance > width && i > start && !char.IsWhiteSpace(text[i]))
            {
                bool isCut = fitting <= start;
                int end = isCut ? i : fitting;
                yield return Create(text[start..end].TrimEnd(), size);
                done -= isCut ? done : atFitting;
                start = end;
            }

            done += advance;
            if (ends.Contains(i + 1))
                (fitting, atFitting) = (i + 1, done);
        }

        yield return Create(text[start..], size);
    }

    private double GetWidth(char one, double size) =>
        _codes.TryGetValue(one, out byte code) ? _font.GetWidth(code) * size / 1000 : 0;

    private FieldLine Create(string text, double size) =>
        new(
            text.Sum(one => GetWidth(one, size)),
            (content, at) =>
            {
                byte[] codes = [.. text.Where(_codes.ContainsKey).Select(one => _codes[one])];
                content.Raw("BT ").Name(_name).Number(size).Raw("Tf 1 0 0 -1 ").Number(at.X).Number(at.Y).Raw("Tm ");
                content.Hex(codes).Operator("Tj ET");
            }
        );
}

/// <summary>A font of the host, which is embedded.</summary>
internal sealed class ShapedFieldFont(PdfWriter writer, ShapingFont font, PageResources resources) : FieldFont
{
    private const string Digits = "0.###";

    internal override double Ascent => (double)font.Instance.Metrics.Ascender / font.Instance.Face.UnitsPerEm;

    internal override double Descent => -(double)font.Instance.Metrics.Descender / font.Instance.Face.UnitsPerEm;

    internal override IEnumerable<FieldLine> Break(string text, double size, double width)
    {
        var style = new TextStyleRun(0, text.Length, new FontFallback([font]), (float)size, [], null);
        TextBlock block = TextBlock.Create(text, [style], BidiDirection.Auto, writer.CancellationToken);
        return block
            .BreakLines((float)Math.Min(width, float.MaxValue), LineOverflow.BreakClusters, writer.CancellationToken)
            .Select(line => new FieldLine(line.Width, (content, at) => Draw(content, text, line, at)));
    }

    private void Draw(SyntaxWriter content, string text, TextLine line, PointD at)
    {
        foreach (LineRun run in line.Runs)
        {
            FontWriter own = writer.GetFont(run.Run.Font.Instance);
            var glyphs = new TextWriter(own, run.Run, text, run.Size, Digits);
            glyphs.Write(at with { X = at.X + run.X });
            content.Raw("BT ").Name(resources.Add("Font", own.Reference)).Number(run.Size).Raw("Tf ");
            content.Raw(glyphs.Content.Written.Span).Operator("ET");
        }
    }
}
