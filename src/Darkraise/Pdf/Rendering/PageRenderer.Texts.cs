// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/render/cpdf_textrenderer.cpp, core/fxge/cfx_renderdevice.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Graphics.Text;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Fonts;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

// Texts.
internal sealed partial class PageRenderer
{
    // Larger glyphs are drawn where they are, smaller ones on whole rows of pixels.
    private const float LargestSnapped = 50;

    private readonly Dictionary<FontProgram, GlyphPainter> _painters = [];
    private readonly HashSet<DrawnFont> _openFonts = [];
    private readonly GlyphCoverages _coverages = new();

    private void DrawText(TextObject text, DrawingState state, in Matrix3x2 toPixels, RectI place)
    {
        const int Invisible = 3,
            ClipOnly = 7;
        if (text.Size == 0 || text.Style.Mode == Invisible || !IsUsable(text.Matrix * toPixels))
            return;
        if (text.Font is DrawnFont drawn)
        {
            DrawGlyphForms(text, drawn, state, toPixels, place);
            return;
        }

        if (text.Style.Mode == ClipOnly)
            return;
        bool isStroked = text.Style.IsStroked,
            isFilled = text.Style.Mode is 0 or 2 or 4 or 6;
        bool isWhole = TryBeginWhole(state, toPixels, place, isFilled && isStroked && state.StrokeAlpha < 1);
        if (isFilled)
        {
            _canvas.Opacity = state.FillAlpha;
            if (GetPattern(state.Fill) is { } pattern)
            {
                Matrix3x2 matrix = toPixels;
                FillPattern(
                    pattern,
                    state.Fill,
                    state.Transfer,
                    toPixels,
                    () => Clip(GetOutline([text], matrix), FillRule.NonZero)
                );
            }
            else if (GetColor(state.Fill, state) is { } color)
            {
                var paint = new SolidPaint(color);
                bool isPlain = _canvas.Matrix == Matrix3x2D.Identity;
                foreach ((GraphicsPath outline, Matrix3x2 matrix) in GetGlyphs(text))
                {
                    bool isSnapped = TrySnap(matrix * toPixels, out Matrix3x2 snapped);
                    if (!isSnapped || !isPlain || !_coverages.TryDraw(_canvas, outline, snapped, paint))
                        _canvas.Fill(outline, ToCanvas(snapped), paint);
                }
            }
        }

        if (isStroked && Matrix3x2.Invert(text.Transform, out Matrix3x2 back))
        {
            _canvas.Opacity = state.StrokeAlpha;
            Matrix3x2 matrix = text.Transform * toPixels;
            Stroke pen = GetPen(state, text.Style.LineWidth, matrix);
            var path = new PathBuilder();
            foreach ((GraphicsPath outline, Matrix3x2 toText) in GetGlyphs(text))
                path.AddPath(outline, ToCanvas(toText * back));
            if (GetPattern(state.Stroke) is { } pattern)
            {
                FillPattern(
                    pattern,
                    state.Stroke,
                    state.Transfer,
                    toPixels,
                    () => Clip(GetOutline(path.ToPath(), pen, matrix), FillRule.NonZero)
                );
            }
            else if (GetColor(state.Stroke, state) is { } color)
            {
                StrokePath(path.ToPath(), pen, matrix, new SolidPaint(color));
            }
        }

        if (isWhole)
            _canvas.EndGroup();
    }

    // Small upright glyphs stand on whole rows, so that those of a line look alike.
    private static bool TrySnap(Matrix3x2 matrix, out Matrix3x2 snapped)
    {
        snapped = matrix;
        if (Math.Abs(matrix.M11) + Math.Abs(matrix.M12) > LargestSnapped || matrix.M12 != 0 || matrix.M21 != 0)
            return false;
        const float Thirds = 3;
        snapped.M31 = MathF.Floor(matrix.M31 * Thirds) / Thirds;
        snapped.M32 = MathF.Round(matrix.M32, MidpointRounding.AwayFromZero);
        return true;
    }

