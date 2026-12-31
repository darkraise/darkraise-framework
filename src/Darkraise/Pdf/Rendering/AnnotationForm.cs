// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfdoc/cpdf_generateap.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Globalization;
using System.Text;
using Darkraise.IO;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>Writes what a note shows whose file leaves that to the reader: marks on texts, circles, squares and ink.</summary>
internal sealed class AnnotationForm
{
    private const string State = "GS";

    private readonly PdfDictionary _note;
    private readonly PdfWork _work;
    private readonly StringBuilder _content = new($"/{State} gs ");
    private readonly ContentBox _place;

    private AnnotationForm(PdfDictionary note, PdfWork work)
    {
        (_note, _work) = (note, work);
        _place = note.GetArray("Rect") is { } rectangle ? ContentReader.ReadBox(rectangle) : default;
    }

    /// <summary>What a note shows, and where; null when its kind is not known, or shows nothing.</summary>
    internal static (PdfStream Form, ContentBox Place)? Create(PdfDictionary note, PdfWork work)
    {
        var form = new AnnotationForm(note, work);
        return note.GetName("Subtype") switch
        {
            "Highlight" => form.MarkTexts("1 1 0 rg ", isStroked: false, "Multiply", form.Highlight),
            "Underline" => form.MarkTexts("0 G ", isStroked: true, "Normal", box => form.Line(box, box.Bottom + 1)),
            "StrikeOut" => form.MarkTexts("0 G ", isStroked: true, "Normal", box => form.Line(box, (box.Top + box.Bottom) / 2)),
            "Squiggly" => form.MarkTexts("0 G ", isStroked: true, "Normal", form.Squiggle),
            "Square" => form.DrawShape(form.Rectangle),
            "Circle" => form.DrawShape(form.Ellipse),
            "Ink" => form.DrawInk(),
            "Text" => form.DrawSymbol(),
            _ => null,
        };
    }

    private static float GetNumber(PdfArray array, int index) => (float)((array[index] as PdfNumber)?.Value ?? 0);

    // The marks lie on the boxes of the texts, which are given by their corners.
    private (PdfStream, ContentBox)? MarkTexts(string usual, bool isStroked, string blend, Action<ContentBox> mark)
    {
        const int Corners = 8;
        if (_note.GetArray("QuadPoints") is not { Count: >= Corners } corners)
            return null;
        AddColor("C", usual, isStroked);
        ContentBox all = default;
        for (int i = 0; i + Corners <= corners.Count; i += Corners)
        {
            _work.Charge(Corners);
            float left = GetNumber(corners, i + 4),
                bottom = GetNumber(corners, i + 5),
                right = GetNumber(corners, i + 2),
                top = GetNumber(corners, i + 3);
            var box = new ContentBox(Math.Min(left, right), Math.Min(bottom, top), Math.Max(left, right), Math.Max(bottom, top));
            all = i == 0 ? box : all.Union(box);
            mark(box);
        }

        return (Finish(all, blend), _place);
    }

    private void Highlight(ContentBox box) => Add($"{box.Left} {box.Bottom} {box.Width} {box.Height} re f ");

    private void Line(ContentBox box, float y) => Add($"1 w {box.Left} {y} m {box.Right} {y} l S ");

    private void Squiggle(ContentBox box)
    {
        const int Step = 2,
            MostSteps = 100_000;
        Add($"1 w {box.Left} {box.Bottom + Step} m ");
        int steps = (int)Math.Clamp(Math.Ceiling(box.Width / Step) - 1, 0, MostSteps);
        _work.Charge(8L * steps);
        for (int i = 1; i <= steps; i++)
            Add($"{box.Left + (i * Step)} {(i % 2 == 0 ? box.Bottom + Step : box.Bottom)} l ");
        float rest = Math.Clamp(box.Width - (steps * Step), 0, Step);
        Add($"{box.Right} {(steps % 2 == 0 ? box.Bottom + Step - rest : box.Bottom + rest)} l S ");
    }

    private (PdfStream, ContentBox)? DrawShape(Action<ContentBox> add)
    {
        bool isFilled = _note.GetArray("IC") is { Count: > 0 };
        if (isFilled)
            AddColor("IC", "", isStroked: false);
        AddColor("C", "0 G ", isStroked: true);
        float width = AddPen();
        add(width > 0 ? _place.Grow(-width / 2) : _place);
        _content.Append(
            (width > 0, isFilled) switch
            {
                (true, true) => "b",
                (true, false) => "s",
                (false, true) => "f",
                _ => "n",
            }
        );
        return (Finish(_place, "Normal"), _place);
    }

    private void Rectangle(ContentBox box) => Add($"{box.Left} {box.Bottom} {box.Width} {box.Height} re ");

