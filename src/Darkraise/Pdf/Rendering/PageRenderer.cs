// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/render/cpdf_renderstatus.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Color;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

/// <summary>Draws what a page shows.</summary>
internal sealed partial class PageRenderer
{
    private const int MaxDepth = 64;
    private const int ObjectCost = 64;
    private const int GlyphCost = 16;

    private readonly PdfPage _page;
    private readonly PdfFile _file;
    private readonly Canvas _canvas;
    private readonly PdfWork _contents;
    private readonly PdfWork _work;
    private readonly OptionalContent _layers;
    private readonly CancellationToken _cancellationToken;
    private readonly Dictionary<PdfObject, byte[][]?> _transfers = [];
    private readonly HashSet<PdfStream> _openMasks = [];
    private readonly Dictionary<(PdfStream Form, Matrix3x2 Around), DrawnContent> _forms = [];
    private int _depth;

    // The colour of what does not say its own: a glyph's or a tile's.
    private ContentColor? _ink;

    // The transfer function of what holds a glyph or a tile.
    private PdfObject? _transfer;

    // In a glyph drawn by the file, rectangles are not moved to whole pixels.
    private bool _isInGlyph;

    internal PageRenderer(PdfPage page, PdfFile file, Canvas canvas, CancellationToken cancellationToken)
    {
        _page = page;
        _file = file;
        _canvas = canvas;
        _contents = new PdfWork(file.Limits.MaxContentBytes, "page contents");
        _work = new PdfWork(file.Limits.MaxDrawingWork, "drawing a page");
        _layers = new OptionalContent(file, _work);
        _cancellationToken = cancellationToken;
    }

    /// <summary>Draws the page.</summary>
    /// <param name="toPixels">From the page's space to the canvas's pixels.</param>
    /// <param name="hasAnnotations">Whether the notes, stamps and form fields on it are drawn too.</param>
    internal void Draw(in Matrix3x2 toPixels, bool hasAnnotations)
    {
        CanvasScope scope = Save();
        DrawObjects(ContentReader.Read(_page, _file, _contents, true, _cancellationToken), toPixels);
        scope.End();
        if (hasAnnotations)
            DrawAnnotations(toPixels);
    }

    private static bool HasBlend(IReadOnlyList<ContentObject> objects) =>
        objects.Any(one =>
            one.State?.Blend is not (null or PaintBlend.Normal) || one is FormObject form && HasBlend(form.Objects)
        );

    private static Matrix3x2D ToCanvas(in Matrix3x2 m) => new(m.M11, m.M21, m.M12, m.M22, m.M31, m.M32);

