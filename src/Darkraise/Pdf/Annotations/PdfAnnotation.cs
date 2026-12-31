using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Annotations;

/// <summary>A note, a mark or a link on a page (ISO 32000-2, 12.5).</summary>
public sealed class PdfAnnotation
{
    private const int HiddenFlag = 2,
        NotOnScreen = 32;

    internal PdfAnnotation(PdfPage page, PdfDictionary dictionary, PdfWork work)
    {
        (Page, Dictionary) = (page, dictionary);
        KindName = dictionary.GetName("Subtype") ?? "";
        Kind =
            Enum.TryParse(KindName, out PdfAnnotationKind kind) && kind.ToString() == KindName ? kind : PdfAnnotationKind.Other;
        Area = PdfRectangle.Read(dictionary.GetArray("Rect")) ?? default;
        Text = ReadText("Contents") ?? "";
        Author = ReadText("T");
        Subject = ReadText("Subj");
        Time = Navigation.PdfDate.Read(dictionary["M"], work);
        Color = ReadColor(dictionary.GetArray("C"));
        Opacity = dictionary["CA"] is PdfNumber opacity ? Math.Clamp(opacity.Value, 0, 1) : 1;
        IsHidden = (dictionary.GetInt32("F") & (HiddenFlag | NotOnScreen)) != 0;
        MarkedAreas = ReadMarks(dictionary.GetArray("QuadPoints"), work).AsReadOnly();

        string? ReadText(string key) => dictionary[key] is PdfString text ? TextString.Read(text.Bytes, work) : null;
    }

    /// <summary>What it is.</summary>
    public PdfAnnotationKind Kind { get; }

    /// <summary>What the file calls its kind.</summary>
    public string KindName { get; }

    /// <summary>The part of the page it takes, in the page's own coordinates.</summary>
    public PdfRectangle Area { get; }

    /// <summary>The lines of text that are marked, each as the upright rectangle around it; empty when no text is.</summary>
    public IReadOnlyList<PdfRectangle> MarkedAreas { get; }

    /// <summary>What was written; empty when nothing was.</summary>
    public string Text { get; }

    /// <summary>Who wrote it, as the file says; null when it does not.</summary>
    public string? Author { get; }

    /// <summary>What it is about; null when the file does not say.</summary>
    public string? Subject { get; }

    /// <summary>When it was changed last; null when the file does not say.</summary>
    public DateTimeOffset? Time { get; }

    /// <summary>Its colour; null for none.</summary>
    public ColorRgba? Color { get; }

    /// <summary>How much of it covers what lies under it, from 0 to 1.</summary>
    public double Opacity { get; }

    /// <summary>Whether it is not shown.</summary>
    public bool IsHidden { get; }

    /// <summary>The place in the document that a link leads to; null when it leads to none.</summary>
    public PdfDestination? Destination { get; internal set; }

    /// <summary>The address that a link leads to, which a host checks before it opens it; null when it leads to none.</summary>
    public string? Address { get; internal set; }

    /// <summary>The note of the same page that this one answers; null when it answers none.</summary>
    public PdfAnnotation? AnswerTo { get; internal set; }

    internal PdfPage Page { get; }

    internal PdfDictionary Dictionary { get; }

    /// <summary>The notes that answer it.</summary>
    internal List<PdfAnnotation> Answers { get; } = [];

    private static ColorRgba? ReadColor(PdfArray? color)
    {
        return color?.Count switch
        {
            1 => new ColorRgba(Get(0), Get(0), Get(0), 255),
            3 => new ColorRgba(Get(0), Get(1), Get(2), 255),
            4 => new ColorRgba(Mix(0), Mix(1), Mix(2), 255),
            _ => null,
        };

        double GetPart(int index) => color[index] is PdfNumber number ? Math.Clamp(number.Value, 0, 1) : 0;
        byte Get(int index) => (byte)Math.Round(255 * GetPart(index));
        byte Mix(int index) => (byte)Math.Round(255 * (1 - Math.Min(1, GetPart(index) + GetPart(3))));
    }

    private static List<PdfRectangle> ReadMarks(PdfArray? corners, PdfWork work)
    {
        const int Numbers = 8,
            MarkBytes = 128;
        var marks = new List<PdfRectangle>();
        for (int i = 0; i + Numbers <= (corners?.Count ?? 0); i += Numbers)
        {
            work.Charge(MarkBytes);
            double[] numbers = [.. Enumerable.Range(i, Numbers).Select(at => (corners![at] as PdfNumber)?.Value ?? 0)];
            IEnumerable<double> across = numbers.Where((_, at) => at % 2 == 0),
                up = numbers.Where((_, at) => at % 2 == 1);
            marks.Add(new PdfRectangle(across.Min(), up.Min(), across.Max(), up.Max()));
        }

        return marks;
    }
}
