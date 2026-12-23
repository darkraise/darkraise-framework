using Darkraise.Layout.Painting;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Controls.Web;

internal sealed partial class DisplayListPainter
{
    private readonly Dictionary<ShadowShape, (ShadowRaster Raster, long LastUsed)> _shadows = [];

    // The core rasterizer draws a blurred shadow; IDrawingContext.DrawBoxShadow, the framework's own look, has no inset one,
    // is darker than a browser's and lies under the box too.
    private void PaintShadow(IDrawingContext context, BoxShadowItem shadow)
    {
        if (shadow.Color.IsTransparent)
            return;
        DisplayRect box = Snap(shadow.Bounds);
        if (!Visible(shadow.IsInset ? box : Reach(shadow, box)))
            return;
        if (!(shadow.Blur * _scale > 0.05f))
        {
            PaintSharpShadow(context, shadow, box);
            return;
        }
        // Under a transform the parts would meet inside device pixels, where their edges show.
        bool keepsPixels = KeepsPixels;
        var shape = ShadowShape.Of(shadow, box, _scale, isWhole: !keepsPixels);
        ShadowRaster raster = _shadows.TryGetValue(shape, out (ShadowRaster Raster, long LastUsed) held)
            ? held.Raster
            : ShadowRasterizer.Rasterize(shape);
        _shadows[shape] = (raster, _frame);
        uint state = context.SaveState();
        if (shape.NeedsClip && shadow.IsInset)
            ClipTo(context, box, shadow.Radii);
        else if (shape.NeedsClip)
            ClipAround(context, Union(Reach(shadow, box), box), Hidden(shadow, box));
        foreach (ShadowPart part in raster.PartsFor(box))
        {
            // The parts of a raster made smaller do not end on device pixels by themselves.
            DisplayRect bounds = keepsPixels ? Snap(part.Bounds) : part.Bounds;
            if (!bounds.IsEmpty && Visible(bounds))
                context.DrawImageData(
                    part.Pixels,
                    part.Width,
                    part.Height,
                    bounds.X,
                    bounds.Y,
                    bounds.Width,
                    bounds.Height,
                    BitmapInterpolation.Linear
                );
        }
        context.RestoreState(state);
    }

    // The shadow's shape without the blur.
    private static DisplayRect Cast(BoxShadowItem shadow, DisplayRect box)
    {
        float spread = shadow.IsInset ? -shadow.Spread : shadow.Spread;
        return new DisplayRect(
            box.X + shadow.OffsetX - spread,
            box.Y + shadow.OffsetY - spread,
            Math.Max(0, box.Width + 2 * spread),
            Math.Max(0, box.Height + 2 * spread)
        );
    }

    private static DisplayRect Reach(BoxShadowItem shadow, DisplayRect box)
    {
        DisplayRect cast = Cast(shadow, box);
        float blur = 1.5f * shadow.Blur + 1;
        return new DisplayRect(cast.X - blur, cast.Y - blur, cast.Width + 2 * blur, cast.Height + 2 * blur);
    }

    private void PaintSharpShadow(IDrawingContext context, BoxShadowItem shadow, DisplayRect box)
    {
        DisplayRect cast = Cast(shadow, box);
        float spread = shadow.IsInset ? -shadow.Spread : shadow.Spread;
        BoxRadii radii = ShadowShape.Spreading(shadow.Radii, box.Width, box.Height, spread);
        Color color = ToColor(shadow.Color);
        uint state = context.SaveState();
        if (shadow.IsInset)
        {
            ClipTo(context, box, shadow.Radii);
            // The box with the shape as a hole in it.
            using IPathBuilder ring = context.CreatePath();
            AddBox(ring, new DisplayRect(box.X - 1, box.Y - 1, box.Width + 2, box.Height + 2), default);
            if (!cast.IsEmpty)
                AddBox(ring, cast, radii);
            context.FillPath(ring, color);
        }
        else if (!cast.IsEmpty)
        {
            (DisplayRect Bounds, BoxRadii Radii) hidden = Hidden(shadow, box);
            if (hidden.Bounds.IsEmpty || !Overlap(cast, hidden.Bounds))
                Fill(context, cast, radii, color);
            // A corner grown by the spread holds the box's own, but not when it is moved as well.
            else if (Holds(cast, box) && (radii.IsSquare || (shadow.OffsetX == 0 && shadow.OffsetY == 0)))
            {
                using IPathBuilder path = context.CreatePath();
                AddBox(path, cast, radii);
                AddBox(path, hidden.Bounds, hidden.Radii);
                context.FillPath(path, color);
            }
            else
            {
                ClipAround(context, Union(cast, box), hidden);
                Fill(context, cast, radii, color);
            }
        }
        context.RestoreState(state);
    }

    // What the box hides of an outer shadow: all under it, but the last device pixel at its edge where it is opaque.
    private (DisplayRect Bounds, BoxRadii Radii) Hidden(BoxShadowItem shadow, DisplayRect box)
    {
        float under = shadow.IsBoxOpaque ? 1 / _scale : 0;
        return (
            new DisplayRect(box.X + under, box.Y + under, box.Width - 2 * under, box.Height - 2 * under),
            Shrink(shadow.Radii, under)
        );
    }

    private static void ClipAround(IDrawingContext context, DisplayRect area, (DisplayRect Bounds, BoxRadii Radii) hidden)
    {
        using IPathBuilder path = context.CreatePath();
        AddBox(path, area, default);
        if (!hidden.Bounds.IsEmpty)
            AddBox(path, hidden.Bounds, hidden.Radii);
        context.SetClipPath(path);
    }

    private static bool Overlap(DisplayRect a, DisplayRect b) =>
        a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    private static bool Holds(DisplayRect outer, DisplayRect inner) =>
        outer.X <= inner.X && outer.Y <= inner.Y && outer.Right >= inner.Right && outer.Bottom >= inner.Bottom;

    private static DisplayRect Union(DisplayRect a, DisplayRect b)
    {
        float x = Math.Min(a.X, b.X) - 1;
        float y = Math.Min(a.Y, b.Y) - 1;
        return new DisplayRect(x, y, Math.Max(a.Right, b.Right) + 1 - x, Math.Max(a.Bottom, b.Bottom) + 1 - y);
    }
}
