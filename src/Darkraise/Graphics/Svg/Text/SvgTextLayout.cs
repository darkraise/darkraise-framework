// Origin: https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/text/layout.rs
// Version: usvg 0.45.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Graphics.Svg.Scene;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.Shaping;
using Darkraise.Text.Unicode;

namespace Darkraise.Graphics.Svg.Text;

/// <summary>Places the glyphs of a text.</summary>
internal sealed class SvgTextLayout(
    SvgFonts fonts,
    SvgWork work,
    Func<SvgFont, ushort, SvgGroup?> getPicture,
    SvgCharacter[] characters,
    bool isVertical,
    bool isAliased,
    Matrix3x2D rootTransform
)
{
    private readonly List<SvgItem> _items = [];
    private Box _bounds = Box.Nothing;

    /// <summary>The text as shapes and pictures, or null when it shows nothing.</summary>
    internal SvgGroup? Make(List<SvgTextChunk> chunks)
    {
        PointD pen = default;
        foreach (SvgTextChunk chunk in chunks)
            pen = AddChunk(chunk, pen);
        if (!_bounds.HasArea())
            return null;
        var group = new SvgGroup
        {
            RootTransform = rootTransform,
            TextBounds = _bounds,
            Children = _items,
        };
        group.Measure();
        return group;
    }

    // Returns where the text after the chunk goes on.
    private PointD AddChunk(SvgTextChunk chunk, PointD pen)
    {
        string text = chunk.Text.ToString();
        work.Charge(text.Length * 256L);
        PointD start = pen;
        if (chunk.Line is not null)
            start = default;
        else
            start = new PointD(characters[chunk.FirstCharacter].X ?? pen.X, characters[chunk.FirstCharacter].Y ?? pen.Y);
        var spans = new SvgTextSpan[text.Length];
        foreach (SvgTextSpan span in chunk.Spans)
            Array.Fill(spans, span, span.Start, span.End - span.Start);
        List<Cluster> clusters = Shape(chunk, text, spans);
        if (clusters.Count == 0)
            return pen;
        if (isVertical)
            clusters.ForEach(TurnUpright);
        Space(clusters);
        Stretch(clusters);
        PointD end = chunk.Line is { } line ? PlaceOnLine(chunk, line, clusters) : Place(chunk, clusters);
        Matrix3x2D place = Matrix3x2D.Translation(start.X, start.Y);
        if (isVertical && chunk.Line is null)
        {
            place *= Turn(90);
            end = new PointD(-end.Y, end.X);
        }

        ILookup<SvgTextSpan, Cluster> bySpan = clusters.ToLookup(cluster => cluster.Span);
        foreach (SvgTextSpan span in chunk.Spans)
        {
            List<Cluster> own = [.. bySpan[span]];
            if (own.Count > 0)
                AddSpan(span, own, chunk.Line is null ? place * Matrix3x2D.Translation(0, GetShift(own[0])) : place);
        }

        return new PointD(start.X + end.X, start.Y + end.Y);
    }

    // The glyphs from left to right, those of one character or ligature together.
    private List<Cluster> Shape(SvgTextChunk chunk, string text, SvgTextSpan[] spans)
    {
        // Everything stands on one line.
        string shown = string.Create(
            text.Length,
            text,
            (target, source) =>
            {
                for (int i = 0; i < target.Length; i++)
                    target[i] = source[i] is '\n' or '\r' or '\v' or '\f' or '\x85' or '\u2028' or '\u2029' ? ' ' : source[i];
            }
        );
        var runs = new List<TextStyleRun>();
        var main = new SvgFont[text.Length];
        for (int from = 0; from < shown.Length; )
        {
            SvgTextSpan first = spans[from];
            int to = first.End;
            while (to < shown.Length && spans[to].Size == first.Size && spans[to].Font == first.Font)
                to = spans[to].End;
            if (fonts.Find(first.Font, shown[from..to]) is not { } fallback)
                return [];
            var features = new List<FontFeature>();
            if (first.Font.HasSmallCapitals)
                features.Add(new FontFeature("smcp"));
            if (!first.Font.HasKerning)
                features.Add(new FontFeature("kern", 0));
            if (!first.Font.HasLigatures)
                features.AddRange([new FontFeature("liga", 0), new FontFeature("clig", 0)]);
            if (isVertical)
                AddVerticalForms(shown, from, to, features);
            Array.Fill(main, fonts[fallback.Fonts[0]], from, to - from);
            float size = (float)Math.Clamp(first.Size, 1e-6, 1e6);
            runs.Add(new TextStyleRun(from, to - from, fallback, size, features, first.Font.Language));
            from = to;
        }

        var clusters = new List<Cluster>();
        IReadOnlyList<TextLine> lines = TextBlock
            .Create(shown, runs, BidiDirection.LeftToRight, work.CancellationToken)
            .BreakLines(float.PositiveInfinity, cancellationToken: work.CancellationToken);
        foreach (LineRun run in lines.SelectMany(line => line.Runs))
        {
            SvgFont font = fonts[run.Run.Font];
            ReadOnlySpan<ShapedGlyph> glyphs = run.Run.Glyphs.Span;
            for (int i = 0; i < glyphs.Length; )
            {
                int index = glyphs[i].Cluster;
                SvgTextSpan span = spans[index];
                var cluster = new Cluster
                {
                    Number = clusters.Count,
                    Span = span,
                    Font = font,
                    MainFont = main[index],
                    IsUpright = isVertical && IsUpright(run.Run.Font, Utf16.Read(shown, index, out _), glyphs[i].GlyphId),
                    Character = chunk.Numbers[index],
                    CodePoint = Utf16.Read(shown, index, out _),
                    Ascent = font.Ascent * span.Size,
                    Descent = font.Descent * span.Size,
                };
                double unit = span.Size / font.UnitsPerEm,
                    pen = 0;
                for (; i < glyphs.Length && glyphs[i].Cluster == index; i++)
                {
                    ShapedGlyph glyph = glyphs[i];
                    cluster.Glyphs.Add((glyph.GlyphId, new PointD(pen + (glyph.XOffset * unit), -glyph.YOffset * unit)));
                    pen += glyph.XAdvance * unit;
                }

                cluster.Width = cluster.Advance = Math.Max(pen, 0);
                clusters.Add(cluster);
            }
        }

        return clusters;
    }

    // Punctuation, small letters and brackets have other glyphs in vertical text.
    private static void AddVerticalForms(string text, int from, int to, List<FontFeature> features)
    {
        for (int i = from; i < to; )
        {
            int start = i;
            while (i < to)
            {
                int codePoint = Utf16.Read(text, i, out int width);
                if (UnicodeProperties.GetVerticalOrientation(codePoint) == VerticalOrientation.Rotated)
                    break;
                i += width;
            }

            if (i > start)
                features.Add(new FontFeature("vert", 1, start, i));
            else
                i += char.IsHighSurrogate(text[i]) && i + 1 < to ? 2 : 1;
        }
    }

    private static bool IsUpright(ShapingFont font, int codePoint, ushort glyph) =>
        UnicodeProperties.GetVerticalOrientation(codePoint) switch
        {
            VerticalOrientation.Rotated => false,
            VerticalOrientation.TransformedRotated => font.TryGetNominalGlyph(codePoint, out int usual) && usual != glyph,
            _ => true,
        };

    // Vertical text is set as a line that is turned as a whole; characters that stand upright are turned back.
    private static void TurnUpright(Cluster cluster)
    {
        double middle = (cluster.Ascent + cluster.Descent) / 2;
        if (!cluster.IsUpright)
        {
            cluster.Inner = Matrix3x2D.Translation(0, middle);
            return;
        }

        double half = cluster.Width / 2;
        cluster.Glyph = Matrix3x2D.Translation(half, 0) * Turn(-90) * Matrix3x2D.Translation(-half, middle);
        (cluster.Ascent, cluster.Descent) = (half, -half);
    }

    private static void Space(List<Cluster> clusters)
    {
        for (int i = 0; i < clusters.Count; i++)
        {
            Cluster cluster = clusters[i];
            if (cluster.Span.LetterSpacing != 0 && i < clusters.Count - 1 && MayBeSpaced(cluster.CodePoint))
            {
                cluster.Advance += cluster.Span.LetterSpacing;
                if (!(cluster.Advance > 0))
                {
                    (cluster.Width, cluster.Advance) = (0, 0);
                    cluster.Glyphs.Clear();
                }
            }

            if (cluster.CodePoint is 0x20 or 0xA0 or 0x1361 or 0x10100 or 0x10101 or 0x1039F or 0x1091F)
                cluster.Advance += cluster.Span.WordSpacing;
        }
    }

    // Letters that are joined to each other are not set apart (CSS Text 3, section 8.2.1).
    private static bool MayBeSpaced(int codePoint) =>
        UnicodeProperties.GetScript(codePoint)
            is not (
                UnicodeScript.Arabic
                or UnicodeScript.Syriac
                or UnicodeScript.Nko
                or UnicodeScript.Manichaean
                or UnicodeScript.PsalterPahlavi
                or UnicodeScript.Mandaic
                or UnicodeScript.Mongolian
                or UnicodeScript.PhagsPa
                or UnicodeScript.Devanagari
                or UnicodeScript.Bengali
                or UnicodeScript.Gurmukhi
                or UnicodeScript.Modi
                or UnicodeScript.Sharada
                or UnicodeScript.SylotiNagri
                or UnicodeScript.Tirhuta
                or UnicodeScript.Ogham
            );

    // Gives the spans the length they ask for.
    private static void Stretch(List<Cluster> clusters)
    {
        foreach (IGrouping<SvgTextSpan, Cluster> group in clusters.GroupBy(cluster => cluster.Span))
        {
            if (group.Key.Length is not { } length)
                continue;
            double width = group.Sum(cluster => cluster.Width);
            int count = group.Count();
            if (!group.Key.StretchesGlyphs)
            {
                double space = count > 1 ? (length - width) / (count - 1) : 0;
                foreach (Cluster cluster in group)
                    cluster.Advance = cluster.Width + space;
                continue;
            }

            double factor = length / width;
            if (!(factor >= 0.001 && double.IsFinite(factor)))
                continue;
            foreach (Cluster cluster in group)
            {
                cluster.Inner = Matrix3x2D.Scale(factor, 1) * cluster.Inner;
                cluster.Advance *= factor;
                cluster.Width *= factor;
            }
        }
    }

    private static double GetAnchor(SvgTextChunk chunk, List<Cluster> clusters) =>
        chunk.Anchor switch
        {
            SvgTextAnchor.Middle => -clusters.Sum(cluster => cluster.Advance) / 2,
            SvgTextAnchor.End => -clusters.Sum(cluster => cluster.Advance),
            _ => 0,
        };

    private PointD Place(SvgTextChunk chunk, List<Cluster> clusters)
    {
        double x = GetAnchor(chunk, clusters),
            y = 0;
        foreach (Cluster cluster in clusters)
        {
            SvgCharacter character = characters[cluster.Character];
            (double right, double down) = isVertical ? (character.MoveY, -character.MoveX) : (character.MoveX, character.MoveY);
            (x, y) = (x + right, y + down);
            cluster.IsMoved = right != 0 || down != 0 || character.Turn != 0;
            cluster.Line = Matrix3x2D.Translation(x, y) * Turn(character.Turn);
            cluster.Place = Matrix3x2D.Translation(x, y) * cluster.Inner * Turn(character.Turn);
            x += cluster.Advance;
        }

        return new PointD(x, y);
    }

    // Places every glyph where the middle of its advance is on the line.
    private PointD PlaceOnLine(SvgTextChunk chunk, SvgPathLine line, List<Cluster> clusters)
    {
        SvgCharacter first = characters[chunk.FirstCharacter];
        double along = chunk.LineOffset + GetAnchor(chunk, clusters) + ((isVertical ? first.Y : first.X) ?? 0),
            across = 0;
        PointD end = default;
        foreach (Cluster cluster in clusters)
        {
            SvgCharacter character = characters[cluster.Character];
            along += character.MoveX;
            across += character.MoveY;
            double half = cluster.Width / 2;
            if (line.At(along + half) is not { } spot)
            {
                cluster.IsHidden = true;
                along += cluster.Advance;
                continue;
            }

            along += cluster.Advance;
            cluster.IsMoved = true;
            cluster.Line =
                Matrix3x2D.Translation(spot.Point.X, spot.Point.Y)
                * Turn(spot.Angle)
                * Matrix3x2D.Translation(-half, across + GetShift(cluster))
                * Turn(character.Turn);
            cluster.Place = cluster.Line * cluster.Inner;
            end = new PointD(spot.Point.X - half + cluster.Advance, spot.Point.Y);
        }

        return end;
    }

    // How far down the text moves so that the line it names is on the baseline.
    private double GetShift(Cluster cluster)
    {
        SvgFont font = cluster.MainFont;
        double size = cluster.Span.Size;
        double down = isVertical ? 0 : font.GetBaseline(cluster.Span.Baseline) * size;
        foreach ((double length, string? name) in cluster.Span.Shifts)
        {
            down -= name switch
            {
                "sub" => -font.SubscriptDepth * size,
                "super" => font.SuperscriptHeight * size,
                _ => length,
            };
        }

        return down;
    }

    private void AddSpan(SvgTextSpan span, List<Cluster> clusters, Matrix3x2D place)
    {
        clusters.RemoveAll(cluster => cluster.IsHidden);
        if (clusters.Count == 0)
            return;
        SvgFont font = clusters[0].MainFont;
        double size = span.Size,
            half = (font.Ascent - font.Descent) * size / 2;
        AddDecoration(span.Overline, isVertical ? -half : -font.Ascent * size);
        AddDecoration(span.Underline, isVertical ? half : -font.UnderlineHeight * size);
        var outlines = new PathBuilder();
        foreach (Cluster cluster in clusters)
        {
            Matrix3x2D matrix = place * cluster.Place * cluster.Glyph;
            var cell = new RectD(0, -cluster.Ascent, Math.Max(cluster.Advance, 1), cluster.Ascent - cluster.Descent);
            _bounds = _bounds.Union(Box.Of(cell, matrix));
            foreach ((ushort glyph, PointD at) in cluster.Glyphs)
                AddGlyph(cluster, glyph, matrix * Matrix3x2D.Translation(at.X, at.Y));
        }

        AddOutlines();
        AddDecoration(span.LineThrough, isVertical ? 0 : -font.LineThroughHeight * size);

        void AddGlyph(Cluster cluster, ushort glyph, in Matrix3x2D matrix)
        {
            if (cluster.Font.Painter.IsPicture(glyph))
            {
                // What comes before it lies under it.
                AddOutlines();
                Matrix3x2D whole = matrix * Matrix3x2D.Scale(size, size);
                var group = new SvgGroup { Transform = whole, RootTransform = rootTransform * whole };
                group.Children.Add(
                    new SvgGlyph(
                        cluster.Font.Painter,
                        glyph,
                        span.Fill,
                        new Box(0, -cluster.Font.Ascent, Math.Max(cluster.Width / size, 0.1), -cluster.Font.Descent)
                    )
                    {
                        IsVisible = span.IsVisible,
                    }
                );
                group.Measure();
                _items.Add(group);
                return;
            }

            if (getPicture(cluster.Font, glyph) is { } picture)
            {
                AddOutlines();
                double unit = size / cluster.Font.UnitsPerEm;
                Matrix3x2D whole = matrix * Matrix3x2D.Scale(unit, unit);
                double em = cluster.Font.UnitsPerEm;
                var cell = new Box(0, -cluster.Font.Ascent * em, Math.Max(cluster.Width / unit, 1), -cluster.Font.Descent * em);
                var group = new SvgGroup
                {
                    Transform = whole,
                    RootTransform = rootTransform * whole,
                    Children = [new SvgPicture(picture, cell) { IsVisible = span.IsVisible }],
                };
                group.Measure();
                _items.Add(group);
                return;
            }

            GraphicsPath outline;
            try
            {
                outline = cluster.Font.Painter.GetOutline(glyph, work.CancellationToken);
            }
            catch (MalformedFileException)
            {
                // The font's other glyphs may still be sound.
                return;
            }

            work.Charge(outline.Points.Length * 4L);
            work.AddNumbers(outline.Points.Length * 2L);
            outlines.AddPath(outline, matrix * Matrix3x2D.Scale(size, size));
        }

        void AddOutlines()
        {
            AddShape(outlines.ToPath(), span.Fill, span.Stroke);
            outlines = new PathBuilder();
        }

        void AddDecoration(SvgDecoration? decoration, double down)
        {
            if (decoration is null)
                return;
            double thickness = font.LineThickness * size;
            var lines = new PathBuilder();
            for (int i = 0; i < clusters.Count; )
            {
                int first = i;
                double width = 0;
                // Glyphs that are moved or turned take their piece of the line with them.
                do width += clusters[i++].Advance;
                while (i < clusters.Count && !clusters[i].IsMoved && clusters[i].Number == clusters[i - 1].Number + 1);
                if (width > 0)
                {
                    work.AddNumbers(10);
                    lines.AddPath(
                        GraphicsPath.Rectangle(new RectD(0, down - (thickness / 2), width, thickness)),
                        place * clusters[first].Line
                    );
                }
            }

            GraphicsPath path = lines.ToPath();
            _bounds = _bounds.Union(SvgBoxes.Of(path));
            AddShape(path, decoration.Fill, decoration.Stroke);
        }

        void AddShape(GraphicsPath path, SvgFill? fill, SvgStroke? stroke)
        {
            if (path.IsEmpty)
                return;
            var shape = SvgShape.Create(
                path,
                fill is null ? null : fill with { Rule = FillRule.NonZero },
                stroke,
                rootTransform,
                work.Limits.Graphics,
                span.IsVisible && (fill is not null || stroke is not null),
                span.IsStrokeFirst,
                isAliased
            );
            if (shape is not null)
                _items.Add(shape);
        }
    }

    private static Matrix3x2D Turn(double degrees) =>
        degrees == 0 ? Matrix3x2D.Identity : Matrix3x2D.Rotation(degrees * Math.PI / 180);

    /// <summary>The glyphs that show one character, or some that cannot be shown apart.</summary>
    private sealed class Cluster
    {
        /// <summary>Its place among the clusters of the chunk, from left to right.</summary>
        internal required int Number { get; init; }

        internal required SvgTextSpan Span { get; init; }

        internal required SvgFont Font { get; init; }

        /// <summary>The first font of the span, whose lines are those of the span.</summary>
        internal required SvgFont MainFont { get; init; }

        internal bool IsUpright { get; init; }

        /// <summary>Its first character's number in the text.</summary>
        internal required int Character { get; init; }

        internal required int CodePoint { get; init; }

        /// <summary>The glyphs, with their places in the cluster.</summary>
        internal List<(ushort Glyph, PointD At)> Glyphs { get; } = [];

        internal double Width { get; set; }

        /// <summary>How far the next cluster is.</summary>
        internal double Advance { get; set; }

        internal double Ascent { get; set; }

        internal double Descent { get; set; }

        /// <summary>From the glyphs to the line they stand on: a turn for upright characters.</summary>
        internal Matrix3x2D Glyph { get; set; } = Matrix3x2D.Identity;

        /// <summary>How the cluster is changed in its place.</summary>
        internal Matrix3x2D Inner { get; set; } = Matrix3x2D.Identity;

        internal Matrix3x2D Place { get; set; } = Matrix3x2D.Identity;

        /// <summary>The same place for the lines along the text, whose length is known already.</summary>
        internal Matrix3x2D Line { get; set; } = Matrix3x2D.Identity;

        internal bool IsMoved { get; set; }

        internal bool IsHidden { get; set; }
    }
}
