// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/render/cpdf_imagerenderer.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;
using Darkraise.Pdf.Content;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Rendering;

// Pictures.
internal sealed partial class PageRenderer
{
    private const long MaxKeptImageBytes = 64L << 20;

    private readonly Dictionary<PdfStream, (PdfImage? Image, SizeI Needed)> _images = [];

    private void DrawImage(ImageObject one, DrawingState state, in Matrix3x2 toPixels, RectI place)
    {
        Matrix3x2 matrix = one.Matrix * toPixels;
        if (!IsUsable(matrix) || !_layers.IsShown(one.Stream.Dictionary.GetDictionary("OC")))
            return;
        if (ReadImage(one, matrix) is not { } image)
            return;

        // A picture's own mask is used in place of that of its state.
        SetEffects(image.Mask is null ? state : state with { SoftMask = null }, toPixels, place);
        _canvas.Opacity = state.FillAlpha;
        if (image.Kind == PdfPixelKind.Coverage)
        {
            DrawInk(Place(image, matrix), state, toPixels);
            return;
        }

        var placed = new PlacedImage(image, matrix, _canvas.ClipBounds, _work);
        if (placed.Area.IsEmpty)
            return;
        if (state is { OverprintsFill: true, OverprintMode: 0, FillAlpha: 1, Blend: PaintBlend.Normal } && image.HasInks)
            _canvas.Blend = PaintBlend.Darken;
        PlacedImage? mask = image.Mask is null
            ? null
            : new PlacedImage(image.Mask, matrix, _canvas.ClipBounds, _work)
            {
                IsMask = image.Mask.Kind == PdfPixelKind.Coverage,
            };
        _canvas.Fill(
            GraphicsPath.Rectangle(ToRectangle(placed.Area)),
            new PicturePaint(placed, mask, image.Matte, GetTransfer(state.Transfer ?? _transfer))
        );
    }

    private IPlacedMask Place(PdfImage image, in Matrix3x2 matrix)
    {
        const float Upright = 0.01f;
        return
            _isInGlyph
            && Math.Abs(matrix.M12) < Upright * Math.Abs(matrix.M11)
            && Math.Abs(matrix.M21) < Upright * Math.Abs(matrix.M22)
            ? new GlyphMask(
                image,
                new ContentBox(0, 0, 1, 1).Transform(matrix),
                matrix.M11 < 0,
                matrix.M22 > 0,
                _canvas.ClipBounds,
                _work
            )
            : new PlacedImage(image, matrix, _canvas.ClipBounds, _work) { IsMask = true };
    }

    // Lays the colour of the state on through a mask.
    private void DrawInk(IPlacedMask mask, DrawingState state, in Matrix3x2 toPixels)
    {
        if (mask.Area.IsEmpty)
            return;
        GraphicsPath area = GraphicsPath.Rectangle(ToRectangle(mask.Area));
        if (GetPattern(state.Fill) is { } pattern)
        {
            BeginGroup(mask.Area, true, false);
            BeginGroup(mask.Area, true, false);
            _canvas.Fill(area, new InkPaint(mask, Vector4.One));
            _canvas.Mask = _canvas.EndMask(MaskKind.Alpha);
            FillPattern(pattern, state.Fill, state.Transfer, toPixels, () => { });
            _canvas.EndGroup();
        }
        else if (GetColor(state.Fill, state) is { } color)
        {
            _canvas.Fill(area, new InkPaint(mask, color));
        }
    }

    private PdfImage? ReadImage(ImageObject one, in Matrix3x2 matrix)
    {
        var needed = new SizeI(
            (int)Math.Min(MathF.Ceiling(PdfMatrix.GetHorizontalScale(matrix)), PdfImage.MaxSide),
            (int)Math.Min(MathF.Ceiling(PdfMatrix.GetVerticalScale(matrix)), PdfImage.MaxSide)
        );
        if (
            _images.TryGetValue(one.Stream, out var known)
            && (known.Image is null || (known.Needed.Width >= needed.Width && known.Needed.Height >= needed.Height))
        )
        {
            return known.Image;
        }

        PdfImage? image = new ImageReader(_file, _work, needed, _cancellationToken).Read(one.Stream, one.Resources, false);
        _images.Remove(one.Stream);
        if (_images.Values.Sum(kept => kept.Image?.Bytes ?? 0) + (image?.Bytes ?? 0) > MaxKeptImageBytes)
            _images.Clear();
        if (image is null || image.Bytes <= MaxKeptImageBytes)
            _images[one.Stream] = (image, needed);
        return image;
    }
}