    private static bool IsUsable(in Matrix3x2 m)
    {
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 2; column++)
            {
                if (!float.IsFinite(m[row, column]))
                    return false;
            }
        }

        // PDFium's rule for a matrix that leaves something to see.
        return (m.M11 != 0 && m.M22 != 0) || (m.M12 != 0 && m.M21 != 0);
    }

    private CanvasScope Save() => new(_canvas);

    private void DrawObjects(IReadOnlyList<ContentObject> objects, in Matrix3x2 toPixels)
    {
        if (_depth == MaxDepth)
            return;
        _depth++;
        RectI all = _canvas.ClipBounds;
        ContentClip? clip = null;
        CanvasScope scope = Save();
        foreach (ContentObject one in objects)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _work.Charge(ObjectCost);
            if (one.State is not { } state || !_layers.IsShown(one.Mark))
                continue;
            RectI place = RectI.Intersect(Pixels.Around(one.Box.Transform(toPixels).Grow(1)), all);
            if (place.IsEmpty)
                continue;
            if (!ReferenceEquals(state.Clip, clip))
            {
                if (clip is null || !ReferenceEquals(state.Clip?.Before, clip))
                {
                    scope.End();
                    scope = Save();
                    AddClips(state.Clip, null, toPixels);
                }
                else
                {
                    AddClips(state.Clip, clip, toPixels);
                }

                clip = state.Clip;
            }

            place = RectI.Intersect(place, _canvas.ClipBounds);
            if (place.IsEmpty)
                continue;
            _work.Charge((long)place.Width * place.Height);
            CanvasScope alone = Save();
            DrawObject(one, state, toPixels, place);
            alone.End();
        }

        scope.End();
        _depth--;
    }

    private void DrawObject(ContentObject one, DrawingState state, in Matrix3x2 toPixels, RectI place)
    {
        switch (one)
        {
            case FormObject form:
                DrawForm(form, state, toPixels, place);
                break;
            case PathObject path:
                DrawPath(path, state, toPixels, place);
                break;
            case TextObject text:
                DrawText(text, state, toPixels, place);
                break;
            case ImageObject image:
                DrawImage(image, state, toPixels, place);
                break;
            case ShadingObject shading:
                SetEffects(state, toPixels, place);
                _canvas.Opacity = state.FillAlpha;
                DrawShading(shading.Shading, shading.Matrix * toPixels, false);
                break;
        }
    }

    private void AddClips(ContentClip? clip, ContentClip? until, in Matrix3x2 toPixels)
    {
        var clips = new Stack<ContentClip>();
        for (; clip is not null && !ReferenceEquals(clip, until); clip = clip.Before)
        {
            _work.Charge(ObjectCost);
            clips.Push(clip);
        }

        foreach (ContentClip one in clips)
        {
            if (_canvas.ClipBounds.IsEmpty)
                return;
            if (one.Path is not { } path)
            {
                Clip(GetOutline(one.Texts, toPixels), FillRule.NonZero);
            }
            else if (path.GetRectangle(toPixels) is { } rectangle)
            {
                Clip(Pixels.Around(rectangle));
            }
            else
            {
                _work.Charge(path.Points.Length);
                Clip(path.ToGraphics(toPixels), one.Rule);
            }
        }
    }

    private void Clip(RectI pixels) => _canvas.ClipToPixels(new Box(pixels.X, pixels.Y, pixels.Right, pixels.Bottom));

    private void Clip(GraphicsPath path, FillRule rule)
    {
        RectI bounds = _canvas.ClipBounds;
        _work.Charge((long)bounds.Width * bounds.Height);
        _canvas.Clip(path, rule);
    }

    // What is done to an object as a whole.
    private void SetEffects(DrawingState state, in Matrix3x2 toPixels, RectI place)
    {
        _canvas.Blend = state.Blend;
        if (state.SoftMask is { } mask)
            _canvas.Mask = GetMask(mask, state.SoftMaskMatrix, toPixels, place);
    }

    // The same for an object of several parts, which is then drawn as one.
    private bool TryBeginWhole(DrawingState state, in Matrix3x2 toPixels, RectI place, bool isKnockout = false)
    {
        if (state is { Blend: PaintBlend.Normal, SoftMask: null } && !isKnockout)
            return false;
        SetEffects(state, toPixels, place);
        BeginGroup(place, true, isKnockout);
        return true;
    }

    private void BeginGroup(RectI place, bool isIsolated, bool isKnockout)
    {
        Clip(place);
        RectI bounds = _canvas.ClipBounds;
        _work.Charge(4L * bounds.Width * bounds.Height);
        _canvas.BeginGroup(isIsolated, isKnockout);
    }

    private void DrawForm(FormObject form, DrawingState state, in Matrix3x2 toPixels, RectI place)
    {
        if (!_layers.IsShown(form.Dictionary.GetDictionary("OC")))
            return;
        Matrix3x2 matrix = form.Matrix * toPixels;
        if (!IsUsable(matrix))
            return;
        PdfDictionary? group = form.Group;
        float alpha = group is null ? 1 : state.FillAlpha;
        bool isKnockout = group?.GetBoolean("K", false) == true,
            isIsolated = group?.GetBoolean("I", false) == true,
            hasBlend = (isIsolated || state.Blend != PaintBlend.Normal) && HasBlend(form.Objects);
        if (state is { Blend: PaintBlend.Normal, SoftMask: null } && alpha == 1 && !isKnockout && !hasBlend)
        {
            DrawObjects(form.Objects, matrix);
            return;
        }

        SetEffects(state, toPixels, place);
        _canvas.Opacity = alpha;
        BeginGroup(place, isIsolated || !HasBlend(form.Objects), isKnockout);
        DrawObjects(form.Objects, matrix);
        _canvas.EndGroup();
    }

    /// <summary>What a tile, a glyph or a mask shows, which is read once.</summary>
    private DrawnContent ReadForm(PdfStream form, PdfDictionary resources, in Matrix3x2 around)
    {
        if (!_forms.TryGetValue((form, around), out DrawnContent? content))
        {
            content = ContentReader.ReadForm(form, resources, _file, _contents, DrawingState.Default, around, _cancellationToken);
            _forms[(form, around)] = content;
        }

        return content;
    }

    private Mask? GetMask(PdfDictionary dictionary, in Matrix3x2 around, in Matrix3x2 toPixels, RectI place)
    {
        if (dictionary["G"] is not PdfStream form || _depth == MaxDepth || !_openMasks.Add(form))
            return null;
        MaskKind kind = dictionary.GetName("S") == "Alpha" ? MaskKind.Alpha : MaskKind.Luminosity;
        DrawnContent content = ReadForm(form, _page.Resources, around);
        CanvasScope scope = Save();
        _canvas.Mask = null;
        _canvas.Blend = PaintBlend.Normal;
        _canvas.Opacity = 1;
        ContentColor? ink = _ink;
        _ink = null;
        BeginGroup(place, true, false);
        DrawObjects(content.Objects, toPixels);
        Mask mask = _canvas.EndMask(kind, GetBackdrop(dictionary, form), GetTransfer(dictionary["TR"])?[0]);
        _ink = ink;
        _openMasks.Remove(form);
        scope.End();
        return mask;
    }

    // The colour under a mask's group, which is black where PDFium knows no other.
    private ColorRgba GetBackdrop(PdfDictionary mask, PdfStream form)
    {
        var black = new ColorRgba(0, 0, 0, 255);
        if (
            mask.GetArray("BC") is not { } written
            || form.Dictionary.GetDictionary("Group") is not { } group
            || group["CS"] is PdfNull
            || _file.Colors.Find(group["CS"], form.Dictionary.GetDictionary("Resources"), _contents, _cancellationToken)
                is not { IsSpecial: false, IsNormal: true } space
            || space.Family == PdfColorFamily.Lab
        )
        {
            return black;
        }

        float[] values = new float[space.Components];
        DrawingState.GetNumbers(written, values.Length).CopyTo(values);
        Vector3 rgb = Vector3.Clamp(space.GetRgb(values), Vector3.Zero, Vector3.One) * 255;
        return new ColorRgba((byte)rgb.X, (byte)rgb.Y, (byte)rgb.Z, 255);
    }

    // What a transfer function makes of each of 256 levels: one table, or one each for red, green and blue.
    private byte[][]? GetTransfer(PdfObject? source)
    {
        const int Levels = 256;
        if (source is null or PdfNull or PdfName)
            return null;
        if (_transfers.TryGetValue(source, out byte[][]? known))
            return known;
        PdfObject[] sources = source is PdfArray several ? [several[0], several[1], several[2]] : [source];
        byte[][]? tables = new byte[sources.Length][];
        for (int i = 0; i < sources.Length && tables is not null; i++)
        {
            PdfFunction? function = PdfFunction.Read(sources[i], _contents, _file.Limits.MaxStreamBytes, _cancellationToken);
            if (function is null || function.Inputs != 1)
            {
                tables = null;
                break;
            }

            _work.Charge(Levels * function.Cost);
            float[] result = new float[function.Outputs];
            tables[i] = new byte[Levels];
            for (int level = 0; level < Levels; level++)
            {
                tables[i][level] = function.Call([level / 255f], result)
                    ? (byte)Math.Round(Math.Clamp(result[0], 0, 1) * 255, MidpointRounding.AwayFromZero)
                    : (byte)level;
            }
        }

        _transfers[source] = tables;
        return tables;
    }

    internal static Vector3 Transfer(byte[][] tables, Vector3 rgb)
    {
        Vector3 level = (Vector3.Clamp(rgb, Vector3.Zero, Vector3.One) * 255) + new Vector3(0.5f);
        return new Vector3(tables[0][(int)level.X], tables[tables.Length / 2][(int)level.Y], tables[^1][(int)level.Z]) / 255;
    }

    // What a colour looks like; null when nothing is to be drawn.
    private Vector4? GetColor(ContentColor color, DrawingState state)
    {
        color = _ink ?? color;
        if (color.Rgb is not { } rgb)
            return null;
        if (GetTransfer(state.Transfer ?? _transfer) is { } tables)
        {
            rgb = Transfer(tables, rgb);
        }

        return new Vector4(rgb, 1);
    }

    private PdfObject? GetPattern(ContentColor color) => _ink is null ? color.Pattern : null;

    private void DrawAnnotations(in Matrix3x2 toPixels)
    {
        if (_page.Dictionary.GetArray("Annots") is not { } notes)
            return;
        const int Hidden = 2,
            StaysUpright = 16,
            NotOnScreen = 32;
        // Form fields lie over the rest.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < notes.Count; i++)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                _work.Charge(ObjectCost);
                if (
                    notes.GetDictionary(i) is not { } note
                    || note.GetName("Subtype") == "Widget" != (pass == 1)
                    || note.GetName("Subtype") == "Popup"
                    || (note.GetInt32("F") & (Hidden | NotOnScreen)) != 0
                    || !_layers.IsShown(note.GetDictionary("OC"))
                    || note.GetArray("Rect") is not { } rectangle
                )
                {
                    continue;
                }

                ContentBox place = ContentReader.ReadBox(rectangle);
                PdfStream? form = GetAppearance(note);
                if (form is null)
                {
                    if (
                        note.GetDictionary("AP")?["N"] is not (null or PdfNull)
                        || AnnotationForm.Create(note, _contents) is not { } drawn
                    )
                        continue;
                    (form, place) = drawn;
                }

                ContentBox box = form.Dictionary.GetArray("BBox") is { } around ? ContentReader.ReadBox(around) : default;
                box = box.Transform(PdfMatrix.Read(form.Dictionary.GetArray("Matrix")) ?? Matrix3x2.Identity);
                float across = box.Width == 0 ? 1 : place.Width / box.Width,
                    down = box.Height == 0 ? 1 : place.Height / box.Height;
                Matrix3x2 matrix =
                    new Matrix3x2(across, 0, 0, down, place.Left - (box.Left * across), place.Bottom - (box.Bottom * down))
                    * (
                        (note.GetInt32("F") & StaysUpright) != 0
                            ? TurnBack(new Vector2(place.Left, place.Top))
                            : Matrix3x2.Identity
                    )
                    * toPixels;
                if (!IsUsable(matrix))
                    continue;
                CanvasScope scope = Save();
                DrawObjects(ReadForm(form, _page.Resources, Matrix3x2.Identity).Objects, matrix);
                scope.End();
            }
        }
    }

    // Undoes the page's rotation around a corner.
    private Matrix3x2 TurnBack(Vector2 corner)
    {
        Matrix3x2 turn = _page.Rotation switch
        {
            90 => new Matrix3x2(0, 1, -1, 0, 0, 0),
            180 => new Matrix3x2(-1, 0, 0, -1, 0, 0),
            270 => new Matrix3x2(0, -1, 1, 0, 0, 0),
            _ => Matrix3x2.Identity,
        };
        return Matrix3x2.CreateTranslation(-corner) * turn * Matrix3x2.CreateTranslation(corner);
    }

    // How a note looks while nothing is done to it.
    private static PdfStream? GetAppearance(PdfDictionary note)
    {
        PdfObject? normal = note.GetDictionary("AP")?["N"];
        if (normal is not PdfDictionary states)
            return normal as PdfStream;
        string? state = note.GetName("AS");
        if (string.IsNullOrEmpty(state))
        {
            string? value = note.GetName("V") ?? note.GetDictionary("Parent")?.GetName("V");
            state = value is not null && states[value] is not PdfNull ? value : "Off";
        }

        return states[state] as PdfStream;
    }

    /// <summary>Brings the canvas back to how it was, whatever was done to it since.</summary>
    private readonly struct CanvasScope
    {
        private readonly Canvas _canvas;

        internal CanvasScope(Canvas canvas)
        {
            _canvas = canvas;
            canvas.Save();
        }

        internal void End() => _canvas.Restore();
    }
}
