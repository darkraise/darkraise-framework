using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Pdf.Writing;

/// <summary>Writes the glyphs of a run, and what they say where they do not say it by themselves.</summary>
internal sealed class TextWriter(FontWriter font, GlyphRun run, string text, double size, string digits)
{
    // In thousandths of an em: less is not seen, and not worth the bytes.
    private const double Unseen = 2;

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
            string said = SeenAs(text[from..to]);
            bool says = font.Says(CollectionsMarshal.AsSpan(ids), said);
            if (!says)
            {
                EndLine();
                Content.Raw("/Span <</ActualText ").Hex(Values.Unicode(said)).Raw(">> BDC ");
            }

            foreach (ShapedGlyph glyph in glyphs[i..next])
            {
                Show(glyph.GlyphId, new PointD(origin.X + (glyph.XOffset * scale), origin.Y - (glyph.YOffset * scale)));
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

    // A reader finds out by itself which parts of a line run from right to left, and turns their brackets round: it wants the one
    // that is seen, which is not the one of the text.
    private string SeenAs(string cluster) =>
        run.Direction == ShapingDirection.RightToLeft
        && Rune.TryGetRuneAt(cluster, 0, out Rune only)
        && only.Utf16SequenceLength == cluster.Length
        && BidiParagraph.TryGetMirror(only.Value, out int mirror)
            ? char.ConvertFromUtf32(mirror)
            : cluster;

    // Where the clusters begin in the text, and where the last one ends.
    private int[] GetClusters(ReadOnlySpan<ShapedGlyph> glyphs)
    {
        var all = new SortedSet<int> { run.Start + run.Length };
        foreach (ShapedGlyph glyph in glyphs)
            all.Add(glyph.Cluster);
        return [.. all];
    }

    private void Show(ushort glyph, PointD at)
    {
        ushort code = font.GetCode(glyph);
        if (size == 0)
            return;
        double thousandth = size / 1000,
            back = (_pen.X - at.X) / thousandth;
        if (!_isLine || Math.Abs(at.Y - _pen.Y) > Unseen * thousandth)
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
            _pen = _pen with { X = _pen.X - (back * thousandth) };
        }

        if (!_isWord)
            Content.Raw("<");
        _isWord = true;
        Content.Raw($"{code:X4}");
        _pen = _pen with { X = _pen.X + (font.GetWidth(glyph) * thousandth) };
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
