using System.Diagnostics;
using System.Numerics;
using Darkraise.Layout.Painting;
using Darkraise.Layout.Text;
using Darkraise.Win32UI.Graphics;
using Color = Darkraise.Win32UI.Graphics.Color;

namespace Darkraise.Win32UI.Controls.Web;

// Text in a font that the page brought along. The system never sees such a font: the glyphs are filled as shapes at the
// places the page's own shaping gives them, and colour glyphs and blurred shadows come as pixels.
internal sealed partial class DisplayListPainter
{
    // A line can be any length, and only the pieces of it that show are made.
    private const int PageGlyphsPerPiece = 256;
    private const float PageWidthPerPiece = 4096;

    // What the shapes and the pixels (in bytes) of text on the page may hold; past it all are let go and those that show are made
    // again. A frame shows no more of them either: what is past it is left out.
    internal long MostPagePoints { get; set; } = 8_000_000;

    internal long MostPagePixels { get; set; } = 128L * 1024 * 1024;

    private readonly Dictionary<RunKey, PageRun> _pageRuns = [];
    private readonly Dictionary<PageGlyphKey, (PageTextPicture? Picture, long LastUsed)> _pageGlyphs = [];
    private long _pagePoints;
    private long _pagePixels;
    private long _shownPoints;
    private long _shownPixels;
    private TimeSpan _spentOnText;

    // What a frame may take to make glyphs: the font of a page decides what one costs. The next frame goes on.
    internal TimeSpan MostTextTime { get; set; } = TimeSpan.FromSeconds(1);

    // Whether the last frame left out text that the next one may have the time for.
    internal bool LacksTime { get; private set; }

    private bool MayMakeText()
    {
        LacksTime |= _spentOnText >= MostTextTime;
        return _spentOnText < MostTextTime && _shownPoints < MostPagePoints;
    }

    private readonly record struct PageGlyphKey(object Outlines, ushort Glyph, float Size, float Scale, DisplayColor Color);

    private readonly record struct PageShadowKey(DisplayColor Color, float Deviation, float Scale);

    private sealed class PageRun(PagePiece[] pieces)
    {
        internal PagePiece[] Pieces { get; } = pieces;

        internal long LastUsed { get; set; }
    }

    private sealed class PagePiece(PageGlyph[] glyphs)
    {
        internal PageGlyph[] Glyphs { get; } = glyphs;

        internal float Left { get; } = glyphs.Min(glyph => glyph.X);

        internal float Right { get; } = glyphs.Max(glyph => glyph.X);

        internal bool IsMade { get; set; }

        internal IPathBuilder? Shape { get; set; }

        internal int Points { get; set; }

        internal PageGlyph[] Pictures { get; set; } = [];

        internal Dictionary<PageShadowKey, PageTextPicture?> Shadows { get; } = [];
    }

    // False when the font cannot set the text after all, which the page's next layout knows too.
    private bool TryDrawPageGlyphs(IDrawingContext context, TextRunItem run, PageTextFont font)
    {
        if (run.Advances.Count < run.Text.Length || !Draws(font.Size))
            return true;
        if (PlacedOf(run, font) is not { } placed)
            return true;
        if (placed.Pieces.Length == 0)
            return false;
        var shown = new List<PagePiece>(placed.Pieces.Length);
        foreach (PagePiece piece in placed.Pieces)
            if (Visible(AreaOf(piece, run, font, run.Shadows)))
                shown.Add(piece);
        for (int s = run.Shadows.Count - 1; s >= 0; s--)
            if (!run.Shadows[s].Color.IsTransparent)
                foreach (PagePiece piece in shown)
                    DrawPageShadow(context, run, font, piece, run.Shadows[s]);
        float baseline = SnapBaseline(run.Baseline, font.Size);
        foreach (PagePiece piece in shown)
        {
            Make(context, piece, font);
            if (piece.Shape is { } shape && Shows(piece))
                FillText(context, shape, AreaOf(piece, run, font, []), run.X, baseline, ToColor(run.Color));
            foreach (PageGlyph glyph in piece.Pictures)
                DrawPageGlyph(context, run, font, glyph, baseline);
        }
        return true;
    }

