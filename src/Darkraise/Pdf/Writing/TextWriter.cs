using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Fonts.Subsetting;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Pdf.Writing;

/// <summary>Writes the glyphs of a run, and what they say where they do not say it by themselves.</summary>
internal sealed class TextWriter(FontWriter font, GlyphRun run, string text, double size, string digits)
{
    // In thousandths of an em: less is not seen, and not worth the bytes.
    private const double Unseen = 2;

    private readonly bool _isDown = run.Direction == ShapingDirection.TopToBottom;
    private bool _isLine;
    private bool _isWord;
    private PointD _pen;

    internal SyntaxWriter Content { get; } = new();

    /// <summary>Writes the run, from where its pen starts to where it ends.</summary>
    internal PointD Write(PointD origin)
    {
        double scale = size / run.Font.Instance.Face.UnitsPerEm;
        ReadOnlySpan<ShapedGlyph> glyphs = run.Glyphs.Span;
        int[] clusters = GetClusters(glyphs);
        var ids = new List<ushort>();
        for (int i = 0, next; i < glyphs.Length; i = next)
        {
            ids.Clear();
            for (next = i; next < glyphs.Length && glyphs[next].Cluster == glyphs[i].Cluster; next++)
                ids.Add(glyphs[next].GlyphId);
            int from = glyphs[i].Cluster,
                to = clusters[Array.BinarySearch(clusters, from) + 1];
            string said = text[from..to];
            if (run.Direction == ShapingDirection.RightToLeft)
            {
                string[] letters = GetLetters(said);
                if (TryShow(letters, glyphs[i..next], origin))
                {
                    foreach (ShapedGlyph glyph in glyphs[i..next])
                        origin = new PointD(origin.X + (glyph.XAdvance * scale), origin.Y - (glyph.YAdvance * scale));
                    continue;
                }

                if (letters is [string only])
                    said = only;
            }

            bool says = font.Says(CollectionsMarshal.AsSpan(ids), said);
            if (!says)
            {
                EndLine();
                Content.Raw("/Span <</ActualText ").Hex(Values.Unicode(said)).Raw(">> BDC ");
            }

            foreach (ShapedGlyph glyph in glyphs[i..next])
            {
                ushort code = font.GetCode(glyph.GlyphId);
                var place = new PointD(origin.X + (glyph.XOffset * scale), origin.Y - (glyph.YOffset * scale));
                if (_isDown)
                {
                    FontWriter.VerticalMetrics metrics = font.GetVertical(glyph);
                    double thousandth = size / 1000;
                    place = new PointD(place.X + (metrics.X * thousandth), place.Y - (metrics.Y * thousandth));
                    Show(code, metrics.Advance, place);
                }
                else
                {
                    Show(code, font.GetWidth(glyph.GlyphId), place);
                }

                origin = new PointD(origin.X + (glyph.XAdvance * scale), origin.Y - (glyph.YAdvance * scale));
            }

            if (!says)
            {
                EndLine();
                Content.Raw("EMC ");
            }
        }

        EndLine();
        return origin;
    }

    // The letters of a cluster from the left to the right, each with a code of its own: a reader finds out by itself which parts of
    // a line run from right to left, and turns their codes round. It turns brackets round too, so that it wants the one that is
    // seen, which is not the one of the text. Marks it leaves in the order they come in, so those of a letter share a code.
    private static string[] GetLetters(string cluster)
    {
        const int MostMarks = 16;
        var letters = new List<string>();
        int marks = 0;
        foreach (Rune rune in cluster.EnumerateRunes())
        {
            bool isMark = UnicodeProperties.GetBidiClass(rune.Value) == BidiClass.NSM;
            if (isMark && marks is > 0 and < MostMarks)
                letters[^1] += rune.ToString();
            else
                letters.Add(
                    BidiParagraph.TryGetMirror(rune.Value, out int mirror) ? char.ConvertFromUtf32(mirror) : rune.ToString()
                );
            marks = isMark ? (marks % MostMarks) + 1 : 0;
        }

        letters.Reverse();
        return [.. letters];
    }

