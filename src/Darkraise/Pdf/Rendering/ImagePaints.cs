using System.Numerics;
using System.Runtime.InteropServices;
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
    internal override bool HasPixels { get; } = mask is null && transfer is null && image.HasPixels;

    internal override ReadOnlySpan<uint> GetPixels(int x, int y, int count) => image.GetPixels(y).Slice(x - image.Area.X, count);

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

/// <summary>The copies of a tile that cover a part of the page, each over those before it.</summary>
internal sealed class TilePaint(RectI area) : Paint
{
    private const int Full = 255;

    // Four bytes a pixel, the colours already multiplied by how opaque they are.
    private readonly byte[] _pixels = new byte[4L * area.Width * area.Height];

    /// <summary>Lays a copy down, as far as it is in the area.</summary>
    /// <param name="tile">Its pixels, as this has them.</param>
    /// <param name="place">Where it lies.</param>
    /// <param name="shown">The part of that which is in the area.</param>
    internal void Add(ReadOnlySpan<byte> tile, RectI place, RectI shown)
    {
        for (int y = shown.Y; y < shown.Bottom; y++)
        {
            ReadOnlySpan<byte> from = tile.Slice(4 * (((y - place.Y) * place.Width) + shown.X - place.X), 4 * shown.Width);
            Span<byte> to = _pixels.AsSpan(4 * (((y - area.Y) * area.Width) + shown.X - area.X), from.Length);
            for (int i = 0; i < from.Length; i += 4)
            {
                int left = Full - from[i + 3];
                if (left == 0)
                {
                    from.Slice(i, 4).CopyTo(to[i..]);
                    continue;
                }

                if (MemoryMarshal.Read<uint>(from.Slice(i, 4)) == 0)
                    continue;
                for (int part = i; part < i + 4; part++)
                    to[part] = (byte)(from[part] + (((to[part] * left) + (Full / 2)) / Full));
            }
        }
    }

    public override void Fill(in Matrix3x2D toPaint, int x, int y, Span<Vector4> pixels)
    {
        ReadOnlySpan<byte> from = _pixels.AsSpan(4 * (((y - area.Y) * area.Width) + x - area.X), 4 * pixels.Length);
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Vector4(from[4 * i], from[(4 * i) + 1], from[(4 * i) + 2], from[(4 * i) + 3]) / Full;
    }
}