    private static DisplayRect AreaOf(PagePiece piece, TextRunItem run, PageTextFont font, IReadOnlyList<TextShadow> shadows)
    {
        float ink = 2 * font.Size;
        foreach (TextShadow shadow in shadows)
            ink = Math.Max(ink, 2 * font.Size + Math.Max(Math.Abs(shadow.OffsetX), Math.Abs(shadow.OffsetY)) + 2 * shadow.Blur);
        return new DisplayRect(
            run.X + piece.Left - ink,
            run.Baseline - font.Size - ink,
            piece.Right - piece.Left + 2 * ink,
            font.Size + 2 * ink
        );
    }

    private bool Shows(PagePiece piece)
    {
        _shownPoints += piece.Points;
        return _shownPoints <= MostPagePoints;
    }

    private bool Shows(PageTextPicture? picture)
    {
        _shownPixels += BytesOf(picture);
        return _shownPixels <= MostPagePixels;
    }

    // Null where the frame has no time left for it.
    private PageRun? PlacedOf(TextRunItem run, PageTextFont font)
    {
        var key = RunKey.Of(run);
        if (!_pageRuns.TryGetValue(key, out PageRun? placed))
        {
            if (!MayMakeText())
                return null;
            long began = Stopwatch.GetTimestamp();
            IReadOnlyList<PageGlyph> glyphs = font.Place(run.Text, run.Context, run.Advances);
            var pieces = new List<PagePiece>();
            for (int start = 0; start < glyphs.Count; )
            {
                int end = start + 1;
                while (
                    end < glyphs.Count
                    && end - start < PageGlyphsPerPiece
                    && Math.Abs(glyphs[end].X - glyphs[start].X) < PageWidthPerPiece
                )
                    end++;
                pieces.Add(new PagePiece([.. glyphs.Skip(start).Take(end - start)]));
                start = end;
            }
            _pageRuns[key.Stored()] = placed = new PageRun([.. pieces]);
            _spentOnText += Stopwatch.GetElapsedTime(began);
        }
        placed.LastUsed = _frame;
        return placed;
    }

    private void Make(IDrawingContext context, PagePiece piece, PageTextFont font)
    {
        if (piece.IsMade || !MayMakeText())
            return;
        long start = Stopwatch.GetTimestamp();
        var outline = new TextOutline();
        var pictures = new List<PageGlyph>();
        foreach (PageGlyph glyph in piece.Glyphs)
            if (font.IsPicture(glyph.Glyph))
                pictures.Add(glyph);
            else if (outline.Points < MostPagePoints)
                font.WriteGlyph(glyph.Glyph, new MovedOutline(outline, glyph.X, glyph.Y, font.Size));
        if (_pagePoints + outline.Points > MostPagePoints)
            foreach (PageRun run in _pageRuns.Values)
            foreach (PagePiece made in run.Pieces)
                ForgetShape(made);
        piece.IsMade = true;
        piece.Pictures = [.. pictures];
        _spentOnText += Stopwatch.GetElapsedTime(start);
        if (outline.Points == 0)
            return;
        IPathBuilder path = context.CreatePath();
        path.FillByWinding();
        outline.WriteTo(new PathSink(path), 0, 0);
        piece.Shape = path;
        piece.Points = outline.Points;
        _pagePoints += outline.Points;
    }

    // Fills letters as ShapedText is drawn: light text gets the fuller edges of a browser's gamma from a second pass, and what
    // is translucent is so as a whole.
    private static void FillText(
        IDrawingContext context,
        IPathBuilder shape,
        DisplayRect ink,
        float x,
        float baseline,
        Color color
    )
    {
        if (color.A == 0)
            return;
        float lift = ShapedText.EdgeLift(color);
        uint state = context.SaveState();
        bool isGroup = lift > 0 && color.A < 255;
        if (isGroup)
        {
            context.SetClip(ink.X, ink.Y, ink.Width, ink.Height, aliased: true);
            context.PushOpacity(color.A / 255f);
            color = color with { A = 255 };
        }
        context.MultiplyTransform(Matrix3x2.CreateTranslation(x, baseline));
        context.FillPath(shape, color);
        if (lift > 0)
            context.FillPath(shape, color with { A = (byte)MathF.Round(lift * 255) });
        if (isGroup)
            context.PopOpacity();
        context.RestoreState(state);
    }

    private float PageTextScale
    {
        get
        {
            (float x, float y) = GroupScale;
            return _scale * Finer(Math.Max(x, y));
        }
    }

