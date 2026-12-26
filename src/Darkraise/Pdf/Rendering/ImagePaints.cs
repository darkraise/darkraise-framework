using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Pdf.Rendering;

/// <summary>A picture, seen through its mask if it has one.</summary>
/// <param name="image">The picture.</param>
/// <param name="mask">How opaque it is, or null.</param>
/// <param name="matte">The colour it was mixed with where the mask is not opaque; null for none.</param>
/// <param name="transfer">What becomes of each level of its colours; null for the same.</param>
internal sealed class PicturePaint(PlacedImage image, PlacedImage? mask, Vector3? matte, byte[][]? transfer) : Paint
{
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        image.GetRow(y).Slice(x - image.Area.X, pixels.Length).CopyTo(pixels);
        if (mask is not null)
            Hide(x, y, pixels);
        if (transfer is null)
            return;
        foreach (ref Vector4 color in pixels)
        {
            if (color.W > 0)
                color = new Vector4(PageRenderer.Transfer(transfer, color.AsVector3() / color.W) * color.W, color.W);
        }
    }

    private void Hide(int x, int y, Span<Vector4> pixels)
    {
        if (y < mask!.Area.Y || y >= mask.Area.Bottom)
        {
            pixels.Clear();
            return;
        }

        ReadOnlySpan<Vector4> levels = mask.GetRow(y);
        for (int i = 0; i < pixels.Length; i++)
        {
            int at = x + i - mask.Area.X;
            Vector4 level = (uint)at < (uint)levels.Length ? levels[at] : Vector4.Zero;
            // A mask that lies aslant has no pixels of its own beside it.
            float shown = level.X * level.W;
            Vector4 color = pixels[i];
            if (matte is { } under && shown > 0)
            {
                Vector3 back = under / 255,
                    clean = Vector3.Clamp(((color.AsVector3() - back) / shown) + back, Vector3.Zero, Vector3.One);
                color = new Vector4(clean, color.W);
            }

            pixels[i] = color * shown;
        }
    }
}

/// <summary>A colour laid on through a mask.</summary>
internal sealed class InkPaint(IPlacedMask mask, Vector4 color) : Paint
{
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        ReadOnlySpan<Vector4> levels = mask.GetRow(y).Slice(x - mask.Area.X, pixels.Length);
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = levels[i] * color;
    }
}

/// <summary>Pixels that are ready, laid at a place of the page.</summary>
internal sealed class TilePaint(Vector4[] tile, RectI place) : Paint
{
    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels) =>
        tile.AsSpan(((y - place.Y) * place.Width) + x - place.X, pixels.Length).CopyTo(pixels);
}