    // Shows a cluster with a code for each of its letters, all on the line: readers that sort what is shown by its place would
    // put a mark beside another letter. The first one draws all of the cluster and the others nothing.
    private bool TryShow(string[] letters, ReadOnlySpan<ShapedGlyph> glyphs, PointD origin)
    {
        const int MostParts = 64;
        double thousandth = run.Font.Instance.Face.UnitsPerEm / 1000.0,
            scale = size / run.Font.Instance.Face.UnitsPerEm;
        if (
            letters.Length == 1
            && glyphs is [{ YOffset: var up } plain]
            && Math.Abs(up) <= Unseen * thousandth
            && font.Says([plain.GlyphId], letters[0])
        )
        {
            Show(
                font.GetCode(plain.GlyphId),
                font.GetWidth(plain.GlyphId),
                new PointD(origin.X + (plain.XOffset * scale), origin.Y - (up * scale))
            );
            return true;
        }

        if (glyphs.Length > MostParts)
            return false;
        var parts = new GlyphPart[glyphs.Length];
        double x = 0,
            y = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            ShapedGlyph glyph = glyphs[i];
            double left = Math.Round(x + glyph.XOffset),
                bottom = Math.Round(y + glyph.YOffset);
            if (!(Math.Abs(left) <= short.MaxValue && Math.Abs(bottom) <= short.MaxValue))
                return false;
            parts[i] = new GlyphPart(glyph.GlyphId, (int)left, (int)bottom);
            (x, y) = (x + glyph.XAdvance, y + glyph.YAdvance);
        }

        double advance = x / letters.Length;
        var drawing = new ComposedGlyph((int)Math.Clamp(Math.Round(advance), 0, short.MaxValue), parts);
        var blank = new ComposedGlyph(drawing.Advance, []);
        var codes = new ushort[letters.Length];
        for (int i = 0; i < codes.Length; i++)
        {
            if (font.GetCode(i == 0 ? drawing : blank, letters[i]) is not { } code)
                return false;
            codes[i] = code;
        }

        for (int i = 0; i < codes.Length; i++)
            Show(codes[i], font.GetWidth(drawing), origin with { X = origin.X + (i * advance * scale) });
        return true;
    }

    // Where the clusters begin in the text, and where the last one ends.
    private int[] GetClusters(ReadOnlySpan<ShapedGlyph> glyphs)
    {
        var all = new SortedSet<int> { run.Start + run.Length };
        foreach (ShapedGlyph glyph in glyphs)
            all.Add(glyph.Cluster);
        return [.. all];
    }

    // Shows a glyph after which the pen moves on along the line. A number between two glyphs moves it back in a level line, and on
    // in one down the page (ISO 32000-1, 9.4.3).
    private void Show(ushort code, double advance, PointD at)
    {
        if (size == 0)
            return;
        double thousandth = size / 1000,
            back = (_isDown ? at.Y - _pen.Y : _pen.X - at.X) / thousandth;
        if (!_isLine || Math.Abs(_isDown ? at.X - _pen.X : at.Y - _pen.Y) > Unseen * thousandth)
        {
            EndLine();
            Content.Raw("1 0 0 -1 ").Number(at.X, digits).Number(at.Y, digits).Raw("Tm [");
            (_isLine, _pen) = (true, at);
        }
        else if (Math.Abs(back) > Unseen)
        {
            EndWord();
            back = Math.Round(back, 2);
            Content.Number(back, "0.##");
            Move(_isDown ? back : -back);
        }

        if (!_isWord)
            Content.Raw("<");
        _isWord = true;
        Content.Raw($"{code:X4}");
        Move(advance);

        void Move(double by) =>
            _pen = _isDown ? _pen with { Y = _pen.Y + (by * thousandth) } : _pen with { X = _pen.X + (by * thousandth) };
    }

    private void EndWord()
    {
        if (_isWord)
            Content.Raw(">");
        _isWord = false;
    }

    private void EndLine()
    {
        EndWord();
        if (_isLine)
            Content.Operator("] TJ");
        _isLine = false;
    }
}