    private void DrawPageGlyph(IDrawingContext context, TextRunItem run, PageTextFont font, PageGlyph glyph, float baseline)
    {
        DisplayColor color = run.Color with { A = 1 };
        var key = new PageGlyphKey(font.Outlines, glyph.Glyph, font.Size, PageTextScale, color);
        if (_pageGlyphs.TryGetValue(key, out (PageTextPicture? Picture, long LastUsed) known))
            _pageGlyphs[key] = known with { LastUsed = _frame };
        else if (MayMakeText())
        {
            long start = Stopwatch.GetTimestamp();
            known = (font.DrawGlyph(glyph.Glyph, key.Scale, color), _frame);
            _spentOnText += Stopwatch.GetElapsedTime(start);
            MakeRoom(BytesOf(known.Picture));
            _pageGlyphs[key] = known;
        }
        float x = run.X + glyph.X;
        if (known.Picture is { } picture && !run.Color.IsTransparent && Shows(picture))
            Draw(context, picture, KeepsPixels ? Snap(x) : x, baseline + glyph.Y, Math.Clamp(run.Color.A, 0, 1));
    }

    private void DrawPageShadow(IDrawingContext context, TextRunItem run, PageTextFont font, PagePiece piece, TextShadow shadow)
    {
        float x = run.X + shadow.OffsetX;
        float baseline = SnapBaseline(run.Baseline, font.Size, shadow.OffsetY);
        // A blur spreads as a Gaussian of half its size does; under a tenth of a pixel it does not show.
        float deviation = shadow.Blur * _scale / 2 > 0.1f ? shadow.Blur / 2 : 0;
        Make(context, piece, font);
        if (deviation == 0 && piece.Pictures.Length == 0)
        {
            if (piece.Shape is { } shape && Shows(piece))
                FillText(context, shape, AreaOf(piece, run, font, [shadow]), x, baseline, ToColor(shadow.Color));
            return;
        }
        var key = new PageShadowKey(shadow.Color, deviation, PageTextScale);
        if (!piece.Shadows.TryGetValue(key, out PageTextPicture? picture))
        {
            if (!MayMakeText() || _shownPixels >= MostPagePixels)
                return;
            long start = Stopwatch.GetTimestamp();
            picture = font.DrawShadow(piece.Glyphs, key.Scale, shadow.Color, deviation);
            _spentOnText += Stopwatch.GetElapsedTime(start);
            MakeRoom(BytesOf(picture));
            piece.Shadows[key] = picture;
        }
        if (picture is { } pixels && Shows(pixels))
            Draw(context, pixels, x, baseline, 1);
    }

    private static void Draw(IDrawingContext context, PageTextPicture picture, float x, float baseline, float opacity) =>
        context.DrawImageData(
            picture.Pixels,
            picture.Width,
            picture.Height,
            x + picture.Bounds.X,
            baseline + picture.Bounds.Y,
            picture.Bounds.Width,
            picture.Bounds.Height,
            BitmapInterpolation.Linear,
            opacity
        );

    private static long BytesOf(PageTextPicture? picture) => picture?.Pixels.Length ?? 0;

    private void MakeRoom(long bytes)
    {
        if (_pagePixels + bytes > MostPagePixels)
        {
            _pageGlyphs.Clear();
            foreach (PageRun run in _pageRuns.Values)
            foreach (PagePiece piece in run.Pieces)
                piece.Shadows.Clear();
            _pagePixels = 0;
        }
        _pagePixels += bytes;
    }

    private void ForgetShape(PagePiece piece)
    {
        piece.Shape?.Dispose();
        _pagePoints -= piece.Points;
        (piece.Shape, piece.Points, piece.IsMade) = (null, 0, false);
    }

    private void Forget(PageRun run)
    {
        foreach (PagePiece piece in run.Pieces)
        {
            ForgetShape(piece);
            foreach (PageTextPicture? picture in piece.Shadows.Values)
                _pagePixels -= BytesOf(picture);
        }
    }

    private void ForgetPageText()
    {
        foreach (PageRun run in _pageRuns.Values)
            Forget(run);
        _pageRuns.Clear();
        _pageGlyphs.Clear();
        _pagePixels = 0;
    }

    // The runs, the points of their shapes and the bytes of their pictures held for the next frame.
    internal (int Runs, long Points, long Bytes) PageText => (_pageRuns.Count, _pagePoints, _pagePixels);
}
