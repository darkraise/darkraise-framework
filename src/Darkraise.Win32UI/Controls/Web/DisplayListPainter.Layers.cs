using System.Numerics;
using Darkraise.Layout.Painting;
using Darkraise.Web;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Controls.Web;

// Layers with filters, masks and blend modes: their items are painted into a picture, which is then drawn with the effects.
// Where the context has no pictures, or a frame has used up its share of them, the items are drawn as they are.
internal sealed partial class DisplayListPainter
{
    // Device pixels a frame's pictures may have together, and those open at one time (four bytes each). A small picture counts
    // for more than it has, because making it takes time too.
    internal const long MostLayerPixels = 256L * 1024 * 1024;
    internal const long MostOpenLayerPixels = 48L * 1024 * 1024;
    private const long LeastLayerPixels = 64 * 1024;

    // What the current item is drawn into: the frame's context, or the innermost open picture's.
    private IDrawingContext? _target;
    private WebImageStore? _images;
    private long _layerPixels;
    private long _openLayerPixels;

    // Bounds: what the picture's items may show in, before its filters; Shown: what of the result can be seen.
    private sealed record OpenPicture(
        PushLayerItem Item,
        ILayerPicture Content,
        IDrawingContext Outer,
        DisplayRect Shown,
        long Pixels
    );

    // The visible part of the page in the open groups' coordinates; null when nothing can be seen.
    private DisplayRect? Seen()
    {
        if (_cull.IsEmpty)
            return null;
        if (_culling)
            return _cull;
        return Matrix3x2.Invert(_transform, out Matrix3x2 inverse) ? Grown(BoundsUnder(inverse, _cull), 1) : null;
    }

    private static DisplayRect Common(DisplayRect a, DisplayRect b)
    {
        float x = Math.Max(a.X, b.X);
        float y = Math.Max(a.Y, b.Y);
        return new DisplayRect(x, y, Math.Max(0, Math.Min(a.Right, b.Right) - x), Math.Max(0, Math.Min(a.Bottom, b.Bottom) - y));
    }

