using Darkraise.Graphics.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Scene;

/// <summary>Something the picture shows. Its boxes are in the coordinates of the group it lies in.</summary>
internal abstract class SvgItem
{
    /// <summary>The box around the geometry, without strokes.</summary>
    internal Box Bounds { get; private protected set; } = Box.Nothing;

    /// <summary>The box around what is painted.</summary>
    internal Box PaintedBounds { get; private protected set; } = Box.Nothing;
}

/// <summary>Items that are placed, and shown through effects, as one.</summary>
internal sealed class SvgGroup : SvgItem
{
    internal Matrix3x2D Transform { get; set; } = Matrix3x2D.Identity;

    /// <summary>From the group's coordinates to those of the scene's root.</summary>
    internal Matrix3x2D RootTransform { get; set; } = Matrix3x2D.Identity;

    internal double Opacity { get; init; } = 1;

    internal PaintBlend Blend { get; init; }

    internal bool IsIsolated { get; init; }

    internal SvgClip? Clip { get; set; }

    internal SvgMask? Mask { get; set; }

    internal IReadOnlyList<SvgFilter> Filters { get; set; } = [];

    internal List<SvgItem> Children { get; init; } = [];

    /// <summary>Whether <c>context-fill</c> and <c>context-stroke</c> inside are those of the <c>use</c> this group is.</summary>
    internal bool IsContext { get; set; }

    /// <summary>For the outlines of a text, the text's box, in which the units of their paints are measured.</summary>
    internal Box? TextBounds { get; init; }

    /// <summary>What a layer for the group has to hold, in the group's own coordinates.</summary>
    internal RectD LayerBounds { get; private set; } = new(0, 0, 1, 1);

    internal bool NeedsLayer =>
        IsIsolated || Opacity != 1 || Clip is not null || Mask is not null || Filters.Count > 0 || Blend != PaintBlend.Normal;

    /// <summary>The boxes of the children together, in the group's own coordinates.</summary>
    internal Box GetChildBounds()
    {
        Box bounds = Box.Nothing;
        foreach (SvgItem child in Children)
            bounds = bounds.Union(child is SvgGroup group ? child.Bounds.Transform(group.Transform) : child.Bounds);
        return bounds;
    }

    /// <summary>A group of the same children elsewhere, without what else this one has.</summary>
    internal SvgGroup With(Matrix3x2D transform) =>
        new()
        {
            Transform = transform,
            Children = Children,
            Bounds = Bounds,
            PaintedBounds = PaintedBounds,
            LayerBounds = LayerBounds,
        };

    /// <summary>Takes the boxes from the children, once they are complete.</summary>
    internal void Measure()
    {
        Box painted = Box.Nothing,
            layer = Box.Nothing;
        foreach (SvgItem child in Children)
        {
            if (child is SvgGroup group)
            {
                painted = painted.Union(child.PaintedBounds.Transform(group.Transform));
                layer = layer.Union(Box.Of(group.LayerBounds, group.Transform));
            }
            else
            {
                painted = painted.Union(child.PaintedBounds);
                layer = layer.Union(child.PaintedBounds);
            }
        }

        Bounds = TextBounds ?? GetChildBounds();
        PaintedBounds = painted;
        if (Filters.Count > 0)
        {
            layer = Box.Nothing;
            foreach (SvgFilter filter in Filters)
                layer = layer.Union(filter.Region.ToBox());
        }

        if (layer.HasArea())
            LayerBounds = layer.ToRect();
    }
}

/// <summary>A path with its colours.</summary>
internal sealed class SvgShape : SvgItem
{
    private SvgShape(GraphicsPath path, Box bounds)
    {
        Path = path;
        Bounds = PaintedBounds = bounds;
    }

    internal GraphicsPath Path { get; }

    internal SvgFill? Fill { get; set; }

    internal SvgStroke? Stroke { get; set; }

    internal bool IsStrokeFirst { get; private init; }

    internal bool IsVisible { get; private init; }

    /// <summary>Whether a pixel is either all inside or all outside.</summary>
    internal bool IsAliased { get; private init; }

    /// <summary>From the path's coordinates to those of the scene's root.</summary>
    internal Matrix3x2D RootTransform { get; private init; } = Matrix3x2D.Identity;