    private GraphicsPath GetOutline(IReadOnlyList<TextObject> texts, in Matrix3x2 toPixels)
    {
        var path = new PathBuilder();
        foreach (TextObject text in texts)
        {
            foreach ((GraphicsPath outline, Matrix3x2 matrix) in GetGlyphs(text))
                path.AddPath(outline, ToCanvas(matrix * toPixels));
        }

        return path.ToPath();
    }

    // The outlines of a text's glyphs in ems, whose rows go down, and where each lies.
    private IEnumerable<(GraphicsPath Outline, Matrix3x2 Matrix)> GetGlyphs(TextObject text)
    {
        PdfFont font = text.Font;
        _work.Charge((long)text.Codes.Length * GlyphCost);
        for (int i = 0; i < text.Codes.Length; i++)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            uint code = text.Codes[i];
            int glyph = font.GetGlyph(code);
            FontProgram? program = font.Program;
            if (glyph < 0 || program is null)
            {
                program = StandardFonts.Get(StandardFont.Sans);
                glyph = program.Unicode?.Find(font.GetText(code)) ?? 0;
                if (glyph == 0)
                    continue;
            }

            GraphicsPath outline = GetOutline(program, glyph);
            if (outline.IsEmpty)
                continue;
            Vector2 origin = text.GetOrigin(i);
            float width = 1;
            if (font.HasOtherWidths && program.GetWidth(glyph) is var own and > 0 && font.GetWidth(code) is var wanted and > 0)
            {
                if (wanted < own)
                    width = (float)wanted / own;
                else if (wanted > own + 1)
                    origin.X += (wanted - own) * text.Size / 2000;
            }

            yield return (outline, new Matrix3x2(text.Size * width, 0, 0, -text.Size, origin.X, origin.Y) * text.Matrix);
        }
    }

    private GraphicsPath GetOutline(FontProgram program, int number)
    {
        int glyph = program.GetGlyph(number);
        if (glyph < 0)
            return GraphicsPath.Empty;
        if (!_painters.TryGetValue(program, out GlyphPainter? painter))
            _painters[program] = painter = new GlyphPainter(program.Instance);
        try
        {
            GraphicsPath outline = painter.GetOutline((ushort)glyph, _cancellationToken);
            _work.Charge(outline.Points.Length);
            return outline;
        }
        catch (FileFormatException)
        {
            return GraphicsPath.Empty;
        }
    }

    // Glyphs that the file draws itself.
    private void DrawGlyphForms(TextObject text, DrawnFont font, DrawingState state, in Matrix3x2 toPixels, RectI place)
    {
        if (!_openFonts.Add(font))
            return;
        _work.Charge((long)text.Codes.Length * GlyphCost);
        ContentColor? ink = _ink;
        PdfObject? transfer = _transfer;
        _transfer = state.Transfer ?? transfer;
        bool wasInGlyph = _isInGlyph;
        SetEffects(state, toPixels, place);
        _canvas.Opacity = state.FillAlpha;
        bool isWhole = !_canvas.IsPlain;
        if (isWhole)
            BeginGroup(place, true, false);
        _isInGlyph = true;
        for (int i = 0; i < text.Codes.Length; i++)
        {
            if (font.GetProgram(text.Codes[i]) is not { } program)
                continue;
            DrawnContent content = ReadForm(program, font.Resources ?? _page.Resources, Matrix3x2.Identity);
            Matrix3x2 matrix =
                font.Matrix
                * Matrix3x2.CreateScale(text.Size)
                * Matrix3x2.CreateTranslation(text.GetOrigin(i))
                * text.Matrix
                * toPixels;
            if (!IsUsable(matrix))
                continue;
            _ink = content.HasColor ? null : ink ?? state.Fill;
            DrawObjects(content.Objects, matrix);
        }

        _isInGlyph = wasInGlyph;
        (_ink, _transfer) = (ink, transfer);
        if (isWhole)
            _canvas.EndGroup();
        _openFonts.Remove(font);
    }
}