    private static DisplayRect Both(DisplayRect a, DisplayRect b)
    {
        if (a.IsEmpty)
            return b;
        if (b.IsEmpty)
            return a;
        float x = Math.Min(a.X, b.X);
        float y = Math.Min(a.Y, b.Y);
        return new DisplayRect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    // What the finished layer covers of the page.
    private static DisplayRect CoveredBy(PushLayerItem layer)
    {
        DisplayRect covered = layer.Bounds;
        foreach (DisplayFilter filter in layer.Filters)
            covered = filter.Spread(covered);
        return layer.BackdropFilters.Count > 0 ? Both(covered, layer.BackdropBounds) : covered;
    }

    private bool Shows(PushLayerItem layer) => CoveredBy(layer) is { IsEmpty: false } covered && Visible(covered);

    private static int EndOf(IReadOnlyList<DisplayItem> items, int start)
    {
        int open = 0;
        for (int i = start; i < items.Count; i++)
        {
            if (
                items[i]
                is PushClipItem
                    or PushTextClipItem
                    or PushScrollItem
                    or PushOpacityItem
                    or PushTransformItem
                    or PushLayerItem
            )
                open++;
            else if (items[i] is PopItem && --open == 0)
                return i;
        }
        return items.Count;
    }

    private Group OpenLayer(IDrawingContext context, PushLayerItem layer)
    {
        uint state = context.SaveState();
        if (context is ILayerContext layers && Seen() is { } seen)
        {
            DisplayRect shown = Common(seen, CoveredBy(layer));
            bool isPlain = layer.Filters.Count == 0 && layer.Mask.Count == 0 && layer.Blend == DisplayBlend.Normal;
            if (isPlain && layer.Opacity >= 1 && !layer.IsReadInside)
            {
                DrawBackdrop(layers, context, layer, shown);
                return new Group(state, null, false, _cull, _culling, _transform);
            }
            DisplayRect source = shown;
            for (int i = layer.Filters.Count - 1; i >= 0; i--)
                source = layer.Filters[i].Source(source);
            source = Common(source, layer.Bounds);
            // A layer that only filters what is under it still needs a picture to put it in.
            if (source.IsEmpty)
                source = shown with { Width = Math.Min(shown.Width, 1), Height = Math.Min(shown.Height, 1) };
            if (Spend(shown, WorkOf(layer.Filters, layer.Blend)) && Open(layers, source) is var (content, pixels))
            {
                var group = new Group(state, null, false, _cull, _culling, _transform)
                {
                    Picture = new OpenPicture(layer, content, context, shown, pixels),
                };
                Enter(content.Context);
                _cull = BoundsUnder(_transform, source);
                return group;
            }
        }
        if (layer.Opacity < 1)
            context.PushOpacity(Math.Clamp(layer.Opacity, 0, 1));
        return new Group(state, null, layer.Opacity < 1, _cull, _culling, _transform);
    }

    private void Enter(IDrawingContext context)
    {
        _target = context;
        _shaper = context as IShapedTextContext;
    }

    private (ILayerPicture Picture, long Pixels)? Open(ILayerContext context, DisplayRect bounds)
    {
        if (!Afford(bounds, out long pixels) || context.OpenLayer(ToRectangle(bounds)) is not { } picture)
            return null;
        _openLayerPixels += pixels;
        return (picture, pixels);
    }

    // How often what is shown is gone over again: a blur spreads a small picture over all of it, and a blend copies what is
    // under it.
    private static int WorkOf(IReadOnlyList<DisplayFilter> filters, DisplayBlend blend = DisplayBlend.Normal) =>
        filters.Count(filter => filter.Kind != DisplayFilterKind.ColorMatrix) + (blend == DisplayBlend.Normal ? 0 : 1);

    // Whether the frame has pixels left to go over a part of the page some times, which are then taken.
    private bool Spend(DisplayRect bounds, int times)
    {
        DisplayRect onPage = BoundsUnder(_transform, bounds);
        double area = (double)onPage.Width * _scale * onPage.Height * _scale * times;
        if (!(area <= MostLayerPixels - _layerPixels))
            return false;
        _layerPixels += (long)area;
        return true;
    }

    // Whether the frame has pixels left for a picture, which are then taken.
    private bool Afford(DisplayRect bounds, out long pixels)
    {
        DisplayRect onPage = BoundsUnder(_transform, bounds);
        double area = Math.Ceiling((double)onPage.Width * _scale + 1) * Math.Ceiling((double)onPage.Height * _scale + 1);
        pixels = 0;
        // Asked so that a NaN does not pass.
        if (!(area <= MostOpenLayerPixels))
            return false;
        pixels = Math.Max(LeastLayerPixels, (long)area);
        if (_openLayerPixels + pixels > MostOpenLayerPixels || _layerPixels + pixels > MostLayerPixels)
            return false;
        _layerPixels += pixels;
        return true;
    }

    private void Close(ILayerPicture picture, long pixels)
    {
        _openLayerPixels -= pixels;
        picture.Dispose();
    }

    private void CloseLayer(OpenPicture open, uint state)
    {
        PushLayerItem layer = open.Item;
        IDrawingContext outer = open.Outer;
        var layers = (ILayerContext)outer;
        Enter(outer);
        try
        {
            var blended = new LayerPaint
            {
                Opacity = layer.Opacity,
                Blend = layer.Blend,
                Visible = ToRectangle(open.Shown),
            };
            if (layer.Mask.Count == 0 && layer.BackdropFilters.Count == 0)
                layers.DrawLayer(open.Content, blended with { Filters = layer.Filters });
            else if (Open(layers, open.Shown) is var (whole, pixels))
                try
                {
                    var inside = (ILayerContext)whole.Context;
                    if (layer.BackdropFilters.Count > 0)
                        DrawBackdrop(layers, whole.Context, layer, open.Shown);
                    inside.DrawLayer(open.Content, LayerPaint.Plain with { Filters = layer.Filters });
                    if (layer.Mask.Count > 0)
                        DrawMask(inside, layer.Mask, open.Shown);
                    layers.DrawLayer(whole, blended);
                }
                finally
                {
                    Close(whole, pixels);
                }
            else
                layers.DrawLayer(open.Content, blended with { Filters = layer.Filters });
        }
        finally
        {
            Close(open.Content, open.Pixels);
            outer.RestoreState(state);
        }
    }

    // What is under the layer, filtered, inside the element's border box. Chrome mirrors it at the box's edges for a blur; here
    // the pixels at the edge go on.
    private void DrawBackdrop(ILayerContext under, IDrawingContext into, PushLayerItem layer, DisplayRect shown)
    {
        DisplayRect box = Snap(layer.BackdropBounds);
        DisplayRect part = Common(box, shown);
        if (
            part.IsEmpty
            || !Spend(part, WorkOf(layer.BackdropFilters))
            || !Afford(part, out _)
            || under.CopyBackdrop(ToRectangle(part)) is not { } copy
        )
            return;
        using (copy)
        {
            uint state = into.SaveState();
            ClipTo(into, box, layer.BackdropRadii);
            ((ILayerContext)into).DrawLayer(copy, new LayerPaint { Filters = layer.BackdropFilters, ExtendsEdges = true });
            into.RestoreState(state);
        }
    }

    // The mask is put together from its last layer up, in a picture of its own, and what it covers is kept.
    private void DrawMask(ILayerContext content, IReadOnlyList<MaskLayer> layers, DisplayRect shown)
    {
        if (Open(content, shown) is not var (mask, pixels))
            return;
        try
        {
            for (int i = layers.Count - 1; i >= 0; i--)
            {
                (DisplayItem? image, MaskComposite composite) = layers[i];
                // The last layer has nothing to join.
                if (i == layers.Count - 1 || composite == MaskComposite.Add)
                {
                    PaintMaskImage(mask.Context, image);
                    continue;
                }
                if (Open((ILayerContext)mask.Context, shown) is not var (part, partPixels))
                    return;
                try
                {
                    PaintMaskImage(part.Context, image);
                    ((ILayerContext)mask.Context).DrawLayer(
                        part,
                        LayerPaint.Plain with
                        {
                            Composition = composite switch
                            {
                                MaskComposite.Subtract => LayerComposition.Outside,
                                MaskComposite.Intersect => LayerComposition.Inside,
                                _ => LayerComposition.Either,
                            },
                        }
                    );
                }
                finally
                {
                    Close(part, partPixels);
                }
            }
            content.DrawLayer(mask, LayerPaint.Plain with { Composition = LayerComposition.KeepUnder });
        }
        finally
        {
            Close(mask, pixels);
        }
    }

    private void PaintMaskImage(IDrawingContext context, DisplayItem? image)
    {
        if (image is GradientItem gradient && Visible(gradient.Bounds))
            PaintGradient(context, gradient);
        else if (image is ImageItem picture && Visible(picture.Clip))
            PaintImage(context, picture, _images);
    }

    private static RectangleF ToRectangle(DisplayRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);
}