    /// <summary>A shape, or null for a path without a finite box.</summary>
    internal static SvgShape? Create(
        GraphicsPath path,
        SvgFill? fill,
        SvgStroke? stroke,
        in Matrix3x2D rootTransform,
        GraphicsLimits limits,
        bool isVisible = true,
        bool isStrokeFirst = false,
        bool isAliased = false
    )
    {
        Box bounds = SvgBoxes.Of(path);
        if (bounds.IsNothing() || !double.IsFinite(bounds.Left + bounds.Top + bounds.Right + bounds.Bottom))
            return null;
        var shape = new SvgShape(path, bounds)
        {
            Fill = fill,
            Stroke = stroke,
            IsVisible = isVisible,
            IsStrokeFirst = isStrokeFirst,
            IsAliased = isAliased,
            RootTransform = rootTransform,
        };
        if (stroke is not null)
        {
            // Dashes only take away from the box.
            Box painted = SvgBoxes.Of((stroke.Pen with { Dashes = [] }).GetOutline(path, Matrix3x2D.Identity, limits));
            if (!painted.IsNothing())
                shape.PaintedBounds = painted;
        }

        return shape;
    }

    /// <summary>A plain black rectangle, for a clip.</summary>
    internal static SvgShape Rectangle(RectD area) =>
        new(GraphicsPath.Rectangle(area), area.ToBox()) { Fill = SvgFill.Black, IsVisible = true };

    /// <summary>The same shape with one of its paints only.</summary>
    internal SvgShape With(SvgFill? fill, SvgStroke? stroke) =>
        new(Path, Bounds)
        {
            Fill = fill,
            Stroke = stroke,
            IsVisible = IsVisible,
            IsStrokeFirst = IsStrokeFirst,
            IsAliased = IsAliased,
            RootTransform = RootTransform,
            PaintedBounds = PaintedBounds,
        };
}

/// <summary>A picture whose pixels are one unit each: a decoded file, or another document.</summary>
internal sealed class SvgPicture : SvgItem
{
    internal SvgPicture(SizeD size, PixelBuffer? pixels, SvgGroup? document)
    {
        Pixels = pixels;
        Document = document;
        Bounds = PaintedBounds = new Box(0, 0, size.Width, size.Height);
    }

    /// <summary>A glyph that is a document.</summary>
    /// <param name="glyph">What it shows.</param>
    /// <param name="cell">The space it takes in the text.</param>
    internal SvgPicture(SvgGroup glyph, Box cell)
    {
        Document = glyph;
        Bounds = cell;
        PaintedBounds = cell.Union(glyph.PaintedBounds);
    }

    internal PixelBuffer? Pixels { get; }

    internal SvgGroup? Document { get; }

    internal bool IsVisible { get; init; } = true;

    internal ImageSampling Sampling { get; init; }
}

/// <summary>A glyph that has colours of its own. Its em is one unit.</summary>
internal sealed class SvgGlyph : SvgItem
{
    internal SvgGlyph(GlyphPainter painter, ushort id, SvgFill? fill, Box cell)
    {
        // The picture may reach over the glyph's cell.
        const double Margin = 0.5;
        (Painter, Id, Fill, Bounds) = (painter, id, fill, cell);
        PaintedBounds = new Box(cell.Left - Margin, cell.Top - Margin, cell.Right + Margin, cell.Bottom + Margin);
    }

    internal GlyphPainter Painter { get; }

    internal ushort Id { get; }

    /// <summary>The text's colour, which parts of the glyph may take.</summary>
    internal SvgFill? Fill { get; }

    internal bool IsVisible { get; init; }
}

/// <summary>The shapes everything outside of is hidden.</summary>
/// <param name="Root">The shapes, all filled.</param>
/// <param name="Transform">From the shapes' coordinates to those of the group that is clipped.</param>
/// <param name="Clip">Another clip that holds as well.</param>
internal sealed record SvgClip(SvgGroup Root, Matrix3x2D Transform, SvgClip? Clip)
{
    /// <summary>Whether it, or a clip that holds as well, is placed by the box of the group that is clipped.</summary>
    internal bool NeedsBox { get; init; }
}

/// <summary>The picture that says how much of a group shows.</summary>
internal sealed class SvgMask(SvgGroup root, RectD area, MaskKind kind, SvgMask? mask)
{
    internal SvgGroup Root { get; } = root;

    /// <summary>Outside of it nothing shows.</summary>
    internal RectD Area { get; } = area;

    internal MaskKind Kind { get; } = kind;

    /// <summary>Another mask that holds as well.</summary>
    internal SvgMask? Mask { get; } = mask;

    /// <summary>Whether it, or a mask that holds as well, is placed by the box of the group that is masked.</summary>
    internal bool NeedsBox { get; init; }

    internal bool IsPainted { get; set; }
}