    private void Ellipse(ContentBox box)
    {
        const float Round = 0.5523f;
        float x = (box.Left + box.Right) / 2,
            y = (box.Top + box.Bottom) / 2,
            across = Round * box.Width / 2,
            down = Round * box.Height / 2;
        Add($"{x} {box.Top} m {x + across} {box.Top} {box.Right} {y + down} {box.Right} {y} c ");
        Add($"{box.Right} {y - down} {x + across} {box.Bottom} {x} {box.Bottom} c ");
        Add($"{x - across} {box.Bottom} {box.Left} {y - down} {box.Left} {y} c ");
        Add($"{box.Left} {y + down} {x - across} {box.Top} {x} {box.Top} c ");
    }

    private (PdfStream, ContentBox)? DrawInk()
    {
        if (_note.GetArray("InkList") is not { Count: > 0 } lines)
            return null;
        AddColor("C", "0 G ", isStroked: true);
        float width = AddPen();
        if (width <= 0)
            return null;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i] is not PdfArray { Count: >= 2 } line)
                continue;
            _work.Charge(line.Count);
            Add($"{GetNumber(line, 0)} {GetNumber(line, 1)} m ");
            for (int at = 0; at + 1 < line.Count; at += 2)
                Add($"{GetNumber(line, at)} {GetNumber(line, at + 1)} l ");
            _content.Append("S ");
        }

        // A thick line near the edge is not cut off.
        ContentBox place = _place.Grow(width / 2);
        return (Finish(place, "Normal"), place);
    }

    // A small speech bubble.
    private (PdfStream, ContentBox)? DrawSymbol()
    {
        const float Side = 20,
            Tip = 4,
            Indent = 2;
        var place = new ContentBox(_place.Left, _place.Bottom, _place.Left + Side, _place.Bottom + Side);
        float left = place.Left + 0.5f,
            right = place.Right - 0.5f,
            bottom = place.Bottom + 0.5f + Tip,
            top = place.Top - 0.5f;
        Add($"1 1 0 rg 0 G 1 w {left} {bottom} m {left} {top} l {right} {top} l {right} {bottom} l ");
        Add($"{left + (2 * Tip)} {bottom} l {left + (1.5f * Tip)} {bottom - Tip} l {left + Tip} {bottom} l {left} {bottom} l ");
        for (int i = 1; i <= 3; i++)
        {
            float y = top - (i * (top - bottom) / 4);
            Add($"{left + Indent} {y} m {right - Indent} {y} l ");
        }

        _content.Append("B*");
        return (Finish(place, "Normal"), place);
    }

    private void Add(FormattableString text) => _content.Append(text.ToString(CultureInfo.InvariantCulture));

    private void AddColor(string key, string usual, bool isStroked)
    {
        if (_note.GetArray(key) is not { } color)
        {
            _content.Append(usual);
            return;
        }

        string? name = color.Count switch
        {
            1 => "g",
            3 => "rg",
            4 => "k",
            _ => null,
        };
        if (name is null)
            return;
        for (int i = 0; i < color.Count; i++)
            Add($"{GetNumber(color, i)} ");
        _content.Append(isStroked ? name.ToUpperInvariant() : name).Append(' ');
    }

    // The width of the lines, and their dashes.
    private float AddPen()
    {
        const int MostDashes = 10;
        PdfDictionary? style = _note.GetDictionary("BS");
        PdfArray? border = _note.GetArray("Border");
        float width =
            style?["W"] is PdfNumber thick ? (float)thick.Value
            : border is { Count: > 2 } ? GetNumber(border, 2)
            : 1;
        if (width <= 0)
            return 0;
        Add($"{width} w ");
        PdfArray? dashes =
            style?.GetName("S") == "D" ? style.GetArray("D")
            : border is { Count: 4 } ? border[3] as PdfArray
            : null;
        if (dashes is { Count: > 0 })
        {
            _content.Append('[');
            for (int i = 0; i < Math.Min(dashes.Count, MostDashes); i++)
                Add($"{GetNumber(dashes, i)} ");
            _content.Append("] 0 d ");
        }

        return width;
    }

    private PdfStream Finish(ContentBox box, string blend)
    {
        PdfObject opacity = _note["CA"] as PdfNumber ?? PdfNumber.Create(1, true);
        var state = new PdfDictionary(
            new()
            {
                ["CA"] = opacity,
                ["ca"] = opacity,
                ["BM"] = new PdfName(blend),
            }
        );
        var states = new PdfDictionary(new() { [State] = state });
        var dictionary = new PdfDictionary(
            new()
            {
                ["BBox"] = new PdfArray([Number(box.Left), Number(box.Bottom), Number(box.Right), Number(box.Top)]),
                ["Resources"] = new PdfDictionary(new() { ["ExtGState"] = states }),
            }
        );
        byte[] data = Encoding.Latin1.GetBytes(_content.ToString());
        return new PdfStream(dictionary, ByteSource.FromMemory(data), 0, data.Length, null);

        static PdfNumber Number(float value) => PdfNumber.Create(value, false);
    }
}
